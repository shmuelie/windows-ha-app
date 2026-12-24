[CmdletBinding()]
param(
    [string]$RepoRoot,
    [string]$Version,
    [string]$OutputDir,
    [string]$PreviousStatePath,
    [switch]$Full,
    [switch]$SelfTest
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

# Cross-PowerShell (PS 5.1 & PS 7) canonical JSON serializer with sorted keys and LF endings
function Escape-JsonString {
    param([AllowEmptyString()][string]$Value)
    $sb = New-Object System.Text.StringBuilder
    $null = $sb.Append('"')
    foreach ($ch in $Value.ToCharArray()) {
        $code = [int]$ch
        switch ($code) {
            0x22 { $null = $sb.Append('\"') }
            0x5C { $null = $sb.Append('\\') }
            0x08 { $null = $sb.Append('\b') }
            0x0C { $null = $sb.Append('\f') }
            0x0A { $null = $sb.Append('\n') }
            0x0D { $null = $sb.Append('\r') }
            0x09 { $null = $sb.Append('\t') }
            default {
                if ($code -lt 0x20) {
                    $null = $sb.Append(('\u{0:x4}' -f $code))
                } else {
                    $null = $sb.Append($ch)
                }
            }
        }
    }
    $null = $sb.Append('"')
    return $sb.ToString()
}

function ConvertTo-CanonicalJson {
    param(
        [AllowNull()]$InputObject,
        [int]$Depth = 0
    )

    if ($null -eq $InputObject) { return 'null' }
    if ($InputObject -is [bool]) { return $(if ($InputObject) { 'true' } else { 'false' }) }
    if ($InputObject -is [string]) { return (Escape-JsonString -Value $InputObject) }
    if ($InputObject -is [int] -or $InputObject -is [long] -or $InputObject -is [double] -or $InputObject -is [decimal]) {
        return [System.Convert]::ToString($InputObject, [System.Globalization.CultureInfo]::InvariantCulture)
    }

    $indent = '  ' * $Depth
    $childIndent = '  ' * ($Depth + 1)

    if ($InputObject -is [System.Collections.IDictionary]) {
        $keys = @($InputObject.Keys | ForEach-Object { [string]$_ } | Sort-Object -CaseSensitive)
        if ($keys.Count -eq 0) { return '{}' }
        $parts = New-Object System.Collections.Generic.List[string]
        foreach ($k in $keys) {
            $vJson = ConvertTo-CanonicalJson -InputObject $InputObject[$k] -Depth ($Depth + 1)
            $parts.Add("$childIndent$(Escape-JsonString -Value $k): $vJson")
        }
        return "{`n$($parts -join ",`n")`n$indent}"
    }

    if ($InputObject -is [System.Collections.IEnumerable] -and $InputObject -isnot [string]) {
        $items = @($InputObject)
        if ($items.Count -eq 0) { return '[]' }
        $parts = New-Object System.Collections.Generic.List[string]
        foreach ($item in $items) {
            $parts.Add("$childIndent$(ConvertTo-CanonicalJson -InputObject $item -Depth ($Depth + 1))")
        }
        return "[`n$($parts -join ",`n")`n$indent]"
    }

    # PSCustomObject
    $props = @($InputObject.PSObject.Properties | Where-Object { $_.MemberType -in @('NoteProperty', 'Property') } | Sort-Object Name -CaseSensitive)
    if ($props.Count -eq 0) { return '{}' }
    $parts = New-Object System.Collections.Generic.List[string]
    foreach ($p in $props) {
        $vJson = ConvertTo-CanonicalJson -InputObject $p.Value -Depth ($Depth + 1)
        $parts.Add("$childIndent$(Escape-JsonString -Value $p.Name): $vJson")
    }
    return "{`n$($parts -join ",`n")`n$indent}"
}

function Get-BytesSha256Hex {
    param([Parameter(Mandatory)][byte[]]$Bytes)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $hash = $sha.ComputeHash($Bytes)
        return ([BitConverter]::ToString($hash) -replace '-', '').ToLowerInvariant()
    } finally {
        $sha.Dispose()
    }
}

function Get-TextSha256Hex {
    param([AllowEmptyString()][string]$Text)
    $norm = $Text -replace "`r`n", "`n" -replace "`r", "`n"
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    return (Get-BytesSha256Hex -Bytes $utf8.GetBytes($norm))
}

function Get-FileSha256Hex {
    param([Parameter(Mandatory)][string]$Path)
    $bytes = [System.IO.File]::ReadAllBytes($Path)
    return (Get-BytesSha256Hex -Bytes $bytes)
}

function Write-Utf8LfFile {
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$Content)
    $dir = Split-Path -Path $Path -Parent
    if (-not (Test-Path -LiteralPath $dir)) {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
    }
    $norm = ($Content -replace "`r`n", "`n" -replace "`r", "`n")
    if (-not $norm.EndsWith("`n")) { $norm += "`n" }
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($Path, $norm, $utf8)
}

function Read-PreviousState {
    param([string]$StatePath)
    if (-not $StatePath) { return $null }
    if (-not (Test-Path -LiteralPath $StatePath)) {
        throw "PreviousStatePath not found: $StatePath"
    }
    if ($StatePath.EndsWith('.zip', [System.StringComparison]::OrdinalIgnoreCase)) {
        $zip = [System.IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $StatePath).Path)
        try {
            $entry = $zip.GetEntry('listing-state.json')
            if (-not $entry) {
                throw "listing-state.json not found inside previous bundle: $StatePath"
            }
            $sr = New-Object System.IO.StreamReader($entry.Open())
            try {
                return ($sr.ReadToEnd() | ConvertFrom-Json)
            } finally {
                $sr.Dispose()
            }
        } finally {
            $zip.Dispose()
        }
    }
    return (Get-Content -LiteralPath $StatePath -Raw | ConvertFrom-Json)
}

function New-DeterministicZip {
    param(
        [Parameter(Mandatory)][string]$StageDir,
        [Parameter(Mandatory)][string]$ZipPath
    )

    if (Test-Path -LiteralPath $ZipPath) {
        Remove-Item -LiteralPath $ZipPath -Force
    }
    $zipDir = Split-Path -Path $ZipPath -Parent
    if (-not (Test-Path -LiteralPath $zipDir)) {
        New-Item -ItemType Directory -Path $zipDir -Force | Out-Null
    }

    $fixedTime = New-Object System.DateTimeOffset -ArgumentList @(2026, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
    $stageFull = (Resolve-Path -LiteralPath $StageDir).Path.TrimEnd('\')
    $files = @(Get-ChildItem -LiteralPath $stageFull -File -Recurse | Sort-Object FullName -CaseSensitive)

    $fs = [System.IO.File]::Create($ZipPath)
    $archive = New-Object System.IO.Compression.ZipArchive($fs, [System.IO.Compression.ZipArchiveMode]::Create, $false)
    try {
        foreach ($f in $files) {
            $rel = $f.FullName.Substring($stageFull.Length + 1) -replace '\\', '/'
            $entry = $archive.CreateEntry($rel, [System.IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime = $fixedTime
            $src = [System.IO.File]::OpenRead($f.FullName)
            $dst = $entry.Open()
            try {
                $src.CopyTo($dst)
            } finally {
                $dst.Dispose()
                $src.Dispose()
            }
        }
    } finally {
        $archive.Dispose()
        $fs.Dispose()
    }
}

function Build-BundleCore {
    param(
        [Parameter(Mandatory)][string]$RootDir,
        [Parameter(Mandatory)][string]$BundleVersion,
        [Parameter(Mandatory)][string]$TargetDir,
        [string]$PrevStatePath = '',
        [bool]$ForceFull = $false
    )

    $listingPath = Join-Path $RootDir 'store\listing.json'
    if (-not (Test-Path -LiteralPath $listingPath)) {
        throw "Listing file not found: $listingPath"
    }
    $listing = Get-Content -LiteralPath $listingPath -Raw | ConvertFrom-Json

    # Locate release notes (version-specific first, fallback to listing.releaseNotesPath)
    $verNotesRel = "store/release-notes/v$BundleVersion.txt"
    $verNotesFull = Join-Path $RootDir ($verNotesRel -replace '/', '\')
    if (-not (Test-Path -LiteralPath $verNotesFull)) {
        $verNotesRel = $listing.releaseNotesPath
        $verNotesFull = Join-Path $RootDir ($verNotesRel -replace '/', '\')
    }
    if (-not (Test-Path -LiteralPath $verNotesFull)) {
        throw "Release notes file not found for version $BundleVersion ($verNotesFull)."
    }
    $releaseNotesText = ((Get-Content -LiteralPath $verNotesFull -Raw) -replace "`r`n", "`n").Trim()

    $privacyRel = $listing.privacyPolicyTextPath
    $privacyFull = Join-Path $RootDir ($privacyRel -replace '/', '\')
    if (-not (Test-Path -LiteralPath $privacyFull)) {
        throw "Privacy policy text file not found: $privacyFull"
    }
    $privacyText = ((Get-Content -LiteralPath $privacyFull -Raw) -replace "`r`n", "`n").Trim()

    # Build canonical listing-state snapshot
    $metaHashes = [ordered]@{}
    $metaFields = @(
        'productId', 'packageIdentityName', 'publisherDisplayName', 'language',
        'title', 'shortTitle', 'shortDescription', 'description',
        'features', 'searchTerms', 'category', 'subcategory',
        'privacyPolicyUrl', 'supportUrl', 'websiteUrl', 'licenseTermsUrl',
        'copyrightAndTrademarkInfo', 'notesForCertification',
        'capabilityJustifications', 'ageRating'
    )
    foreach ($field in $metaFields) {
        $p = $listing.PSObject.Properties[$field]
        $val = if ($null -ne $p) { $p.Value } else { $null }
        $metaHashes[$field] = Get-TextSha256Hex -Text (ConvertTo-CanonicalJson -InputObject $val)
    }
    $metaHashes['releaseNotes'] = Get-TextSha256Hex -Text $releaseNotesText
    $metaHashes['privacyPolicyText'] = Get-TextSha256Hex -Text $privacyText

    $mediaHashes = [ordered]@{}
    $mediaFiles = [ordered]@{}

    foreach ($assetProp in ($listing.assets.PSObject.Properties | Sort-Object Name -CaseSensitive)) {
        $assetKey = "asset:$($assetProp.Name)"
        $rel = $assetProp.Value.path
        $full = Join-Path $RootDir ($rel -replace '/', '\')
        $hash = Get-FileSha256Hex -Path $full
        $bundleRel = "assets/$(Split-Path -Path $full -Leaf)"
        $mediaHashes[$assetKey] = [ordered]@{
            bundlePath = $bundleRel
            imageType  = $assetProp.Value.imageType
            sha256     = $hash
        }
        $mediaFiles[$assetKey] = @{ Source = $full; BundlePath = $bundleRel; Kind = 'asset'; Name = $assetProp.Name; ImageType = $assetProp.Value.imageType }
    }

    $shots = @($listing.screenshots)
    for ($i = 0; $i -lt $shots.Count; $i++) {
        $s = $shots[$i]
        $full = Join-Path $RootDir ($s.path -replace '/', '\')
        $leaf = Split-Path -Path $full -Leaf
        $shotKey = "screenshot:$leaf"
        $hash = Get-FileSha256Hex -Path $full
        $bundleRel = "screenshots/$leaf"
        $mediaHashes[$shotKey] = [ordered]@{
            bundlePath    = $bundleRel
            captionSha256 = (Get-TextSha256Hex -Text $s.caption)
            sha256        = $hash
        }
        $mediaFiles[$shotKey] = @{ Source = $full; BundlePath = $bundleRel; Kind = 'screenshot'; Caption = $s.caption; Leaf = $leaf }
    }

    $trailers = @(if ($null -ne $listing.PSObject.Properties['trailers'] -and $null -ne $listing.trailers) { $listing.trailers })
    for ($i = 0; $i -lt $trailers.Count; $i++) {
        $tr = $trailers[$i]
        foreach ($part in @(
            @{ Suffix = 'video'; Prop = 'videoPath' },
            @{ Suffix = 'thumbnail'; Prop = 'thumbnailPath' },
            @{ Suffix = 'captions'; Prop = 'captionsPath' }
        )) {
            $full = Join-Path $RootDir ($tr.($part.Prop) -replace '/', '\')
            $leaf = Split-Path -Path $full -Leaf
            $tKey = "trailer:$($tr.title):$($part.Suffix):$leaf"
            $hash = Get-FileSha256Hex -Path $full
            $bundleRel = "trailers/$leaf"
            $mediaHashes[$tKey] = [ordered]@{
                bundlePath = $bundleRel
                sha256     = $hash
                title      = $tr.title
            }
            $mediaFiles[$tKey] = @{ Source = $full; BundlePath = $bundleRel; Kind = 'trailer'; Part = $part.Suffix; Title = $tr.title; Leaf = $leaf }
        }
    }

    $currentState = [ordered]@{
        schemaVersion = 1
        productId     = $listing.productId
        metadata      = $metaHashes
        media         = $mediaHashes
    }

    $prevState = if (-not $ForceFull -and $PrevStatePath) { Read-PreviousState -StatePath $PrevStatePath } else { $null }
    $mode = if ($null -ne $prevState) { 'delta' } else { 'full' }

    # Compute diff
    $addedMeta = New-Object System.Collections.Generic.List[string]
    $modifiedMeta = New-Object System.Collections.Generic.List[string]
    $removedMeta = New-Object System.Collections.Generic.List[string]

    $addedMedia = New-Object System.Collections.Generic.List[string]
    $modifiedMedia = New-Object System.Collections.Generic.List[string]
    $removedMedia = New-Object System.Collections.Generic.List[string]
    $unchangedMedia = New-Object System.Collections.Generic.List[string]

    if ($mode -eq 'full') {
        foreach ($k in $metaHashes.Keys) { $addedMeta.Add($k) }
        foreach ($k in $mediaHashes.Keys) { $addedMedia.Add($k) }
    } else {
        $prevMetaProps = @{}
        foreach ($p in $prevState.metadata.PSObject.Properties) { $prevMetaProps[$p.Name] = [string]$p.Value }
        foreach ($k in $metaHashes.Keys) {
            if (-not $prevMetaProps.ContainsKey($k)) {
                $addedMeta.Add($k)
            } elseif ($prevMetaProps[$k] -cne $metaHashes[$k]) {
                $modifiedMeta.Add($k)
            }
        }
        foreach ($k in $prevMetaProps.Keys) {
            if (-not $metaHashes.Contains($k)) { $removedMeta.Add($k) }
        }

        $prevMediaProps = @{}
        foreach ($p in $prevState.media.PSObject.Properties) { $prevMediaProps[$p.Name] = $p.Value }
        foreach ($k in $mediaHashes.Keys) {
            if (-not $prevMediaProps.ContainsKey($k)) {
                $addedMedia.Add($k)
            } else {
                $prevJson = ConvertTo-CanonicalJson -InputObject $prevMediaProps[$k]
                $currJson = ConvertTo-CanonicalJson -InputObject $mediaHashes[$k]
                if ($prevJson -cne $currJson) {
                    $modifiedMedia.Add($k)
                } else {
                    $unchangedMedia.Add($k)
                }
            }
        }
        foreach ($k in $prevMediaProps.Keys) {
            if (-not $mediaHashes.Contains($k)) { $removedMedia.Add($k) }
        }
    }

    # Prepare staging directory
    $stageDir = Join-Path ([System.IO.Path]::GetTempPath()) ("ha-store-bundle-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

    try {
        # Copy only pending-upload media in delta mode (all media in full mode)
        $apiImages = New-Object System.Collections.Generic.List[object]

        foreach ($k in $mediaFiles.Keys) {
            $info = $mediaFiles[$k]
            $isPending = ($addedMedia.Contains($k) -or $modifiedMedia.Contains($k))
            $status = if ($isPending) { 'PendingUpload' } else { 'Uploaded' }

            if ($isPending) {
                $dest = Join-Path $stageDir ($info.BundlePath -replace '/', '\')
                $destParent = Split-Path -Path $dest -Parent
                if (-not (Test-Path -LiteralPath $destParent)) {
                    New-Item -ItemType Directory -Path $destParent -Force | Out-Null
                }
                Copy-Item -LiteralPath $info.Source -Destination $dest -Force
            }

            if ($info.Kind -eq 'asset') {
                $apiImages.Add([ordered]@{
                    description = $info.Name
                    fileName    = $info.BundlePath
                    fileStatus  = $status
                    imageType   = $info.ImageType
                })
            } elseif ($info.Kind -eq 'screenshot') {
                $apiImages.Add([ordered]@{
                    description = $info.Caption
                    fileName    = $info.BundlePath
                    fileStatus  = $status
                    imageType   = 'DesktopScreenshot'
                })
            }
        }

        foreach ($rk in $removedMedia) {
            $prevEntry = $prevState.media.PSObject.Properties[$rk].Value
            $imgType = if ($rk -like 'screenshot:*') {
                'DesktopScreenshot'
            } elseif ($null -ne $prevEntry.PSObject.Properties['imageType']) {
                $prevEntry.imageType
            } else {
                'Trailer'
            }
            $apiImages.Add([ordered]@{
                description = "Removed ($rk)"
                fileName    = $prevEntry.bundlePath
                fileStatus  = 'PendingDelete'
                imageType   = $imgType
            })
        }

        $langMap = [ordered]@{}
        $langMap[$listing.language] = [ordered]@{
            baseListing = [ordered]@{
                copyrightAndTrademarkInfo = $listing.copyrightAndTrademarkInfo
                description               = $listing.description
                features                  = @($listing.features)
                images                    = $apiImages.ToArray()
                keywords                  = @($listing.searchTerms)
                licenseTerms              = $listing.licenseTermsUrl
                privacyPolicyUrl          = $listing.privacyPolicyUrl
                releaseNotes              = $releaseNotesText
                shortDescription          = $listing.shortDescription
                shortTitle                = $listing.shortTitle
                supportContactInfo        = $listing.supportUrl
                title                     = $listing.title
                websiteUrl                = $listing.websiteUrl
            }
        }

        $submissionApi = [ordered]@{
            applicationCategory   = $listing.category
            hasProducts           = $false
            listings              = $langMap
            notesForCertification = $listing.notesForCertification
            productId             = $listing.productId
            version               = $BundleVersion
        }

        $propertiesPayload = [ordered]@{
            ageRating                = $listing.ageRating
            capabilityJustifications = $listing.capabilityJustifications
            category                 = $listing.category
            packageIdentityName      = $listing.packageIdentityName
            privacyPolicyText        = $privacyText
            privacyPolicyUrl         = $listing.privacyPolicyUrl
            productId                = $listing.productId
            publisherDisplayName     = $listing.publisherDisplayName
            subcategory              = $listing.subcategory
            version                  = $BundleVersion
        }

        $changesPayload = [ordered]@{
            bundleMode = $mode
            metadata   = [ordered]@{
                added    = $addedMeta.ToArray()
                modified = $modifiedMeta.ToArray()
                removed  = $removedMeta.ToArray()
            }
            media      = [ordered]@{
                added     = $addedMedia.ToArray()
                modified  = $modifiedMedia.ToArray()
                removed   = $removedMedia.ToArray()
                unchanged = $unchangedMedia.ToArray()
            }
            version    = $BundleVersion
        }

        # Human-readable Partner Center submission guide
        $guideLines = New-Object System.Collections.Generic.List[string]
        $guideLines.Add("# Partner Center Submission Guide -- $($listing.title) v$BundleVersion")
        $guideLines.Add('')
        $guideLines.Add("- Product ID: ``$($listing.productId)``")
        $guideLines.Add("- Package Identity: ``$($listing.packageIdentityName)``")
        $guideLines.Add("- Publisher Display Name: ``$($listing.publisherDisplayName)``")
        $guideLines.Add("- Bundle Mode: ``$mode``")
        $guideLines.Add('')

        $changedMetaAll = @($addedMeta.ToArray()) + @($modifiedMeta.ToArray())
        $guideLines.Add('## Metadata Updates')
        if ($changedMetaAll.Count -eq 0) {
            $guideLines.Add('- No listing metadata fields changed since the previous baseline.')
        } else {
            foreach ($m in $changedMetaAll) {
                $guideLines.Add("- [ ] Update ``$m``")
            }
        }
        $guideLines.Add('')

        $guideLines.Add('## Media Updates')
        $pendingMedia = @($addedMedia.ToArray()) + @($modifiedMedia.ToArray())
        if ($pendingMedia.Count -eq 0 -and $removedMedia.Count -eq 0) {
            $guideLines.Add('- No Store artwork, screenshots, or trailers changed since the previous baseline.')
        } else {
            foreach ($k in $pendingMedia) {
                $guideLines.Add("- [ ] Upload ``$($mediaFiles[$k].BundlePath)`` (``PendingUpload``)")
            }
            foreach ($rk in $removedMedia) {
                $guideLines.Add("- [ ] Delete ``$rk`` (``PendingDelete``)")
            }
        }
        $guideLines.Add('')
        $guideLines.Add('## Release Notes (<= 1,500 chars)')
        $guideLines.Add('')
        $guideLines.Add('```text')
        $guideLines.Add($releaseNotesText)
        $guideLines.Add('```')
        $guideLines.Add('')
        $guideLines.Add('## Capability Justifications (Certification Notes)')
        foreach ($cp in ($listing.capabilityJustifications.PSObject.Properties | Sort-Object Name -CaseSensitive)) {
            $guideLines.Add("- **$($cp.Name):** $($cp.Value)")
        }

        Write-Utf8LfFile -Path (Join-Path $stageDir 'submission-api.json') -Content (ConvertTo-CanonicalJson -InputObject $submissionApi)
        Write-Utf8LfFile -Path (Join-Path $stageDir 'properties.json') -Content (ConvertTo-CanonicalJson -InputObject $propertiesPayload)
        Write-Utf8LfFile -Path (Join-Path $stageDir 'changes.json') -Content (ConvertTo-CanonicalJson -InputObject $changesPayload)
        Write-Utf8LfFile -Path (Join-Path $stageDir 'listing-state.json') -Content (ConvertTo-CanonicalJson -InputObject $currentState)
        Write-Utf8LfFile -Path (Join-Path $stageDir 'partner-center-guide.md') -Content ($guideLines -join "`n")

        # Build bundle-manifest.json over all staged files so far
        $manifestFiles = [ordered]@{}
        $stageFull = (Resolve-Path -LiteralPath $stageDir).Path.TrimEnd('\')
        foreach ($f in (Get-ChildItem -LiteralPath $stageFull -File -Recurse | Sort-Object FullName -CaseSensitive)) {
            $rel = $f.FullName.Substring($stageFull.Length + 1) -replace '\\', '/'
            $manifestFiles[$rel] = [ordered]@{
                bytes  = $f.Length
                sha256 = (Get-FileSha256Hex -Path $f.FullName)
            }
        }
        $bundleManifest = [ordered]@{
            bundleMode = $mode
            files      = $manifestFiles
            productId  = $listing.productId
            version    = $BundleVersion
        }
        Write-Utf8LfFile -Path (Join-Path $stageDir 'bundle-manifest.json') -Content (ConvertTo-CanonicalJson -InputObject $bundleManifest)

        $zipName = "HAWindows_${BundleVersion}_store-listing.zip"
        $zipPath = Join-Path $TargetDir $zipName
        New-DeterministicZip -StageDir $stageDir -ZipPath $zipPath

        return [pscustomobject]@{
            ZipPath          = $zipPath
            Mode             = $mode
            StateSha256      = (Get-FileSha256Hex -Path (Join-Path $stageDir 'listing-state.json'))
            PendingUploads   = $pendingMedia.Count
            PendingDeletes   = $removedMedia.Count
            MetadataChanges  = $changedMetaAll.Count
        }
    } finally {
        if (Test-Path -LiteralPath $stageDir) {
            Remove-Item -LiteralPath $stageDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

function Invoke-SelfTests {
    param([string]$SourceRepoRoot)

    Write-Host 'Running Build-StoreSubmissionBundle.ps1 self-tests...'
    $tmp = Join-Path ([System.IO.Path]::GetTempPath()) ("ha-bundle-selftest-" + [Guid]::NewGuid().ToString('N'))
    $workRepo = Join-Path $tmp 'repo'
    $outDir = Join-Path $tmp 'out'
    New-Item -ItemType Directory -Path $workRepo -Force | Out-Null
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null

    try {
        Copy-Item -LiteralPath (Join-Path $SourceRepoRoot 'store') -Destination (Join-Path $workRepo 'store') -Recurse -Force

        # Test 1: Full baseline bundle
        $fullRes = Build-BundleCore -RootDir $workRepo -BundleVersion '1.0.0' -TargetDir $outDir -ForceFull $true
        if ($fullRes.Mode -ne 'full') { throw "Expected full mode, got $($fullRes.Mode)" }
        if ($fullRes.PendingUploads -lt 11) { throw "Expected >= 11 pending uploads in full mode, got $($fullRes.PendingUploads)" }
        if (-not (Test-Path -LiteralPath $fullRes.ZipPath)) { throw "Bundle zip missing: $($fullRes.ZipPath)" }

        # Test 2: Unchanged delta bundle using prior ZIP has 0 pending uploads and identical listing-state hash
        $delta0 = Build-BundleCore -RootDir $workRepo -BundleVersion '1.0.1' -TargetDir $outDir -PrevStatePath $fullRes.ZipPath -ForceFull $false
        if ($delta0.Mode -ne 'delta') { throw "Expected delta mode, got $($delta0.Mode)" }
        if ($delta0.PendingUploads -ne 0 -or $delta0.PendingDeletes -ne 0 -or $delta0.MetadataChanges -ne 0) {
            throw "Expected zero diff on unchanged delta; got uploads=$($delta0.PendingUploads), deletes=$($delta0.PendingDeletes), meta=$($delta0.MetadataChanges)"
        }
        if ($delta0.StateSha256 -cne $fullRes.StateSha256) {
            throw "Canonical listing-state.json hash drifted between runs: $($fullRes.StateSha256) vs $($delta0.StateSha256)"
        }

        # Test 3: Modified release notes + removed screenshot produces exact delta
        Write-Utf8LfFile -Path (Join-Path $workRepo 'store\release-notes\v1.1.0.txt') -Content 'Updated v1.1.0 release notes.'
        $listingFile = Join-Path $workRepo 'store\listing.json'
        $listingObj = Get-Content -LiteralPath $listingFile -Raw | ConvertFrom-Json
        $listingObj.screenshots = @($listingObj.screenshots | Select-Object -First 3)
        Write-Utf8LfFile -Path $listingFile -Content (ConvertTo-CanonicalJson -InputObject $listingObj)

        $delta1 = Build-BundleCore -RootDir $workRepo -BundleVersion '1.1.0' -TargetDir $outDir -PrevStatePath $fullRes.ZipPath -ForceFull $false
        if ($delta1.PendingUploads -ne 0) { throw "Expected 0 pending uploads, got $($delta1.PendingUploads)" }
        if ($delta1.PendingDeletes -ne 1) { throw "Expected 1 pending delete, got $($delta1.PendingDeletes)" }
        if ($delta1.MetadataChanges -ne 1) { throw "Expected 1 metadata change (releaseNotes), got $($delta1.MetadataChanges)" }

        Write-Output "All Build-StoreSubmissionBundle.ps1 self-tests passed! Canonical state SHA256=$($fullRes.StateSha256)"
    } finally {
        if (Test-Path -LiteralPath $tmp) {
            Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

if (-not $RepoRoot) {
    $RepoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
} else {
    $RepoRoot = (Resolve-Path -LiteralPath $RepoRoot).Path
}

if ($SelfTest) {
    Invoke-SelfTests -SourceRepoRoot $RepoRoot
    return
}

if (-not $Version) {
    $csprojPath = Join-Path $RepoRoot 'src\HAWindows\HAWindows.csproj'
    [xml]$csproj = Get-Content -LiteralPath $csprojPath -Raw
    $verNode = $csproj.SelectSingleNode('/Project/PropertyGroup/Version')
    if (-not $verNode -or -not $verNode.InnerText) {
        throw "Could not determine <Version> from $csprojPath; pass -Version explicitly."
    }
    $Version = $verNode.InnerText.Trim()
}

if (-not $OutputDir) {
    $OutputDir = Join-Path $RepoRoot 'artifacts\store-submission'
}

$result = Build-BundleCore -RootDir $RepoRoot -BundleVersion $Version -TargetDir $OutputDir -PrevStatePath $PreviousStatePath -ForceFull $Full.IsPresent
Write-Host "Built $($result.Mode) Store submission bundle: $($result.ZipPath) (state=$($result.StateSha256), uploads=$($result.PendingUploads), deletes=$($result.PendingDeletes), metaChanges=$($result.MetadataChanges))"
$result
