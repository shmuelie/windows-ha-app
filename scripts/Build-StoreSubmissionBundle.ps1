[CmdletBinding()]
param(
    [string]$RepoRoot,
    [string]$Version,
    [string]$OutputDir,
    [string]$PreviousStatePath,
    [string]$ReleaseNotesPath,
    [switch]$Full,
    [switch]$NoSaveState,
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

function Get-StagedMediaPath {
    param([Parameter(Mandatory)][string]$RepoRelPath)
    $norm = ($RepoRelPath -replace '\\', '/').TrimStart('/')
    if ($norm.StartsWith('store/', [System.StringComparison]::OrdinalIgnoreCase)) {
        return $norm.Substring(6)
    }
    return $norm
}

function Get-OptionalProperty {
    param($Obj, [string]$Name, $Default = $null)
    if ($null -eq $Obj) { return $Default }
    if ($Obj -is [System.Collections.IDictionary]) {
        if ($Obj.Contains($Name)) { return $Obj[$Name] }
        return $Default
    }
    $p = $Obj.PSObject.Properties[$Name]
    if ($null -eq $p) { return $Default }
    return $p.Value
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
            $level = if ($rel -match '\.(png|mp4|zip|msixupload)$') {
                [System.IO.Compression.CompressionLevel]::NoCompression
            } else {
                [System.IO.Compression.CompressionLevel]::Optimal
            }
            $entry = $archive.CreateEntry($rel, $level)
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

function Build-CanonicalState {
    param(
        [Parameter(Mandatory)][string]$RootDir,
        [Parameter(Mandatory)]$Listing,
        [Parameter(Mandatory)][string]$BundleVersion,
        [Parameter(Mandatory)][string]$ReleaseNotesText,
        [Parameter(Mandatory)][string]$PrivacyPolicyText
    )

    $localesState = @{}
    foreach ($lp in @($Listing.listings.PSObject.Properties | Sort-Object Name -CaseSensitive)) {
        $locKey = $lp.Name
        $loc = $lp.Value

        $textFields = @{}
        foreach ($fn in @(
            'title', 'shortTitle', 'sortTitle', 'voiceTitle', 'shortDescription', 'description',
            'features', 'keywords', 'copyrightAndTrademarkInfo', 'licenseTerms',
            'minimumHardware', 'recommendedHardware'
        )) {
            $val = Get-OptionalProperty -Obj $loc -Name $fn
            if ($null -ne $val) {
                $textFields[$fn] = Get-TextSha256Hex -Text (ConvertTo-CanonicalJson -InputObject $val)
            }
        }

        $imagesState = @{}
        foreach ($img in @($loc.images)) {
            $staged = Get-StagedMediaPath -RepoRelPath $img.file
            $fullPath = Join-Path $RootDir ($img.file -replace '/', '\')
            $imagesState[$staged] = @{
                imageType         = [string]$img.imageType
                fileSha256        = (Get-FileSha256Hex -Path $fullPath)
                descriptionSha256 = (Get-TextSha256Hex -Text ([string]$img.description))
            }
        }

        $trailersState = @{}
        foreach ($tr in @($loc.trailers)) {
            $vidStaged = Get-StagedMediaPath -RepoRelPath $tr.videoFile
            $vidFull = Join-Path $RootDir ($tr.videoFile -replace '/', '\')
            $thStaged = Get-StagedMediaPath -RepoRelPath $tr.thumbnailFile
            $thFull = Join-Path $RootDir ($tr.thumbnailFile -replace '/', '\')

            $trEntry = @{
                titleSha256                = (Get-TextSha256Hex -Text ([string]$tr.title))
                videoSha256                = (Get-FileSha256Hex -Path $vidFull)
                thumbnailFile              = $thStaged
                thumbnailSha256            = (Get-FileSha256Hex -Path $thFull)
                thumbnailDescriptionSha256 = (Get-TextSha256Hex -Text ([string]$tr.thumbnailDescription))
            }

            $vttRel = Get-OptionalProperty -Obj $tr -Name 'closedCaptionsFile' -Default ''
            if ($vttRel) {
                $vttStaged = Get-StagedMediaPath -RepoRelPath $vttRel
                $vttFull = Join-Path $RootDir ($vttRel -replace '/', '\')
                $trEntry['closedCaptionsFile'] = $vttStaged
                $trEntry['closedCaptionsSha256'] = (Get-FileSha256Hex -Path $vttFull)
            }

            $trailersState[$vidStaged] = $trEntry
        }

        $localesState[$locKey] = @{
            fields       = $textFields
            releaseNotes = (Get-TextSha256Hex -Text $ReleaseNotesText)
            images       = $imagesState
            trailers     = $trailersState
        }
    }

    return @{
        schemaVersion         = 1
        version               = $BundleVersion
        productSha256         = (Get-TextSha256Hex -Text (ConvertTo-CanonicalJson -InputObject $Listing.product))
        propertiesSha256      = (Get-TextSha256Hex -Text (ConvertTo-CanonicalJson -InputObject $Listing.properties))
        applicationCategory   = (Get-TextSha256Hex -Text ([string]$Listing.properties.applicationCategory))
        privacyPolicySha256   = (Get-TextSha256Hex -Text $PrivacyPolicyText)
        notesForCertification = (Get-TextSha256Hex -Text ([string]$Listing.notesForCertification))
        listings              = $localesState
    }
}

function Build-BundleCore {
    param(
        [Parameter(Mandatory)][string]$RootDir,
        [Parameter(Mandatory)][string]$BundleVersion,
        [Parameter(Mandatory)][string]$TargetDir,
        [string]$PrevStatePath = '',
        [string]$OverrideReleaseNotes = '',
        [bool]$ForceFull = $false,
        [bool]$SkipSaveState = $false
    )

    $listingPath = Join-Path $RootDir 'store\listing.json'
    if (-not (Test-Path -LiteralPath $listingPath)) {
        throw "Listing file not found: $listingPath"
    }
    $listing = Get-Content -LiteralPath $listingPath -Raw | ConvertFrom-Json

    $cleanVer = $BundleVersion.Trim().TrimStart('v', 'V')
    $notesRel = if ($OverrideReleaseNotes) { $OverrideReleaseNotes } else { "store/release-notes/v$cleanVer.txt" }
    $notesFull = if ([System.IO.Path]::IsPathRooted($notesRel)) { $notesRel } else { Join-Path $RootDir ($notesRel -replace '/', '\') }
    if (-not (Test-Path -LiteralPath $notesFull)) {
        throw "Release notes file not found: $notesFull"
    }
    $releaseNotesText = ((Get-Content -LiteralPath $notesFull -Raw) -replace "`r`n", "`n" -replace "`r", "`n").Trim()

    $privFull = Join-Path $RootDir ($listing.properties.privacyPolicyFile -replace '/', '\')
    if (-not (Test-Path -LiteralPath $privFull)) {
        throw "Privacy policy text file not found: $privFull"
    }
    $privacyText = ((Get-Content -LiteralPath $privFull -Raw) -replace "`r`n", "`n" -replace "`r", "`n").Trim()

    # Resolve previous baseline state
    $prevState = $null
    if (-not $ForceFull) {
        if ($PrevStatePath) {
            $prevState = Read-PreviousState -StatePath $PrevStatePath
        } else {
            $localState = Join-Path $TargetDir 'last-listing-state.json'
            if (Test-Path -LiteralPath $localState) {
                $prevState = Read-PreviousState -StatePath $localState
            }
        }
    }

    $isFull = ($ForceFull -or $null -eq $prevState)
    $mode = if ($isFull) { 'full' } else { 'delta' }
    $baselineVer = if ($prevState) { [string](Get-OptionalProperty -Obj $prevState -Name 'version' -Default '') } else { $null }

    $currentState = Build-CanonicalState `
        -RootDir $RootDir `
        -Listing $listing `
        -BundleVersion $cleanVer `
        -ReleaseNotesText $releaseNotesText `
        -PrivacyPolicyText $privacyText

    $stageDir = Join-Path ([System.IO.Path]::GetTempPath()) ("ha-store-bundle-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

    try {
        $addedFields = New-Object System.Collections.Generic.List[string]
        $updatedFields = New-Object System.Collections.Generic.List[string]
        $removedFields = New-Object System.Collections.Generic.List[string]
        $mediaChanges = New-Object System.Collections.Generic.List[object]
        $unchangedFields = 0
        $unchangedImages = 0
        $unchangedTrailers = 0

        $submissionDelta = @{}
        $stagedFilesToCopy = New-Object System.Collections.Generic.List[object]

        # Top-level API fields
        $prevAppCat = if ($prevState) { [string](Get-OptionalProperty -Obj $prevState -Name 'applicationCategory' -Default '') } else { '' }
        if ($isFull -or $currentState.applicationCategory -cne $prevAppCat) {
            $submissionDelta['applicationCategory'] = [string]$listing.properties.applicationCategory
            if ($isFull) { $addedFields.Add('applicationCategory') } else { $updatedFields.Add('applicationCategory') }
        } else {
            $unchangedFields++
        }

        $prevCert = if ($prevState) { [string](Get-OptionalProperty -Obj $prevState -Name 'notesForCertification' -Default '') } else { '' }
        if ($isFull -or $currentState.notesForCertification -cne $prevCert) {
            $submissionDelta['notesForCertification'] = [string]$listing.notesForCertification
            if ($isFull) { $addedFields.Add('notesForCertification') } else { $updatedFields.Add('notesForCertification') }
        } else {
            $unchangedFields++
        }

        # Properties & privacy policy files
        $prevPropsHash = if ($prevState) { [string](Get-OptionalProperty -Obj $prevState -Name 'propertiesSha256' -Default '') } else { '' }
        $prevProdHash = if ($prevState) { [string](Get-OptionalProperty -Obj $prevState -Name 'productSha256' -Default '') } else { '' }
        $propsChanged = ($isFull -or $currentState.propertiesSha256 -cne $prevPropsHash -or $currentState.productSha256 -cne $prevProdHash)
        if ($propsChanged) {
            $propsObj = @{
                product    = $listing.product
                properties = $listing.properties
            }
            Write-Utf8LfFile -Path (Join-Path $stageDir 'properties.json') -Content (ConvertTo-CanonicalJson -InputObject $propsObj)
            if (-not $isFull) { $updatedFields.Add('properties') } else { $addedFields.Add('properties') }
        } else {
            $unchangedFields++
        }

        $prevPrivHash = if ($prevState) { [string](Get-OptionalProperty -Obj $prevState -Name 'privacyPolicySha256' -Default '') } else { '' }
        $privChanged = ($isFull -or $currentState.privacyPolicySha256 -cne $prevPrivHash)
        if ($privChanged) {
            Write-Utf8LfFile -Path (Join-Path $stageDir 'privacy-policy.txt') -Content $privacyText
            if (-not $isFull) { $updatedFields.Add('privacyPolicy') } else { $addedFields.Add('privacyPolicy') }
        } else {
            $unchangedFields++
        }

        # Per-locale diffs
        $deltaListings = @{}
        $deltaTrailers = New-Object System.Collections.Generic.List[object]
        $anyReleaseNotesChanged = $false

        $prevListings = if ($prevState) { Get-OptionalProperty -Obj $prevState -Name 'listings' } else { $null }

        foreach ($lp in @($listing.listings.PSObject.Properties | Sort-Object Name -CaseSensitive)) {
            $locKey = $lp.Name
            $locApiKey = $locKey.ToLowerInvariant()
            $loc = $lp.Value
            $curLocState = $currentState.listings[$locKey]
            $prevLocState = if ($prevListings) { Get-OptionalProperty -Obj $prevListings -Name $locKey } else { $null }
            $prevLocFields = if ($prevLocState) { Get-OptionalProperty -Obj $prevLocState -Name 'fields' } else { $null }

            $baseListingDelta = @{}

            foreach ($fn in @(
                'title', 'shortTitle', 'sortTitle', 'voiceTitle', 'shortDescription', 'description',
                'features', 'keywords', 'copyrightAndTrademarkInfo', 'licenseTerms',
                'minimumHardware', 'recommendedHardware'
            )) {
                $curVal = Get-OptionalProperty -Obj $loc -Name $fn
                $curHash = if ($curLocState.fields.ContainsKey($fn)) { $curLocState.fields[$fn] } else { $null }
                $prevHash = if ($prevLocFields) { Get-OptionalProperty -Obj $prevLocFields -Name $fn } else { $null }

                if ($null -ne $curHash) {
                    if ($isFull -or $null -eq $prevHash) {
                        $baseListingDelta[$fn] = $curVal
                        $addedFields.Add("listings.$locKey.$fn")
                    } elseif ($curHash -cne [string]$prevHash) {
                        $baseListingDelta[$fn] = $curVal
                        $updatedFields.Add("listings.$locKey.$fn")
                    } else {
                        $unchangedFields++
                    }
                } elseif ($null -ne $prevHash) {
                    $removedFields.Add("listings.$locKey.$fn")
                }
            }

            # Release notes
            $prevNotesHash = if ($prevLocState) { [string](Get-OptionalProperty -Obj $prevLocState -Name 'releaseNotes' -Default '') } else { '' }
            if ($isFull -or $curLocState.releaseNotes -cne $prevNotesHash) {
                $baseListingDelta['releaseNotes'] = $releaseNotesText
                $anyReleaseNotesChanged = $true
                if ($isFull) { $addedFields.Add("listings.$locKey.releaseNotes") } else { $updatedFields.Add("listings.$locKey.releaseNotes") }
            } else {
                $unchangedFields++
            }

            # Images delta
            $prevImages = if ($prevLocState) { Get-OptionalProperty -Obj $prevLocState -Name 'images' } else { $null }
            $deltaImageList = New-Object System.Collections.Generic.List[object]

            foreach ($img in @($loc.images)) {
                $staged = Get-StagedMediaPath -RepoRelPath $img.file
                $curImgState = $curLocState.images[$staged]
                $prevImgState = if ($prevImages) { Get-OptionalProperty -Obj $prevImages -Name $staged } else { $null }

                $isNew = ($isFull -or $null -eq $prevImgState)
                $fileChanged = $isNew -or ($curImgState.fileSha256 -cne [string](Get-OptionalProperty -Obj $prevImgState -Name 'fileSha256' -Default ''))
                $typeChanged = $isNew -or ($curImgState.imageType -cne [string](Get-OptionalProperty -Obj $prevImgState -Name 'imageType' -Default ''))
                $descChanged = $isNew -or ($curImgState.descriptionSha256 -cne [string](Get-OptionalProperty -Obj $prevImgState -Name 'descriptionSha256' -Default ''))

                if ($fileChanged -or $typeChanged) {
                    $deltaImageList.Add(@{
                        fileName    = $staged
                        fileStatus  = 'PendingUpload'
                        imageType   = [string]$img.imageType
                        description = [string]$img.description
                    })
                    $stagedFilesToCopy.Add([pscustomobject]@{
                        Src = (Join-Path $RootDir ($img.file -replace '/', '\'))
                        Dst = $staged
                    })
                    $mediaChanges.Add(@{
                        kind       = 'image'
                        locale     = $locKey
                        fileName   = $staged
                        imageType  = [string]$img.imageType
                        action     = $(if ($isNew) { 'added' } else { 'updated' })
                        fileStatus = 'PendingUpload'
                    })
                } elseif ($descChanged) {
                    $deltaImageList.Add(@{
                        fileName    = $staged
                        fileStatus  = 'Uploaded'
                        imageType   = [string]$img.imageType
                        description = [string]$img.description
                    })
                    $mediaChanges.Add(@{
                        kind       = 'image'
                        locale     = $locKey
                        fileName   = $staged
                        imageType  = [string]$img.imageType
                        action     = 'caption-updated'
                        fileStatus = 'Uploaded'
                    })
                } else {
                    $unchangedImages++
                }
            }

            # Removed images -> PendingDelete
            if (-not $isFull -and $null -ne $prevImages) {
                $prevImgKeys = @($prevImages.PSObject.Properties | Sort-Object Name -CaseSensitive)
                foreach ($pk in $prevImgKeys) {
                    if (-not $curLocState.images.ContainsKey($pk.Name)) {
                        $oldType = [string](Get-OptionalProperty -Obj $pk.Value -Name 'imageType' -Default 'Screenshot')
                        $deltaImageList.Add(@{
                            fileName   = $pk.Name
                            fileStatus = 'PendingDelete'
                            imageType  = $oldType
                        })
                        $mediaChanges.Add(@{
                            kind       = 'image'
                            locale     = $locKey
                            fileName   = $pk.Name
                            imageType  = $oldType
                            action     = 'removed'
                            fileStatus = 'PendingDelete'
                        })
                    }
                }
            }

            if ($deltaImageList.Count -gt 0) {
                $baseListingDelta['images'] = @($deltaImageList.ToArray())
            }

            if ($baseListingDelta.Count -gt 0) {
                $deltaListings[$locApiKey] = @{
                    baseListing = $baseListingDelta
                }
            }

            # Trailers delta (per sub-file: .mp4, .png, .vtt)
            $prevTrailers = if ($prevLocState) { Get-OptionalProperty -Obj $prevLocState -Name 'trailers' } else { $null }
            foreach ($tr in @($loc.trailers)) {
                $vidStaged = Get-StagedMediaPath -RepoRelPath $tr.videoFile
                $thStaged = Get-StagedMediaPath -RepoRelPath $tr.thumbnailFile
                $vttRel = Get-OptionalProperty -Obj $tr -Name 'closedCaptionsFile' -Default ''
                $vttStaged = if ($vttRel) { Get-StagedMediaPath -RepoRelPath $vttRel } else { '' }

                $curTr = $curLocState.trailers[$vidStaged]
                $prevTr = if ($prevTrailers) { Get-OptionalProperty -Obj $prevTrailers -Name $vidStaged } else { $null }

                $isNewTr = ($isFull -or $null -eq $prevTr)
                $vidChanged = $isNewTr -or ($curTr.videoSha256 -cne [string](Get-OptionalProperty -Obj $prevTr -Name 'videoSha256' -Default ''))
                $titleChanged = $isNewTr -or ($curTr.titleSha256 -cne [string](Get-OptionalProperty -Obj $prevTr -Name 'titleSha256' -Default ''))
                $thChanged = $isNewTr -or
                    ($thStaged -cne [string](Get-OptionalProperty -Obj $prevTr -Name 'thumbnailFile' -Default '')) -or
                    ($curTr.thumbnailSha256 -cne [string](Get-OptionalProperty -Obj $prevTr -Name 'thumbnailSha256' -Default ''))
                $thDescChanged = $isNewTr -or ($curTr.thumbnailDescriptionSha256 -cne [string](Get-OptionalProperty -Obj $prevTr -Name 'thumbnailDescriptionSha256' -Default ''))

                $prevVttFile = if ($prevTr) { [string](Get-OptionalProperty -Obj $prevTr -Name 'closedCaptionsFile' -Default '') } else { '' }
                $prevVttHash = if ($prevTr) { [string](Get-OptionalProperty -Obj $prevTr -Name 'closedCaptionsSha256' -Default '') } else { '' }
                $curVttHash = if ($vttStaged) { [string]$curTr['closedCaptionsSha256'] } else { '' }
                $vttChanged = ($vttStaged -cne $prevVttFile) -or ($curVttHash -cne $prevVttHash)

                if (-not ($vidChanged -or $titleChanged -or $thChanged -or $thDescChanged -or $vttChanged)) {
                    $unchangedTrailers++
                    continue
                }

                $vidStatus = if ($vidChanged) { 'PendingUpload' } else { 'Uploaded' }
                $thStatus = if ($thChanged) { 'PendingUpload' } else { 'Uploaded' }
                $vttStatus = if ($vttChanged -and $vttStaged) { 'PendingUpload' } elseif ($vttStaged) { 'Uploaded' } else { '' }

                if ($vidChanged) {
                    $stagedFilesToCopy.Add([pscustomobject]@{ Src = (Join-Path $RootDir ($tr.videoFile -replace '/', '\')); Dst = $vidStaged })
                }
                if ($thChanged) {
                    $stagedFilesToCopy.Add([pscustomobject]@{ Src = (Join-Path $RootDir ($tr.thumbnailFile -replace '/', '\')); Dst = $thStaged })
                }
                if ($vttChanged -and $vttStaged) {
                    $stagedFilesToCopy.Add([pscustomobject]@{ Src = (Join-Path $RootDir ($vttRel -replace '/', '\')); Dst = $vttStaged })
                }

                $assetLocaleObj = @{
                    title     = [string]$tr.title
                    imageList = @(
                        @{
                            fileName    = $thStaged
                            fileStatus  = $thStatus
                            description = [string]$tr.thumbnailDescription
                        }
                    )
                }
                if ($vttStaged) {
                    $assetLocaleObj['closedCaptions'] = @(
                        @{
                            fileName   = $vttStaged
                            fileStatus = $vttStatus
                        }
                    )
                }

                $deltaTrailers.Add(@{
                    videoFileName   = $vidStaged
                    videoFileStatus = $vidStatus
                    trailerAssets   = @{
                        $locApiKey = $assetLocaleObj
                    }
                })

                $mediaChanges.Add(@{
                    kind            = 'trailer'
                    locale          = $locKey
                    videoFileName   = $vidStaged
                    videoFileStatus = $vidStatus
                    thumbnailStatus = $thStatus
                    captionsStatus  = $vttStatus
                    action          = $(if ($isNewTr) { 'added' } else { 'updated' })
                })
            }
        }

        if ($deltaListings.Count -gt 0) {
            $submissionDelta['listings'] = $deltaListings
        }
        if ($deltaTrailers.Count -gt 0) {
            $submissionDelta['trailers'] = @($deltaTrailers.ToArray())
        }

        # Stage conditionally included files
        if ($anyReleaseNotesChanged) {
            Write-Utf8LfFile -Path (Join-Path $stageDir 'release-notes.txt') -Content $releaseNotesText
        }

        if ($submissionDelta.Count -gt 0) {
            Write-Utf8LfFile -Path (Join-Path $stageDir 'submission-api.json') -Content (ConvertTo-CanonicalJson -InputObject $submissionDelta)
        }

        # Copy only changed/added binary media files (deduplicated by destination)
        $copiedDst = @{}
        foreach ($item in $stagedFilesToCopy) {
            if ($copiedDst.ContainsKey($item.Dst)) { continue }
            $copiedDst[$item.Dst] = $true
            $dstFull = Join-Path $stageDir ($item.Dst -replace '/', '\')
            $dstParent = Split-Path -Path $dstFull -Parent
            if (-not (Test-Path -LiteralPath $dstParent)) {
                New-Item -ItemType Directory -Path $dstParent -Force | Out-Null
            }
            Copy-Item -LiteralPath $item.Src -Destination $dstFull -Force
        }

        $hasChanges = ($addedFields.Count -gt 0) -or ($updatedFields.Count -gt 0) -or ($removedFields.Count -gt 0) -or ($mediaChanges.Count -gt 0)

        # Always-included: listing-state.json
        $stateJson = ConvertTo-CanonicalJson -InputObject $currentState
        Write-Utf8LfFile -Path (Join-Path $stageDir 'listing-state.json') -Content $stateJson
        $stateSha256 = Get-FileSha256Hex -Path (Join-Path $stageDir 'listing-state.json')

        # Always-included: changes.json
        $changesObj = @{
            mode            = $mode
            version         = $cleanVer
            baselineVersion = $baselineVer
            hasChanges      = $hasChanges
            addedFields     = @($addedFields.ToArray() | Sort-Object -CaseSensitive)
            updatedFields   = @($updatedFields.ToArray() | Sort-Object -CaseSensitive)
            removedFields   = @($removedFields.ToArray() | Sort-Object -CaseSensitive)
            mediaChanges    = @($mediaChanges.ToArray())
            unchangedCounts = @{
                fields   = $unchangedFields
                images   = $unchangedImages
                trailers = $unchangedTrailers
            }
        }
        Write-Utf8LfFile -Path (Join-Path $stageDir 'changes.json') -Content (ConvertTo-CanonicalJson -InputObject $changesObj)

        # Always-included: partner-center-guide.md
        $guideLines = New-Object System.Collections.Generic.List[string]
        $guideLines.Add("# Partner Center Submission Guide -- Home Assistant App for Windows v$cleanVer")
        $guideLines.Add('')
        $guideLines.Add("- **Product ID**: ``$($listing.product.storeProductId)``")
        $guideLines.Add("- **Package Identity**: ``$($listing.product.packageIdentityName)``")
        $guideLines.Add("- **Bundle Mode**: ``$mode``$(if ($baselineVer) { " (baseline: v$baselineVer)" } else { '' })")
        $guideLines.Add("- **Has Listing Changes**: ``$hasChanges``")
        $guideLines.Add('')
        if (-not $hasChanges) {
            $guideLines.Add('No Partner Center metadata or media changed since the baseline release. Upload the new `.msixupload` package only.')
        } else {
            if ($addedFields.Count -gt 0 -or $updatedFields.Count -gt 0 -or $removedFields.Count -gt 0) {
                $guideLines.Add('## Metadata Fields to Update')
                foreach ($f in @($addedFields.ToArray() + $updatedFields.ToArray() | Sort-Object -Unique)) {
                    $guideLines.Add("- ``$f``")
                }
                foreach ($f in @($removedFields.ToArray() | Sort-Object -Unique)) {
                    $guideLines.Add("- Removed: ``$f``")
                }
                $guideLines.Add('')
            }
            if ($mediaChanges.Count -gt 0) {
                $guideLines.Add('## Media Assets to Upload / Update / Delete')
                foreach ($mc in $mediaChanges) {
                    if ($mc.kind -eq 'image') {
                        $guideLines.Add("- [$($mc.fileStatus)] ``$($mc.fileName)`` ($($mc.imageType), $($mc.action))")
                    } else {
                        $guideLines.Add("- [Trailer $($mc.action)] ``$($mc.videoFileName)`` (video=$($mc.videoFileStatus), thumb=$($mc.thumbnailStatus), captions=$($mc.captionsStatus))")
                    }
                }
                $guideLines.Add('')
            }
            if ($anyReleaseNotesChanged) {
                $guideLines.Add('## What''s New (Release Notes)')
                $guideLines.Add('')
                $guideLines.Add('```text')
                $guideLines.Add($releaseNotesText)
                $guideLines.Add('```')
            }
        }
        Write-Utf8LfFile -Path (Join-Path $stageDir 'partner-center-guide.md') -Content ($guideLines -join "`n")

        # Always-included: bundle-manifest.json (inventory of all other staged files)
        $stageFull = (Resolve-Path -LiteralPath $stageDir).Path.TrimEnd('\')
        $inventory = New-Object System.Collections.Generic.List[object]
        foreach ($sf in @(Get-ChildItem -LiteralPath $stageFull -File -Recurse | Sort-Object FullName -CaseSensitive)) {
            $rel = $sf.FullName.Substring($stageFull.Length + 1) -replace '\\', '/'
            $inventory.Add(@{
                path   = $rel
                bytes  = [long]$sf.Length
                sha256 = (Get-FileSha256Hex -Path $sf.FullName)
            })
        }
        $manifestObj = @{
            schemaVersion = 1
            version       = $cleanVer
            mode          = $mode
            files         = @($inventory.ToArray())
        }
        Write-Utf8LfFile -Path (Join-Path $stageDir 'bundle-manifest.json') -Content (ConvertTo-CanonicalJson -InputObject $manifestObj)

        New-Item -ItemType Directory -Path $TargetDir -Force | Out-Null
        $outFull = (Resolve-Path -LiteralPath $TargetDir).Path
        $zipPath = Join-Path $outFull "HAWindows_${cleanVer}.0_store-listing.zip"
        New-DeterministicZip -StageDir $stageDir -ZipPath $zipPath

        if (-not $SkipSaveState) {
            Write-Utf8LfFile -Path (Join-Path $outFull 'last-listing-state.json') -Content $stateJson
        }

        return [pscustomobject]@{
            ZipPath          = $zipPath
            Mode             = $mode
            HasChanges       = $hasChanges
            StateSha256      = $stateSha256
            HasSubmissionApi = ($submissionDelta.Count -gt 0)
            StagedMediaCount = $copiedDst.Count
        }
    } finally {
        if (Test-Path -LiteralPath $stageDir) {
            Remove-Item -LiteralPath $stageDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

function Invoke-SelfTest {
    param([Parameter(Mandatory)][string]$SourceRepoRoot)

    $tmp = Join-Path ([System.IO.Path]::GetTempPath()) ("ha-bundle-selftest-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $tmp -Force | Out-Null
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)

    try {
        $repo = Join-Path $tmp 'repo'
        $out = Join-Path $tmp 'out'
        New-Item -ItemType Directory -Path (Join-Path $repo 'store\assets') -Force | Out-Null
        New-Item -ItemType Directory -Path (Join-Path $repo 'store\screenshots') -Force | Out-Null
        New-Item -ItemType Directory -Path (Join-Path $repo 'store\trailers') -Force | Out-Null
        New-Item -ItemType Directory -Path (Join-Path $repo 'store\release-notes') -Force | Out-Null

        # Seed deterministic fixture files
        [System.IO.File]::WriteAllText((Join-Path $repo 'store\privacy-policy.txt'), "Privacy policy text.`n", $utf8NoBom)
        [System.IO.File]::WriteAllText((Join-Path $repo 'store\release-notes\v1.0.0.txt'), "Initial release.`n", $utf8NoBom)
        [System.IO.File]::WriteAllText((Join-Path $repo 'store\release-notes\v1.0.1.txt'), "Bug fixes in 1.0.1.`n", $utf8NoBom)
        [System.IO.File]::WriteAllBytes((Join-Path $repo 'store\assets\store-logo-300x300.png'), [byte[]]@(1, 2, 3, 4))
        [System.IO.File]::WriteAllBytes((Join-Path $repo 'store\screenshots\01-main.png'), [byte[]]@(5, 6, 7, 8))
        [System.IO.File]::WriteAllBytes((Join-Path $repo 'store\screenshots\02-extra.png'), [byte[]]@(9, 10, 11, 12))
        [System.IO.File]::WriteAllBytes((Join-Path $repo 'store\trailers\01-demo.mp4'), [byte[]]@(21, 22, 23, 24))
        [System.IO.File]::WriteAllBytes((Join-Path $repo 'store\trailers\01-demo-thumbnail.png'), [byte[]]@(31, 32, 33, 34))
        [System.IO.File]::WriteAllText((Join-Path $repo 'store\trailers\01-demo.en-US.vtt'), "WEBVTT`n`n00:00:00.000 --> 00:00:02.000`nHello`n", $utf8NoBom)

        $makeListing = {
            param([string]$Caption = 'Main view', [bool]$IncludeExtra = $true)
            $imgs = @(
                @{ file = 'store/assets/store-logo-300x300.png'; imageType = 'Icon'; description = 'App icon' },
                @{ file = 'store/screenshots/01-main.png'; imageType = 'Screenshot'; description = $Caption }
            )
            if ($IncludeExtra) {
                $imgs += @{ file = 'store/screenshots/02-extra.png'; imageType = 'Screenshot'; description = 'Extra view' }
            }
            $obj = @{
                schemaVersion         = 1
                product               = @{ storeProductId = '9N36V4TCWQ7S'; packageIdentityName = '56889Shmuelie.Test' }
                properties            = @{ applicationCategory = 'UtilitiesAndTools_HomeAutomation'; privacyPolicyFile = 'store/privacy-policy.txt' }
                notesForCertification = 'Certification notes'
                listings              = @{
                    'en-US' = @{
                        title                     = 'Test App'
                        shortTitle                = 'Test'
                        sortTitle                 = 'Test App'
                        shortDescription          = 'Short desc'
                        description               = 'Plain description'
                        features                  = @('Feature A')
                        keywords                  = @('Home Assistant')
                        copyrightAndTrademarkInfo = 'Copyright'
                        licenseTerms              = ''
                        minimumHardware           = @('Windows 10')
                        recommendedHardware       = @('Windows 11')
                        images                    = $imgs
                        trailers                  = @(
                            @{
                                title                = 'Demo Trailer'
                                videoFile            = 'store/trailers/01-demo.mp4'
                                thumbnailFile        = 'store/trailers/01-demo-thumbnail.png'
                                thumbnailDescription = 'Demo thumb'
                                closedCaptionsFile   = 'store/trailers/01-demo.en-US.vtt'
                            }
                        )
                    }
                }
            }
            Write-Utf8LfFile -Path (Join-Path $repo 'store\listing.json') -Content (ConvertTo-CanonicalJson -InputObject $obj)
        }

        $getZipEntries = {
            param([string]$ZipPath)
            $z = [System.IO.Compression.ZipFile]::OpenRead($ZipPath)
            try { return @($z.Entries | ForEach-Object { $_.FullName }) } finally { $z.Dispose() }
        }
        $readZipJson = {
            param([string]$ZipPath, [string]$EntryName)
            $z = [System.IO.Compression.ZipFile]::OpenRead($ZipPath)
            try {
                $e = $z.GetEntry($EntryName)
                if (-not $e) { return $null }
                $sr = New-Object System.IO.StreamReader($e.Open())
                try { return ($sr.ReadToEnd() | ConvertFrom-Json) } finally { $sr.Dispose() }
            } finally { $z.Dispose() }
        }

        # 1. Full baseline
        & $makeListing 'Main view' $true
        $b1 = Build-BundleCore -RootDir $repo -BundleVersion '1.0.0' -TargetDir (Join-Path $out 'r1') -ForceFull $true -SkipSaveState $true
        if ($b1.Mode -ne 'full' -or -not $b1.HasSubmissionApi -or $b1.StagedMediaCount -ne 6) {
            throw "SelfTest full baseline mismatch: Mode=$($b1.Mode), Api=$($b1.HasSubmissionApi), Media=$($b1.StagedMediaCount)"
        }

        # 2. No-change delta from prior ZIP -> omits submission-api.json and all media
        $b2 = Build-BundleCore -RootDir $repo -BundleVersion '1.0.0' -TargetDir (Join-Path $out 'r2') -PrevStatePath $b1.ZipPath -SkipSaveState $true
        if ($b2.Mode -ne 'delta' -or $b2.HasChanges -or $b2.HasSubmissionApi -or $b2.StagedMediaCount -ne 0) {
            throw "SelfTest no-change delta failed: HasChanges=$($b2.HasChanges), Api=$($b2.HasSubmissionApi), Media=$($b2.StagedMediaCount)"
        }
        if ((& $getZipEntries $b2.ZipPath) -contains 'submission-api.json') {
            throw 'SelfTest no-change delta should omit submission-api.json.'
        }

        # 3. Release-notes-only delta
        $b3 = Build-BundleCore -RootDir $repo -BundleVersion '1.0.1' -TargetDir (Join-Path $out 'r3') -PrevStatePath $b1.ZipPath -SkipSaveState $true
        if (-not $b3.HasChanges -or -not $b3.HasSubmissionApi -or $b3.StagedMediaCount -ne 0) {
            throw "SelfTest release-notes-only delta failed: Media=$($b3.StagedMediaCount)"
        }
        $api3 = & $readZipJson $b3.ZipPath 'submission-api.json'
        if ($api3.listings.'en-us'.baseListing.releaseNotes -ne 'Bug fixes in 1.0.1.') {
            throw 'SelfTest release-notes-only delta missing updated releaseNotes.'
        }

        # 4. Caption edit (Uploaded) + image delete (PendingDelete) + binary edit (PendingUpload)
        [System.IO.File]::WriteAllBytes((Join-Path $repo 'store\assets\store-logo-300x300.png'), [byte[]]@(1, 2, 3, 99))
        & $makeListing 'Updated caption' $false
        $b4 = Build-BundleCore -RootDir $repo -BundleVersion '1.0.1' -TargetDir (Join-Path $out 'r4') -PrevStatePath $b3.ZipPath -SkipSaveState $true
        if ($b4.StagedMediaCount -ne 1) {
            throw "SelfTest image delta should stage only 1 modified binary (got $($b4.StagedMediaCount))."
        }
        $api4 = & $readZipJson $b4.ZipPath 'submission-api.json'
        $imgs4 = @($api4.listings.'en-us'.baseListing.images)
        $iconEntry = $imgs4 | Where-Object { $_.fileName -eq 'assets/store-logo-300x300.png' }
        $capEntry = $imgs4 | Where-Object { $_.fileName -eq 'screenshots/01-main.png' }
        $delEntry = $imgs4 | Where-Object { $_.fileName -eq 'screenshots/02-extra.png' }
        if ($iconEntry.fileStatus -ne 'PendingUpload' -or $capEntry.fileStatus -ne 'Uploaded' -or $delEntry.fileStatus -ne 'PendingDelete') {
            throw "SelfTest image delta statuses wrong: icon=$($iconEntry.fileStatus), cap=$($capEntry.fileStatus), del=$($delEntry.fileStatus)"
        }

        # 5. Trailer .vtt-only delta -> stages ONLY .vtt, marks .mp4 and .png as Uploaded
        [System.IO.File]::WriteAllText((Join-Path $repo 'store\trailers\01-demo.en-US.vtt'), "WEBVTT`n`n00:00:00.000 --> 00:00:02.000`nUpdated caption`n", $utf8NoBom)
        $b5 = Build-BundleCore -RootDir $repo -BundleVersion '1.0.1' -TargetDir (Join-Path $out 'r5') -PrevStatePath $b4.ZipPath -SkipSaveState $true
        if ($b5.StagedMediaCount -ne 1) {
            throw "SelfTest trailer .vtt-only delta should stage only 1 file (got $($b5.StagedMediaCount))."
        }
        $entries5 = & $getZipEntries $b5.ZipPath
        if ($entries5 -contains 'trailers/01-demo.mp4' -or $entries5 -contains 'trailers/01-demo-thumbnail.png' -or ($entries5 -notcontains 'trailers/01-demo.en-US.vtt')) {
            throw "SelfTest trailer .vtt-only delta staged wrong files: $($entries5 -join ', ')"
        }
        $api5 = & $readZipJson $b5.ZipPath 'submission-api.json'
        $tr5 = $api5.trailers[0]
        if ($tr5.videoFileStatus -ne 'Uploaded' -or $tr5.trailerAssets.'en-us'.imageList[0].fileStatus -ne 'Uploaded' -or $tr5.trailerAssets.'en-us'.closedCaptions[0].fileStatus -ne 'PendingUpload') {
            throw 'SelfTest trailer .vtt-only delta fileStatus values incorrect.'
        }

        # 6. -Full override ignores previous baseline
        $b6 = Build-BundleCore -RootDir $repo -BundleVersion '1.0.1' -TargetDir (Join-Path $out 'r6') -PrevStatePath $b5.ZipPath -ForceFull $true -SkipSaveState $true
        if ($b6.Mode -ne 'full' -or $b6.StagedMediaCount -ne 5) {
            throw "SelfTest -Full override failed: Mode=$($b6.Mode), Media=$($b6.StagedMediaCount)"
        }

        Write-Output "Build-StoreSubmissionBundle.ps1 -SelfTest: ALL PASSED SHA256=$($b1.StateSha256)"
    } finally {
        Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
    }
}

if (-not $RepoRoot) {
    $RepoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
} else {
    $RepoRoot = (Resolve-Path -LiteralPath $RepoRoot).Path
}

if ($SelfTest) {
    Invoke-SelfTest -SourceRepoRoot $RepoRoot
    exit 0
}

if (-not $Version) {
    $csprojPath = Join-Path $RepoRoot 'src\HAWindows\HAWindows.csproj'
    [xml]$csproj = Get-Content -LiteralPath $csprojPath -Raw
    $Version = $csproj.SelectSingleNode('/Project/PropertyGroup/Version').InnerText.Trim()
}

if (-not $OutputDir) {
    $OutputDir = Join-Path $RepoRoot 'artifacts\store-bundle'
}

$res = Build-BundleCore `
    -RootDir $RepoRoot `
    -BundleVersion $Version `
    -TargetDir $OutputDir `
    -PrevStatePath $PreviousStatePath `
    -OverrideReleaseNotes $ReleaseNotesPath `
    -ForceFull:$Full `
    -SkipSaveState:$NoSaveState

Write-Host "Built Store submission bundle ($($res.Mode), hasChanges=$($res.HasChanges), media=$($res.StagedMediaCount), SHA256=$($res.StateSha256)): $($res.ZipPath)"
$res
