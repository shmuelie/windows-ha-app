[CmdletBinding()]
param(
    [string]$RepoRoot,
    [string]$ListingPath,
    [string]$SchemaPath,
    [string]$Version,
    [string]$ReleaseNotesPath,
    [string[]]$AllowedJargon = @(),
    [switch]$SkipManifestParity,
    [switch]$SkipMsixAssetCheck,
    [switch]$SkipFfprobe,
    [switch]$SelfTest
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$MaxImageBytes = 50L * 1024L * 1024L
$MaxVideoBytes = 2L * 1024L * 1024L * 1024L
$GuidPattern = '^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$'
$ZeroGuid = '00000000-0000-0000-0000-000000000000'
$LeadingBulletPattern = '^\s*[-*' + [char]0x2022 + ']'

$StoreArtworkSpecs = @{
    'Icon'                     = @(@{ W = 300; H = 300 })
    'StoreLogo9x16'            = @(@{ W = 1440; H = 2160 }, @{ W = 720; H = 1080 })
    'StoreLogoSquare'          = @(@{ W = 1080; H = 1080 }, @{ W = 2160; H = 2160 })
    'PromotionalArt16x9'       = @(@{ W = 1920; H = 1080 }, @{ W = 3840; H = 2160 })
    'SquareIcon358X358'        = @(@{ W = 358; H = 358 })
    'BackgroundImage1000X800'  = @(@{ W = 1000; H = 800 })
    'PromotionalArtwork414X180'= @(@{ W = 414; H = 180 })
}

$AllowedImageTypes = @(
    'Screenshot', 'Icon', 'StoreLogo9x16', 'StoreLogoSquare',
    'PromotionalArt16x9', 'SquareIcon358X358', 'BackgroundImage1000X800', 'PromotionalArtwork414X180'
)

$ImplementationJargonRules = @(
    @{ Label = 'WinUI'; Pattern = '\bWinUI(?:\s*\d+)?\b' },
    @{ Label = 'Native AOT'; Pattern = '\bNative\s+AOT\b' },
    @{ Label = 'AOT'; Pattern = '\bAOT\b' },
    @{ Label = 'self-contained'; Pattern = '\bself-contained\b' },
    @{ Label = 'MSIX'; Pattern = '\bMSIX\b' },
    @{ Label = 'WebView2'; Pattern = '\bWebView2\b' },
    @{ Label = 'externalApp'; Pattern = '\bexternalApp(?:V\d+)?\b' },
    @{ Label = 'DPAPI'; Pattern = '\bDPAPI\b' },
    @{ Label = 'CurrentUser'; Pattern = '\bCurrentUser\b' },
    @{ Label = 'CapabilityAccessManager'; Pattern = '\bCapabilityAccessManager\b' },
    @{ Label = 'WinRT'; Pattern = '\bWinRT\b' },
    @{ Label = 'P/Invoke'; Pattern = '\bP/Invoke\b' },
    @{ Label = '.NET'; Pattern = '(?<![\w.])\.NET(?:\s*\d+(?:\.\d+)*)?\b' },
    @{ Label = 'WPF'; Pattern = '\bWPF\b' },
    @{ Label = 'UWP'; Pattern = '\bUWP\b' },
    @{ Label = 'WinForms'; Pattern = '\bWinForms\b' },
    @{ Label = 'Electron'; Pattern = '\bElectron\b' },
    @{ Label = 'Tauri'; Pattern = '\bTauri\b' },
    @{ Label = 'MAUI'; Pattern = '\bMAUI\b' },
    @{ Label = 'NavigationView'; Pattern = '\bNavigationView\b' },
    @{ Label = 'MicaBackdrop'; Pattern = '\bMicaBackdrop\b' },
    @{ Label = 'CsWinRT'; Pattern = '\bCsWinRT\b' },
    @{ Label = 'CommunityToolkit'; Pattern = '\bCommunityToolkit\b' },
    @{ Label = 'WMI'; Pattern = '\bWMI\b' }
)

function Test-NoImplementationJargon {
    param(
        [AllowEmptyString()][string]$Text,
        [Parameter(Mandatory)][string]$Context,
        [System.Collections.Generic.List[string]]$Errors,
        [string[]]$AllowedTerms = @()
    )

    if ([string]::IsNullOrWhiteSpace($Text)) {
        return
    }

    $allowSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    if ($null -ne $AllowedTerms) {
        foreach ($term in $AllowedTerms) {
            if (-not [string]::IsNullOrWhiteSpace($term)) {
                $null = $allowSet.Add($term.Trim())
            }
        }
    }

    $reportedSpans = New-Object System.Collections.Generic.List[object]
    foreach ($rule in $ImplementationJargonRules) {
        if ($allowSet.Contains($rule.Label)) {
            continue
        }
        $matches = [regex]::Matches($Text, $rule.Pattern, [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
        foreach ($m in $matches) {
            if ($allowSet.Contains($m.Value.Trim())) {
                continue
            }
            $start = $m.Index
            $end = $m.Index + $m.Length
            $covered = $false
            foreach ($span in $reportedSpans) {
                if ($start -ge $span.Start -and $end -le $span.End) {
                    $covered = $true
                    break
                }
            }
            if ($covered) {
                continue
            }
            $reportedSpans.Add([pscustomobject]@{ Start = $start; End = $end })
            $Errors.Add("Implementation jargon '$($m.Value)' is not allowed in shopper-facing field '${Context}'. Move technical details to notesForCertification or hardware requirements.")
        }
    }
}

function Resolve-RepoRelativePath {
    param(
        [Parameter(Mandatory)][string]$RootDir,
        [Parameter(Mandatory)][string]$RelativePath,
        [Parameter(Mandatory)][string]$Label,
        [System.Collections.Generic.List[string]]$Errors
    )

    if ([string]::IsNullOrWhiteSpace($RelativePath)) {
        $Errors.Add("Empty path for $Label.")
        return $null
    }
    if ([System.IO.Path]::IsPathRooted($RelativePath) -or $RelativePath.StartsWith('\') -or $RelativePath.StartsWith('/')) {
        $Errors.Add("Rooted path is not allowed for ${Label}: '$RelativePath'.")
        return $null
    }
    $segments = $RelativePath -split '[/\\]'
    foreach ($seg in $segments) {
        if ($seg -eq '..') {
            $Errors.Add("Path traversal ('..') is not allowed for ${Label}: '$RelativePath'.")
            return $null
        }
    }

    $rootFull = [System.IO.Path]::GetFullPath($RootDir).TrimEnd('\', '/')
    $candidate = [System.IO.Path]::GetFullPath((Join-Path $rootFull ($RelativePath -replace '/', '\')))
    if (-not ($candidate.Equals($rootFull, [System.StringComparison]::OrdinalIgnoreCase) -or
              $candidate.StartsWith($rootFull + '\', [System.StringComparison]::OrdinalIgnoreCase))) {
        $Errors.Add("Resolved path escapes repository root for ${Label}: '$RelativePath'.")
        return $null
    }
    return $candidate
}

function Get-FileSha256Hex {
    param([Parameter(Mandatory)][string]$Path)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $fs = [System.IO.File]::OpenRead($Path)
    try {
        $hash = $sha.ComputeHash($fs)
        return ([BitConverter]::ToString($hash) -replace '-', '').ToLowerInvariant()
    } finally {
        $fs.Dispose()
        $sha.Dispose()
    }
}

function Read-PngDimensions {
    param([Parameter(Mandatory)][string]$FilePath)

    $fs = [System.IO.File]::OpenRead($FilePath)
    try {
        $header = New-Object byte[] 24
        $read = $fs.Read($header, 0, 24)
        if ($read -lt 24) {
            return $null
        }
        $sig = @(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)
        for ($i = 0; $i -lt 8; $i++) {
            if ($header[$i] -ne $sig[$i]) { return $null }
        }
        # IHDR chunk type at bytes 12..15
        if ($header[12] -ne 0x49 -or $header[13] -ne 0x48 -or $header[14] -ne 0x44 -or $header[15] -ne 0x52) {
            return $null
        }
        $w = ([uint32]$header[16] -shl 24) -bor ([uint32]$header[17] -shl 16) -bor ([uint32]$header[18] -shl 8) -bor [uint32]$header[19]
        $h = ([uint32]$header[20] -shl 24) -bor ([uint32]$header[21] -shl 16) -bor ([uint32]$header[22] -shl 8) -bor [uint32]$header[23]
        return [pscustomobject]@{ Width = [int]$w; Height = [int]$h }
    } finally {
        $fs.Dispose()
    }
}

function Test-PngDimensions {
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [Parameter(Mandatory)][string]$Label,
        [System.Collections.Generic.List[string]]$Errors,
        [object[]]$AllowedSizes = $null,
        [int]$MinWidth = 0,
        [int]$MaxWidth = 0,
        [int]$MinHeight = 0,
        [int]$MaxHeight = 0
    )

    if (-not (Test-Path -LiteralPath $FilePath)) {
        $Errors.Add("Missing PNG for ${Label}: $FilePath")
        return $null
    }

    $fi = Get-Item -LiteralPath $FilePath
    if ($fi.Length -le 24) {
        $Errors.Add("PNG file is empty or truncated for ${Label}: $FilePath")
        return $null
    }
    if ($fi.Length -gt $MaxImageBytes) {
        $Errors.Add("PNG exceeds 50 MB Partner Center limit for ${Label}: $($fi.Length) bytes ($FilePath)")
        return $null
    }

    $dims = Read-PngDimensions -FilePath $FilePath
    if ($null -eq $dims) {
        $Errors.Add("Invalid PNG signature or IHDR chunk for ${Label}: $FilePath")
        return $null
    }

    if ($null -ne $AllowedSizes) {
        $matched = $false
        foreach ($pair in $AllowedSizes) {
            if ($dims.Width -eq $pair.W -and $dims.Height -eq $pair.H) {
                $matched = $true
                break
            }
        }
        if (-not $matched) {
            $expectedStr = ($AllowedSizes | ForEach-Object { "$($_.W)x$($_.H)" }) -join ' or '
            $Errors.Add("PNG dimension mismatch for ${Label}: got $($dims.Width)x$($dims.Height), expected $expectedStr ($FilePath)")
        }
    } elseif ($MinWidth -gt 0) {
        if ($dims.Width -lt $MinWidth -or $dims.Width -gt $MaxWidth -or $dims.Height -lt $MinHeight -or $dims.Height -gt $MaxHeight) {
            $Errors.Add("PNG dimensions out of range for ${Label}: got $($dims.Width)x$($dims.Height), expected ${MinWidth}x${MinHeight}..${MaxWidth}x${MaxHeight} ($FilePath)")
        }
    }
    return $dims
}

function Test-IcoHeader {
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [int]$MinImages = 4,
        [System.Collections.Generic.List[string]]$Errors
    )

    if (-not (Test-Path -LiteralPath $FilePath)) {
        $Errors.Add("Missing ICO file: $FilePath")
        return
    }
    $bytes = [System.IO.File]::ReadAllBytes($FilePath)
    if ($bytes.Length -lt 22) {
        $Errors.Add("ICO file too small: $FilePath")
        return
    }
    $reserved = [BitConverter]::ToUInt16($bytes, 0)
    $icoType = [BitConverter]::ToUInt16($bytes, 2)
    $count = [BitConverter]::ToUInt16($bytes, 4)
    if ($reserved -ne 0 -or $icoType -ne 1 -or $count -lt $MinImages) {
        $Errors.Add("Invalid ICONDIR header in $FilePath (reserved=$reserved, type=$icoType, count=$count, expected count >= $MinImages).")
    }
}

function Test-Mp4ContainerAtoms {
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [Parameter(Mandatory)][string]$Label,
        [System.Collections.Generic.List[string]]$Errors
    )

    if (-not (Test-Path -LiteralPath $FilePath)) {
        $Errors.Add("Missing MP4 trailer for ${Label}: $FilePath")
        return $false
    }

    $fi = Get-Item -LiteralPath $FilePath
    if ($fi.Length -lt 16) {
        $Errors.Add("MP4 file is empty or truncated for ${Label}: $FilePath")
        return $false
    }
    if ($fi.Length -gt $MaxVideoBytes) {
        $Errors.Add("MP4 exceeds 2 GB Partner Center limit for ${Label}: $($fi.Length) bytes")
        return $false
    }

    $hasFtyp = $false
    $moovOffset = -1L
    $mdatOffset = -1L

    $fs = [System.IO.File]::OpenRead($FilePath)
    try {
        $hdr = New-Object byte[] 8
        $ext = New-Object byte[] 8
        while ($fs.Position + 8 -le $fs.Length) {
            $atomPos = $fs.Position
            $read = $fs.Read($hdr, 0, 8)
            if ($read -lt 8) { break }

            $size32 = ([uint64]$hdr[0] -shl 24) -bor ([uint64]$hdr[1] -shl 16) -bor ([uint64]$hdr[2] -shl 8) -bor [uint64]$hdr[3]
            $atomType = [System.Text.Encoding]::ASCII.GetString($hdr, 4, 4)

            [int64]$atomSize = 0
            if ($size32 -eq 1) {
                if ($fs.Read($ext, 0, 8) -lt 8) { break }
                $size64 = ([uint64]$ext[0] -shl 56) -bor ([uint64]$ext[1] -shl 48) -bor ([uint64]$ext[2] -shl 40) -bor ([uint64]$ext[3] -shl 32) -bor
                          ([uint64]$ext[4] -shl 24) -bor ([uint64]$ext[5] -shl 16) -bor ([uint64]$ext[6] -shl 8) -bor [uint64]$ext[7]
                $atomSize = [int64]$size64
            } elseif ($size32 -eq 0) {
                $atomSize = $fs.Length - $atomPos
            } else {
                $atomSize = [int64]$size32
            }

            if ($atomSize -lt 8 -or ($atomPos + $atomSize) -gt $fs.Length) {
                $Errors.Add("Malformed MP4 atom '$atomType' at offset $atomPos in ${Label} ($FilePath).")
                return $false
            }

            if ($atomType -eq 'ftyp') { $hasFtyp = $true }
            elseif ($atomType -eq 'moov' -and $moovOffset -lt 0) { $moovOffset = $atomPos }
            elseif ($atomType -eq 'mdat' -and $mdatOffset -lt 0) { $mdatOffset = $atomPos }

            $fs.Position = $atomPos + $atomSize
        }
    } finally {
        $fs.Dispose()
    }

    $ok = $true
    if (-not $hasFtyp) {
        $Errors.Add("MP4 missing 'ftyp' atom for ${Label}: $FilePath")
        $ok = $false
    }
    if ($moovOffset -lt 0) {
        $Errors.Add("MP4 missing 'moov' atom for ${Label}: $FilePath")
        $ok = $false
    }
    if ($mdatOffset -lt 0) {
        $Errors.Add("MP4 missing 'mdat' atom for ${Label}: $FilePath")
        $ok = $false
    }
    if ($moovOffset -ge 0 -and $mdatOffset -ge 0 -and $moovOffset -ge $mdatOffset) {
        $Errors.Add("MP4 is not Fast Start (moov at $moovOffset >= mdat at $mdatOffset) for ${Label}: $FilePath")
        $ok = $false
    }
    return $ok
}

function Test-Mp4WithFfprobe {
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [Parameter(Mandatory)][string]$Label,
        [System.Collections.Generic.List[string]]$Errors
    )

    $ffprobe = Get-Command ffprobe -ErrorAction SilentlyContinue
    if (-not $ffprobe) { return }

    $jsonText = (& $ffprobe.Source -v error -print_format json -show_streams $FilePath) -join "`n"
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($jsonText)) {
        $Errors.Add("ffprobe failed to inspect ${Label}: $FilePath")
        return
    }
    $probe = $jsonText | ConvertFrom-Json
    $vStream = @($probe.streams | Where-Object { $_.codec_type -eq 'video' }) | Select-Object -First 1
    $aStream = @($probe.streams | Where-Object { $_.codec_type -eq 'audio' }) | Select-Object -First 1

    if (-not $vStream) {
        $Errors.Add("ffprobe: no video stream in ${Label}: $FilePath")
    } else {
        if ([int]$vStream.width -ne 1920 -or [int]$vStream.height -ne 1080) {
            $Errors.Add("ffprobe: video dimensions in ${Label} are $($vStream.width)x$($vStream.height), expected 1920x1080.")
        }
        if ($vStream.codec_name -ine 'h264' -or $vStream.codec_tag_string -ine 'avc1') {
            $Errors.Add("ffprobe: video codec in ${Label} is $($vStream.codec_name)/$($vStream.codec_tag_string), expected h264/avc1.")
        }
        if ($vStream.profile -notlike '*High*') {
            $Errors.Add("ffprobe: video profile in ${Label} is '$($vStream.profile)', expected High.")
        }
        if ($vStream.pix_fmt -ine 'yuv420p') {
            $Errors.Add("ffprobe: video pixel format in ${Label} is '$($vStream.pix_fmt)', expected yuv420p.")
        }
        if ($vStream.PSObject.Properties['field_order'] -and $vStream.field_order -and $vStream.field_order -notin @('progressive', 'unknown')) {
            $Errors.Add("ffprobe: video in ${Label} is not progressive (field_order=$($vStream.field_order)).")
        }
    }

    if (-not $aStream) {
        $Errors.Add("ffprobe: no audio stream in ${Label} (Partner Center requires stereo AAC-LC audio).")
    } else {
        if ($aStream.codec_name -ine 'aac' -or $aStream.profile -notlike '*LC*') {
            $Errors.Add("ffprobe: audio codec/profile in ${Label} is $($aStream.codec_name)/$($aStream.profile), expected aac/LC.")
        }
        if ([int]$aStream.sample_rate -ne 48000) {
            $Errors.Add("ffprobe: audio sample rate in ${Label} is $($aStream.sample_rate), expected 48000 Hz.")
        }
        if ([int]$aStream.channels -lt 2) {
            $Errors.Add("ffprobe: audio channels in ${Label} is $($aStream.channels), expected >= 2 (stereo).")
        }
    }
}

function Normalize-PrivacyMarkdownToText {
    param([Parameter(Mandatory)][string]$Markdown)

    $text = $Markdown -replace "`r`n", "`n" -replace "`r", "`n"
    $text = [regex]::Replace($text, '\[([^\]]+)\]\((https?://[^)]+)\)', {
        param($m)
        $label = $m.Groups[1].Value
        $url = $m.Groups[2].Value
        if ($url -like "*$label*") { return $url }
        return "$label ($url)"
    })
    $text = [regex]::Replace($text, '(?m)^#{1,6}\s+', '')
    $text = $text -replace '\*\*([^*]+)\*\*', '$1'
    $text = $text -replace '`([^`]+)`', '$1'
    $lines = $text -split "`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' }
    return ($lines -join "`n")
}

function Normalize-PlainText {
    param([Parameter(Mandatory)][string]$Text)
    $norm = $Text -replace "`r`n", "`n" -replace "`r", "`n"
    $lines = $norm -split "`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' }
    return ($lines -join "`n")
}

function Test-ObjectKeysAllowed {
    param(
        [Parameter(Mandatory)]$Obj,
        [Parameter(Mandatory)][string[]]$AllowedKeys,
        [Parameter(Mandatory)][string]$Context,
        [System.Collections.Generic.List[string]]$Errors
    )

    foreach ($prop in $Obj.PSObject.Properties) {
        if ($AllowedKeys -notcontains $prop.Name) {
            $Errors.Add("Unexpected property '$($prop.Name)' in $Context.")
        }
    }
}

function Test-StringField {
    param(
        [Parameter(Mandatory)]$Obj,
        [Parameter(Mandatory)][string]$Name,
        [int]$MinLength = 1,
        [int]$MaxLength = 100000,
        [string]$Pattern = '',
        [bool]$Required = $true,
        [string]$Context = 'listing',
        [System.Collections.Generic.List[string]]$Errors
    )

    $prop = $Obj.PSObject.Properties[$Name]
    if ($null -eq $prop -or $null -eq $prop.Value) {
        if ($Required) {
            $Errors.Add("Missing required field '$Name' in $Context.")
        }
        return $null
    }
    if ($prop.Value -isnot [string]) {
        $Errors.Add("Field '$Name' in $Context must be a string.")
        return $null
    }
    $val = [string]$prop.Value
    if ($val.Length -lt $MinLength) {
        $Errors.Add("Field '$Name' in $Context is too short ($($val.Length) < $MinLength).")
    }
    if ($val.Length -gt $MaxLength) {
        $Errors.Add("Field '$Name' in $Context exceeds max length ($($val.Length) > $MaxLength).")
    }
    if ($Pattern -and ($val -notmatch $Pattern)) {
        $Errors.Add("Field '$Name' in $Context does not match required pattern '$Pattern'.")
    }
    return $val
}

function Invoke-StoreListingValidation {
    param(
        [Parameter(Mandatory)][string]$RootDir,
        [Parameter(Mandatory)][string]$ListingFile,
        [Parameter(Mandatory)][string]$SchemaFile,
        [string]$TargetVersion = '',
        [string]$OverrideReleaseNotes = '',
        [string[]]$AllowedJargonTerms = @(),
        [bool]$CheckManifest = $true,
        [bool]$CheckMsixAssets = $true,
        [bool]$RunFfprobe = $true
    )

    $errors = New-Object System.Collections.Generic.List[string]
    $warnings = New-Object System.Collections.Generic.List[string]

    if (-not (Test-Path -LiteralPath $SchemaFile)) {
        $errors.Add("Schema file not found: $SchemaFile")
        return [pscustomobject]@{ Errors = $errors; Warnings = $warnings }
    }
    try {
        $schemaObj = Get-Content -LiteralPath $SchemaFile -Raw | ConvertFrom-Json
        if ($schemaObj.PSObject.Properties['$schema'] -and $schemaObj.'$schema' -ne 'https://json-schema.org/draft/2020-12/schema') {
            $errors.Add("Schema must declare Draft 2020-12 (`$schema = https://json-schema.org/draft/2020-12/schema).")
        }
    } catch {
        $errors.Add("Schema file is not valid JSON ($SchemaFile): $($_.Exception.Message)")
        return [pscustomobject]@{ Errors = $errors; Warnings = $warnings }
    }

    if (-not (Test-Path -LiteralPath $ListingFile)) {
        $errors.Add("Listing file not found: $ListingFile")
        return [pscustomobject]@{ Errors = $errors; Warnings = $warnings }
    }

    $listing = $null
    try {
        $listing = Get-Content -LiteralPath $ListingFile -Raw | ConvertFrom-Json
    } catch {
        $errors.Add("Listing file is not valid JSON ($ListingFile): $($_.Exception.Message)")
        return [pscustomobject]@{ Errors = $errors; Warnings = $warnings }
    }

    # 1. Top-level closed structure (no hardcoded releaseNotesPath)
    $allowedTop = @('$schema', 'schemaVersion', 'product', 'properties', 'notesForCertification', 'listings')
    Test-ObjectKeysAllowed -Obj $listing -AllowedKeys $allowedTop -Context 'listing.json' -Errors $errors

    if ($null -eq $listing.PSObject.Properties['schemaVersion'] -or $listing.schemaVersion -ne 1) {
        $errors.Add("Field 'schemaVersion' must equal 1.")
    }

    # 2. product section
    $product = $null
    if ($null -eq $listing.PSObject.Properties['product'] -or $null -eq $listing.product) {
        $errors.Add("Missing required section 'product'.")
    } else {
        $product = $listing.product
        Test-ObjectKeysAllowed -Obj $product -AllowedKeys @(
            'storeProductId', 'packageIdentityName', 'publisher', 'publisherDisplayName',
            'phoneProductId', 'phonePublisherId', 'manifestDisplayName', 'executionAlias',
            'targetDeviceFamily', 'minOsVersion', 'architectures'
        ) -Context 'product' -Errors $errors

        $null = Test-StringField -Obj $product -Name 'storeProductId' -Pattern '^9[A-Z0-9]{11}$' -Context 'product' -Errors $errors
        $null = Test-StringField -Obj $product -Name 'packageIdentityName' -MinLength 3 -MaxLength 50 -Context 'product' -Errors $errors
        $pubVal = Test-StringField -Obj $product -Name 'publisher' -MinLength 4 -Context 'product' -Errors $errors
        $null = Test-StringField -Obj $product -Name 'publisherDisplayName' -MinLength 1 -MaxLength 256 -Context 'product' -Errors $errors
        $ppIdVal = Test-StringField -Obj $product -Name 'phoneProductId' -Pattern $GuidPattern -Required $false -Context 'product' -Errors $errors
        if ($ppIdVal -and $ppIdVal -eq $ZeroGuid) {
            $errors.Add("product.phoneProductId must not be an all-zero GUID.")
        }
        $pPubVal = Test-StringField -Obj $product -Name 'phonePublisherId' -Pattern $GuidPattern -Context 'product' -Errors $errors
        if ($pPubVal -and $pPubVal -eq $ZeroGuid) {
            $errors.Add("product.phonePublisherId must not be an all-zero GUID.")
        }
        if ($pubVal -and $pPubVal -and $pubVal -match '^CN=(.+)$') {
            if ($Matches[1] -ine $pPubVal) {
                $errors.Add("product.phonePublisherId ('$pPubVal') must match product.publisher GUID ('$($Matches[1])').")
            }
        }
        $null = Test-StringField -Obj $product -Name 'manifestDisplayName' -MinLength 1 -Context 'product' -Errors $errors
        $null = Test-StringField -Obj $product -Name 'executionAlias' -MinLength 1 -Required $false -Context 'product' -Errors $errors
        $tdf = Test-StringField -Obj $product -Name 'targetDeviceFamily' -Context 'product' -Errors $errors
        if ($tdf -and $tdf -cne 'Windows.Desktop') {
            $errors.Add("product.targetDeviceFamily must be 'Windows.Desktop' (got '$tdf').")
        }
        $null = Test-StringField -Obj $product -Name 'minOsVersion' -Pattern '^\d+\.\d+\.\d+\.\d+$' -Context 'product' -Errors $errors

        if ($null -eq $product.PSObject.Properties['architectures'] -or @($product.architectures).Count -lt 1) {
            $errors.Add("product.architectures must be a non-empty array.")
        } else {
            foreach ($a in @($product.architectures)) {
                if ($a -notin @('x64', 'ARM64')) {
                    $errors.Add("Invalid architecture '$a' in product.architectures (allowed: x64, ARM64).")
                }
            }
        }
    }

    # 3. properties section
    $props = $null
    if ($null -eq $listing.PSObject.Properties['properties'] -or $null -eq $listing.properties) {
        $errors.Add("Missing required section 'properties'.")
    } else {
        $props = $listing.properties
        Test-ObjectKeysAllowed -Obj $props -AllowedKeys @(
            'applicationCategory', 'primaryCategory', 'subcategory', 'secondaryCategory',
            'pricing', 'websiteUrl', 'supportUrl', 'privacyPolicyUrl', 'privacyPolicyFile',
            'collectsPersonalInformation', 'capabilities', 'appExtensions'
        ) -Context 'properties' -Errors $errors

        $null = Test-StringField -Obj $props -Name 'applicationCategory' -MinLength 1 -Context 'properties' -Errors $errors
        $null = Test-StringField -Obj $props -Name 'primaryCategory' -MinLength 1 -Context 'properties' -Errors $errors
        $null = Test-StringField -Obj $props -Name 'subcategory' -MinLength 0 -Context 'properties' -Errors $errors
        $null = Test-StringField -Obj $props -Name 'secondaryCategory' -MinLength 0 -Required $false -Context 'properties' -Errors $errors
        $null = Test-StringField -Obj $props -Name 'websiteUrl' -Pattern '^https://' -Context 'properties' -Errors $errors
        $null = Test-StringField -Obj $props -Name 'supportUrl' -Pattern '^https://' -Context 'properties' -Errors $errors
        $null = Test-StringField -Obj $props -Name 'privacyPolicyUrl' -Pattern '^https://' -Context 'properties' -Errors $errors
        $privFileRel = Test-StringField -Obj $props -Name 'privacyPolicyFile' -MinLength 1 -Context 'properties' -Errors $errors

        if ($null -eq $props.PSObject.Properties['pricing'] -or $null -eq $props.pricing) {
            $errors.Add("Missing required field 'properties.pricing'.")
        } else {
            Test-ObjectKeysAllowed -Obj $props.pricing -AllowedKeys @('tier', 'freeTrial') -Context 'properties.pricing' -Errors $errors
            $null = Test-StringField -Obj $props.pricing -Name 'tier' -MinLength 1 -Context 'properties.pricing' -Errors $errors
            if ($null -eq $props.pricing.PSObject.Properties['freeTrial'] -or $props.pricing.freeTrial -isnot [bool]) {
                $errors.Add("properties.pricing.freeTrial must be a boolean.")
            }
        }
        if ($null -eq $props.PSObject.Properties['collectsPersonalInformation'] -or $props.collectsPersonalInformation -isnot [bool]) {
            $errors.Add("properties.collectsPersonalInformation must be a boolean.")
        }
        if ($null -eq $props.PSObject.Properties['capabilities']) {
            $errors.Add("Missing required field 'properties.capabilities'.")
        }
        if ($null -eq $props.PSObject.Properties['appExtensions']) {
            $errors.Add("Missing required field 'properties.appExtensions'.")
        } else {
            foreach ($ext in @($props.appExtensions)) {
                Test-ObjectKeysAllowed -Obj $ext -AllowedKeys @('category', 'value') -Context 'properties.appExtensions[]' -Errors $errors
                $null = Test-StringField -Obj $ext -Name 'category' -MinLength 1 -Context 'properties.appExtensions[]' -Errors $errors
                $null = Test-StringField -Obj $ext -Name 'value' -MinLength 1 -Context 'properties.appExtensions[]' -Errors $errors
            }
        }

        # Privacy policy parity
        if ($privFileRel) {
            $privTxtPath = Resolve-RepoRelativePath -RootDir $RootDir -RelativePath $privFileRel -Label 'properties.privacyPolicyFile' -Errors $errors
            if ($privTxtPath) {
                if (-not (Test-Path -LiteralPath $privTxtPath)) {
                    $errors.Add("Privacy policy text file not found: $privTxtPath")
                } else {
                    $txtRaw = Get-Content -LiteralPath $privTxtPath -Raw
                    if ([string]::IsNullOrWhiteSpace($txtRaw)) {
                        $errors.Add("Privacy policy text file is empty: $privTxtPath")
                    }
                    $privMdPath = Join-Path $RootDir 'PRIVACY.md'
                    $docsPrivPath = Join-Path $RootDir 'docs\privacy.md'
                    if (-not (Test-Path -LiteralPath $docsPrivPath)) {
                        $errors.Add("Public docs privacy page missing: $docsPrivPath")
                    }
                    if (-not (Test-Path -LiteralPath $privMdPath)) {
                        $errors.Add("Root PRIVACY.md missing: $privMdPath")
                    } else {
                        $mdNorm = Normalize-PrivacyMarkdownToText -Markdown (Get-Content -LiteralPath $privMdPath -Raw)
                        $txtNorm = Normalize-PlainText -Text $txtRaw
                        if ($mdNorm -cne $txtNorm) {
                            $errors.Add("Privacy policy content drift: PRIVACY.md and $privFileRel are out of sync.")
                        }
                    }
                }
            }
        }
    }

    # 4. notesForCertification
    $certNotes = Test-StringField -Obj $listing -Name 'notesForCertification' -MinLength 20 -MaxLength 4000 -Context 'listing.json' -Errors $errors
    if ($certNotes -and $props -and $props.PSObject.Properties['capabilities']) {
        foreach ($cap in @($props.capabilities)) {
            if ($cap -eq 'runFullTrust' -and ($certNotes -notmatch 'runFullTrust')) {
                $errors.Add("notesForCertification must justify restricted capability 'runFullTrust'.")
            }
        }
    }

    # 5. listings.<locale>
    if ($null -eq $listing.PSObject.Properties['listings'] -or $null -eq $listing.listings) {
        $errors.Add("Missing required section 'listings'.")
    } else {
        $localeProps = @($listing.listings.PSObject.Properties)
        if ($localeProps.Count -lt 1) {
            $errors.Add("listings must contain at least one locale.")
        }
        foreach ($lp in $localeProps) {
            $locName = $lp.Name
            $locCtx = "listings.$locName"
            if ($locName -notmatch '^[a-z]{2}-[A-Z]{2}$') {
                $errors.Add("Invalid locale key '$locName' in listings (expected xx-YY).")
            }
            $loc = $lp.Value
            Test-ObjectKeysAllowed -Obj $loc -AllowedKeys @(
                'title', 'shortTitle', 'sortTitle', 'voiceTitle', 'shortDescription', 'description',
                'features', 'keywords', 'copyrightAndTrademarkInfo', 'licenseTerms',
                'minimumHardware', 'recommendedHardware', 'images', 'trailers'
            ) -Context $locCtx -Errors $errors

            $titleVal = Test-StringField -Obj $loc -Name 'title' -MinLength 1 -MaxLength 200 -Context $locCtx -Errors $errors
            $shortTitleVal = Test-StringField -Obj $loc -Name 'shortTitle' -MinLength 0 -MaxLength 50 -Context $locCtx -Errors $errors
            $sortTitleVal = Test-StringField -Obj $loc -Name 'sortTitle' -MinLength 0 -MaxLength 255 -Context $locCtx -Errors $errors
            $voiceTitleVal = Test-StringField -Obj $loc -Name 'voiceTitle' -MinLength 0 -MaxLength 255 -Required $false -Context $locCtx -Errors $errors

            Test-NoImplementationJargon -Text $titleVal -Context "${locCtx}.title" -Errors $errors -AllowedTerms $AllowedJargonTerms
            Test-NoImplementationJargon -Text $shortTitleVal -Context "${locCtx}.shortTitle" -Errors $errors -AllowedTerms $AllowedJargonTerms
            Test-NoImplementationJargon -Text $sortTitleVal -Context "${locCtx}.sortTitle" -Errors $errors -AllowedTerms $AllowedJargonTerms
            Test-NoImplementationJargon -Text $voiceTitleVal -Context "${locCtx}.voiceTitle" -Errors $errors -AllowedTerms $AllowedJargonTerms

            $shortDesc = Test-StringField -Obj $loc -Name 'shortDescription' -MinLength 1 -MaxLength 1000 -Context $locCtx -Errors $errors
            if ($shortDesc -and $shortDesc.Length -gt 270) {
                $warnings.Add("${locCtx}.shortDescription is $($shortDesc.Length) chars (> 270 recommended to avoid Store truncation).")
            }
            Test-NoImplementationJargon -Text $shortDesc -Context "${locCtx}.shortDescription" -Errors $errors -AllowedTerms $AllowedJargonTerms

            $desc = Test-StringField -Obj $loc -Name 'description' -MinLength 1 -MaxLength 10000 -Context $locCtx -Errors $errors
            if ($desc) {
                if ($desc -match '<[a-zA-Z/][^>]*>') {
                    $errors.Add("${locCtx}.description must be plain text (HTML tags are rejected by Partner Center).")
                }
                if ($desc -imatch '(?:https?://|www\.)') {
                    $errors.Add("${locCtx}.description must not contain URLs (https://, http://, or www.).")
                }
                Test-NoImplementationJargon -Text $desc -Context "${locCtx}.description" -Errors $errors -AllowedTerms $AllowedJargonTerms
            }

            # features: 1..20, <= 200 chars, no leading bullet
            if ($null -eq $loc.PSObject.Properties['features']) {
                $errors.Add("Missing required field '${locCtx}.features'.")
            } else {
                $feats = @($loc.features)
                if ($feats.Count -lt 1 -or $feats.Count -gt 20) {
                    $errors.Add("${locCtx}.features must have 1..20 items (got $($feats.Count)).")
                }
                for ($i = 0; $i -lt $feats.Count; $i++) {
                    $f = [string]$feats[$i]
                    if ($f.Length -lt 1 -or $f.Length -gt 200) {
                        $errors.Add("${locCtx}.features[$i] length must be 1..200 (got $($f.Length)).")
                    }
                    if ($f -match $LeadingBulletPattern) {
                        $errors.Add("${locCtx}.features[$i] must not start with a leading bullet ('-', '*', or bullet).")
                    }
                    Test-NoImplementationJargon -Text $f -Context "${locCtx}.features[$i]" -Errors $errors -AllowedTerms $AllowedJargonTerms
                }
            }

            # keywords: 1..7 unique, <= 40 chars each, <= 21 total separate words across all keywords
            if ($null -eq $loc.PSObject.Properties['keywords']) {
                $errors.Add("Missing required field '${locCtx}.keywords'.")
            } else {
                $kws = @($loc.keywords)
                if ($kws.Count -lt 1 -or $kws.Count -gt 7) {
                    $errors.Add("${locCtx}.keywords must have 1..7 items (got $($kws.Count)).")
                }
                $seenKw = @{}
                $totalWords = 0
                for ($i = 0; $i -lt $kws.Count; $i++) {
                    $kw = ([string]$kws[$i]).Trim()
                    if ($kw.Length -lt 1 -or $kw.Length -gt 40) {
                        $errors.Add("${locCtx}.keywords[$i] length must be 1..40 (got $($kw.Length)).")
                    }
                    Test-NoImplementationJargon -Text $kw -Context "${locCtx}.keywords[$i]" -Errors $errors -AllowedTerms $AllowedJargonTerms
                    $keyLower = $kw.ToLowerInvariant()
                    if ($seenKw.ContainsKey($keyLower)) {
                        $errors.Add("Duplicate keyword '$kw' in ${locCtx}.keywords.")
                    } else {
                        $seenKw[$keyLower] = $true
                    }
                    if ($kw.Length -gt 0) {
                        $words = @($kw -split '\s+' | Where-Object { $_ -ne '' })
                        $totalWords += $words.Count
                    }
                }
                if ($totalWords -gt 21) {
                    $errors.Add("${locCtx}.keywords exceeds Partner Center 21-total-word limit (got $totalWords words across $($kws.Count) keywords).")
                }
            }

            $null = Test-StringField -Obj $loc -Name 'copyrightAndTrademarkInfo' -MinLength 0 -MaxLength 200 -Context $locCtx -Errors $errors
            $null = Test-StringField -Obj $loc -Name 'licenseTerms' -MinLength 0 -MaxLength 10000 -Context $locCtx -Errors $errors

            foreach ($hwField in @('minimumHardware', 'recommendedHardware')) {
                if ($null -eq $loc.PSObject.Properties[$hwField]) {
                    $errors.Add("Missing required field '${locCtx}.${hwField}'.")
                } else {
                    $hwItems = @($loc.$hwField)
                    if ($hwItems.Count -gt 11) {
                        $errors.Add("${locCtx}.${hwField} must have <= 11 items (got $($hwItems.Count)).")
                    }
                    for ($i = 0; $i -lt $hwItems.Count; $i++) {
                        $hw = [string]$hwItems[$i]
                        if ($hw.Length -lt 1 -or $hw.Length -gt 200) {
                            $errors.Add("${locCtx}.${hwField}[$i] length must be 1..200 (got $($hw.Length)).")
                        }
                        if ($hw -match $LeadingBulletPattern) {
                            $errors.Add("${locCtx}.${hwField}[$i] must not start with a leading bullet.")
                        }
                    }
                }
            }

            # images[]
            $imageTypeCounts = @{}
            $allImageHashes = @{}
            $allImagePaths = @{}
            if ($null -eq $loc.PSObject.Properties['images']) {
                $errors.Add("Missing required field '${locCtx}.images'.")
            } else {
                $imgs = @($loc.images)
                for ($i = 0; $i -lt $imgs.Count; $i++) {
                    $img = $imgs[$i]
                    $imgCtx = "${locCtx}.images[$i]"
                    Test-ObjectKeysAllowed -Obj $img -AllowedKeys @('file', 'imageType', 'description') -Context $imgCtx -Errors $errors
                    $imgRel = Test-StringField -Obj $img -Name 'file' -MinLength 1 -Context $imgCtx -Errors $errors
                    $imgType = Test-StringField -Obj $img -Name 'imageType' -MinLength 1 -Context $imgCtx -Errors $errors
                    $imgDesc = Test-StringField -Obj $img -Name 'description' -MinLength 0 -MaxLength 200 -Context $imgCtx -Errors $errors
                    Test-NoImplementationJargon -Text $imgDesc -Context "${imgCtx}.description" -Errors $errors -AllowedTerms $AllowedJargonTerms

                    if ($imgType -and ($AllowedImageTypes -notcontains $imgType)) {
                        $errors.Add("Invalid imageType '$imgType' in $imgCtx (must be exact Partner Center API enum).")
                        continue
                    }

                    if ($imgType) {
                        if (-not $imageTypeCounts.ContainsKey($imgType)) { $imageTypeCounts[$imgType] = 0 }
                        $imageTypeCounts[$imgType]++
                    }

                    if ($imgRel) {
                        $imgPath = Resolve-RepoRelativePath -RootDir $RootDir -RelativePath $imgRel -Label "$imgCtx.file" -Errors $errors
                        if ($imgPath) {
                            if ($imgType -eq 'Screenshot') {
                                $null = Test-PngDimensions -FilePath $imgPath -Label $imgCtx -Errors $errors -MinWidth 1366 -MaxWidth 3840 -MinHeight 768 -MaxHeight 2160
                            } elseif ($imgType -and $StoreArtworkSpecs.ContainsKey($imgType)) {
                                $null = Test-PngDimensions -FilePath $imgPath -Label "$imgCtx ($imgType)" -Errors $errors -AllowedSizes $StoreArtworkSpecs[$imgType]
                            }
                            if (Test-Path -LiteralPath $imgPath) {
                                $allImagePaths[$imgPath.ToLowerInvariant()] = $true
                                $allImageHashes[(Get-FileSha256Hex -Path $imgPath)] = $imgRel
                            }
                        }
                    }
                }

                # Verify all 7 Partner Center artwork types exist exactly once
                foreach ($reqType in $StoreArtworkSpecs.Keys) {
                    $cnt = if ($imageTypeCounts.ContainsKey($reqType)) { $imageTypeCounts[$reqType] } else { 0 }
                    if ($cnt -ne 1) {
                        $errors.Add("${locCtx}.images must contain exactly 1 '$reqType' entry (got $cnt).")
                    }
                }
                $shotCount = if ($imageTypeCounts.ContainsKey('Screenshot')) { $imageTypeCounts['Screenshot'] } else { 0 }
                if ($shotCount -lt 1 -or $shotCount -gt 10) {
                    $errors.Add("${locCtx}.images must contain 1..10 'Screenshot' entries (got $shotCount).")
                }
            }

            # trailers[]
            if ($null -eq $loc.PSObject.Properties['trailers']) {
                $errors.Add("Missing required field '${locCtx}.trailers'.")
            } else {
                $trailers = @($loc.trailers)
                if ($trailers.Count -gt 15) {
                    $errors.Add("${locCtx}.trailers exceeds Partner Center limit of 15 (got $($trailers.Count)).")
                }
                if ($trailers.Count -gt 0) {
                    $hasHero = $imageTypeCounts.ContainsKey('PromotionalArt16x9') -and $imageTypeCounts['PromotionalArt16x9'] -ge 1
                    if (-not $hasHero) {
                        $errors.Add("${locCtx}.trailers requires a 'PromotionalArt16x9' (1920x1080) image in ${locCtx}.images.")
                    }
                }

                $seenThumbPaths = @{}
                $seenThumbHashes = @{}
                for ($i = 0; $i -lt $trailers.Count; $i++) {
                    $tr = $trailers[$i]
                    $trCtx = "${locCtx}.trailers[$i]"
                    Test-ObjectKeysAllowed -Obj $tr -AllowedKeys @('title', 'videoFile', 'thumbnailFile', 'thumbnailDescription', 'closedCaptionsFile') -Context $trCtx -Errors $errors
                    $trTitle = Test-StringField -Obj $tr -Name 'title' -MinLength 1 -MaxLength 255 -Context $trCtx -Errors $errors
                    $vidRel = Test-StringField -Obj $tr -Name 'videoFile' -Pattern '\.mp4$' -Context $trCtx -Errors $errors
                    $thRel = Test-StringField -Obj $tr -Name 'thumbnailFile' -Pattern '\.png$' -Context $trCtx -Errors $errors
                    $thDesc = Test-StringField -Obj $tr -Name 'thumbnailDescription' -MinLength 0 -MaxLength 200 -Context $trCtx -Errors $errors
                    $vttRel = Test-StringField -Obj $tr -Name 'closedCaptionsFile' -MinLength 0 -Required $false -Context $trCtx -Errors $errors
                    Test-NoImplementationJargon -Text $trTitle -Context "${trCtx}.title" -Errors $errors -AllowedTerms $AllowedJargonTerms
                    Test-NoImplementationJargon -Text $thDesc -Context "${trCtx}.thumbnailDescription" -Errors $errors -AllowedTerms $AllowedJargonTerms

                    if ($vidRel) {
                        $vidPath = Resolve-RepoRelativePath -RootDir $RootDir -RelativePath $vidRel -Label "$trCtx.videoFile" -Errors $errors
                        if ($vidPath) {
                            $atomsOk = Test-Mp4ContainerAtoms -FilePath $vidPath -Label $trCtx -Errors $errors
                            if ($atomsOk -and $RunFfprobe) {
                                Test-Mp4WithFfprobe -FilePath $vidPath -Label $trCtx -Errors $errors
                            }
                        }
                    }

                    if ($thRel) {
                        $thPath = Resolve-RepoRelativePath -RootDir $RootDir -RelativePath $thRel -Label "$trCtx.thumbnailFile" -Errors $errors
                        if ($thPath) {
                            $null = Test-PngDimensions -FilePath $thPath -Label "$trCtx thumbnail" -Errors $errors -AllowedSizes @(@{ W = 1920; H = 1080 })
                            if (Test-Path -LiteralPath $thPath) {
                                $thKey = $thPath.ToLowerInvariant()
                                $thHash = Get-FileSha256Hex -Path $thPath
                                if ($seenThumbPaths.ContainsKey($thKey) -or $allImagePaths.ContainsKey($thKey)) {
                                    $errors.Add("${trCtx}.thumbnailFile ('$thRel') must be distinct from other thumbnails and listing images.")
                                } elseif ($seenThumbHashes.ContainsKey($thHash) -or $allImageHashes.ContainsKey($thHash)) {
                                    $errors.Add("${trCtx}.thumbnailFile ('$thRel') has identical bytes to another thumbnail or listing image.")
                                }
                                $seenThumbPaths[$thKey] = $true
                                $seenThumbHashes[$thHash] = $true
                            }
                        }
                    }

                    if ($vttRel) {
                        if ($vttRel -notmatch '\.vtt$') {
                            $errors.Add("${trCtx}.closedCaptionsFile must end with .vtt (got '$vttRel').")
                        } else {
                            $vttPath = Resolve-RepoRelativePath -RootDir $RootDir -RelativePath $vttRel -Label "$trCtx.closedCaptionsFile" -Errors $errors
                            if ($vttPath) {
                                if (-not (Test-Path -LiteralPath $vttPath)) {
                                    $errors.Add("Missing WebVTT captions file for ${trCtx}: $vttPath")
                                } else {
                                    $vttFi = Get-Item -LiteralPath $vttPath
                                    if ($vttFi.Length -gt $MaxImageBytes) {
                                        $errors.Add("WebVTT captions exceed 50 MB limit for ${trCtx}: $vttPath")
                                    }
                                    $vttText = (Get-Content -LiteralPath $vttPath -Raw)
                                    if ([string]::IsNullOrWhiteSpace($vttText) -or ($vttText.TrimStart([char]0xFEFF) -notmatch '^WEBVTT\b')) {
                                        $errors.Add("WebVTT captions missing 'WEBVTT' header for ${trCtx}: $vttPath")
                                    } else {
                                        Test-NoImplementationJargon -Text $vttText -Context "${trCtx}.closedCaptionsFile ($vttRel)" -Errors $errors -AllowedTerms $AllowedJargonTerms
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    # 6. Project version & release notes convention check
    $csprojVer = ''
    $csprojPath = Join-Path $RootDir 'src\HAWindows\HAWindows.csproj'
    if (Test-Path -LiteralPath $csprojPath) {
        [xml]$csprojXml = Get-Content -LiteralPath $csprojPath -Raw
        $verNode = $csprojXml.SelectSingleNode('/Project/PropertyGroup/Version')
        if ($verNode) { $csprojVer = $verNode.InnerText.Trim() }
    }

    $effectiveVer = if ($TargetVersion) { $TargetVersion.Trim().TrimStart('v', 'V') } else { $csprojVer }
    $notesRel = if ($OverrideReleaseNotes) { $OverrideReleaseNotes } elseif ($effectiveVer) { "store/release-notes/v$effectiveVer.txt" } else { '' }
    if (-not $notesRel) {
        $errors.Add('Unable to resolve release notes path: specify -Version, -ReleaseNotesPath, or ensure src\HAWindows\HAWindows.csproj defines <Version>.')
    } else {
        $notesFull = if ([System.IO.Path]::IsPathRooted($notesRel)) {
            $notesRel
        } else {
            Resolve-RepoRelativePath -RootDir $RootDir -RelativePath $notesRel -Label 'releaseNotes' -Errors $errors
        }
        if ($notesFull) {
            if (-not (Test-Path -LiteralPath $notesFull)) {
                $errors.Add("Release notes file not found: $notesFull")
            } else {
                $notesText = ((Get-Content -LiteralPath $notesFull -Raw) -replace "`r`n", "`n").Trim()
                if ($notesText.Length -eq 0) {
                    $errors.Add("Release notes file is empty: $notesFull")
                } elseif ($notesText.Length -gt 1500) {
                    $errors.Add("Release notes exceed Partner Center 1,500-char limit ($($notesText.Length) chars): $notesFull")
                } else {
                    Test-NoImplementationJargon -Text $notesText -Context "releaseNotes ($notesRel)" -Errors $errors -AllowedTerms $AllowedJargonTerms
                }
            }
        }
    }

    # 7. Package.appxmanifest parity
    if ($CheckManifest -and $product) {
        $manifestPath = Join-Path $RootDir 'src\HAWindows\Package.appxmanifest'
        if (-not (Test-Path -LiteralPath $manifestPath)) {
            $errors.Add("Package.appxmanifest not found: $manifestPath")
        } else {
            [xml]$mXml = Get-Content -LiteralPath $manifestPath -Raw
            $ns = New-Object System.Xml.XmlNamespaceManager($mXml.NameTable)
            $ns.AddNamespace('m', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
            $ns.AddNamespace('uap', 'http://schemas.microsoft.com/appx/manifest/uap/windows10')
            $ns.AddNamespace('uap5', 'http://schemas.microsoft.com/appx/manifest/uap/windows10/5')
            $ns.AddNamespace('uap17', 'http://schemas.microsoft.com/appx/manifest/uap/windows10/17')
            $ns.AddNamespace('mp', 'http://schemas.microsoft.com/appx/2014/phone/manifest')
            $ns.AddNamespace('rescap', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities')

            $idNode = $mXml.SelectSingleNode('/m:Package/m:Identity', $ns)
            $propNode = $mXml.SelectSingleNode('/m:Package/m:Properties', $ns)
            $tdfNode = $mXml.SelectSingleNode('/m:Package/m:Dependencies/m:TargetDeviceFamily', $ns)

            if (-not $idNode) {
                $errors.Add('Package.appxmanifest missing <Identity>.')
            } else {
                $mName = $idNode.GetAttribute('Name')
                $mPub = $idNode.GetAttribute('Publisher')
                $mVer = $idNode.GetAttribute('Version')

                if ($mName -cne $product.packageIdentityName) {
                    $errors.Add("Manifest Identity Name ('$mName') != product.packageIdentityName ('$($product.packageIdentityName)').")
                }
                if ($mPub -cne $product.publisher) {
                    $errors.Add("Manifest Identity Publisher ('$mPub') != product.publisher ('$($product.publisher)').")
                }
                if ($effectiveVer -and ($mVer -cne "$effectiveVer.0")) {
                    $errors.Add("Manifest Identity Version ('$mVer') != expected '$effectiveVer.0'.")
                }
            }

            if ($propNode) {
                $dn = $propNode.SelectSingleNode('m:DisplayName', $ns)
                $pdn = $propNode.SelectSingleNode('m:PublisherDisplayName', $ns)
                $uwi = $propNode.SelectSingleNode('uap17:UpdateWhileInUse', $ns)
                if (-not $dn -or $dn.InnerText.Trim() -cne $product.manifestDisplayName) {
                    $errors.Add("Manifest DisplayName != product.manifestDisplayName ('$($product.manifestDisplayName)').")
                }
                if (-not $pdn -or $pdn.InnerText.Trim() -cne $product.publisherDisplayName) {
                    $errors.Add("Manifest PublisherDisplayName != product.publisherDisplayName ('$($product.publisherDisplayName)').")
                }
                if (-not $uwi -or $uwi.InnerText.Trim() -cne 'defer') {
                    $errors.Add('Package.appxmanifest missing <uap17:UpdateWhileInUse>defer</uap17:UpdateWhileInUse>.')
                }
            }

            if (-not $tdfNode) {
                $errors.Add('Package.appxmanifest missing <TargetDeviceFamily>.')
            } else {
                if ($tdfNode.GetAttribute('Name') -cne $product.targetDeviceFamily) {
                    $errors.Add("Manifest TargetDeviceFamily Name ('$($tdfNode.GetAttribute('Name'))') != product.targetDeviceFamily ('$($product.targetDeviceFamily)').")
                }
                if ($tdfNode.GetAttribute('MinVersion') -cne $product.minOsVersion) {
                    $errors.Add("Manifest TargetDeviceFamily MinVersion ('$($tdfNode.GetAttribute('MinVersion'))') != product.minOsVersion ('$($product.minOsVersion)').")
                }
            }

            # PhoneIdentity parity (strict whenever either manifest <mp:PhoneIdentity> or listing product.phoneProductId is present)
            $phoneNode = $mXml.SelectSingleNode('/m:Package/mp:PhoneIdentity', $ns)
            $hasListingPhoneProductId = ($null -ne $product.PSObject.Properties['phoneProductId'] -and -not [string]::IsNullOrWhiteSpace([string]$product.phoneProductId))
            if ($phoneNode -or $hasListingPhoneProductId) {
                if (-not $phoneNode) {
                    $errors.Add('product.phoneProductId is set in listing.json but <mp:PhoneIdentity> is missing from Package.appxmanifest.')
                } elseif (-not $hasListingPhoneProductId) {
                    $errors.Add('<mp:PhoneIdentity> is present in Package.appxmanifest but product.phoneProductId is missing from listing.json.')
                } else {
                    $mPpId = $phoneNode.GetAttribute('PhoneProductId')
                    $mPPub = $phoneNode.GetAttribute('PhonePublisherId')
                    if ($mPpId -ine [string]$product.phoneProductId -or $mPpId -eq $ZeroGuid) {
                        $errors.Add("Manifest PhoneProductId ('$mPpId') does not match product.phoneProductId ('$($product.phoneProductId)').")
                    }
                    if ($mPPub -ine [string]$product.phonePublisherId -or $mPPub -eq $ZeroGuid) {
                        $errors.Add("Manifest PhonePublisherId ('$mPPub') does not match product.phonePublisherId ('$($product.phonePublisherId)').")
                    }
                }
            }

            # ExecutionAlias parity
            if ($null -ne $product.PSObject.Properties['executionAlias'] -and $product.executionAlias) {
                $aliasNode = $mXml.SelectSingleNode('//uap5:ExecutionAlias', $ns)
                if (-not $aliasNode -or $aliasNode.GetAttribute('Alias') -cne [string]$product.executionAlias) {
                    $errors.Add("Manifest ExecutionAlias does not match product.executionAlias ('$($product.executionAlias)').")
                }
            }

            # Capabilities parity
            if ($props -and $props.PSObject.Properties['capabilities']) {
                $mCaps = New-Object System.Collections.Generic.List[string]
                foreach ($c in $mXml.SelectNodes('/m:Package/m:Capabilities/*', $ns)) {
                    $capName = $c.GetAttribute('Name')
                    if ($capName) { $mCaps.Add($capName) }
                }
                $declaredCaps = @($props.capabilities)
                foreach ($mc in $mCaps) {
                    if ($declaredCaps -notcontains $mc) {
                        $errors.Add("Manifest capability '$mc' is missing from properties.capabilities in listing.json.")
                    }
                }
                foreach ($dc in $declaredCaps) {
                    if ($mCaps -notcontains $dc) {
                        $errors.Add("properties.capabilities entry '$dc' is not declared in Package.appxmanifest.")
                    }
                }
            }
        }
    }

    # 8. SVG masters & MSIX icon inventory
    if ($CheckMsixAssets) {
        foreach ($svgRel in @('assets\icon.svg', 'assets\icon-wide.svg')) {
            $svgPath = Join-Path $RootDir $svgRel
            if (-not (Test-Path -LiteralPath $svgPath) -or (Get-Item -LiteralPath $svgPath).Length -eq 0) {
                $errors.Add("Missing or empty SVG master: $svgPath")
            }
        }

        $msixDir = Join-Path $RootDir 'src\HAWindows\Assets'
        Test-IcoHeader -FilePath (Join-Path $msixDir 'trayicon.ico') -MinImages 5 -Errors $errors

        # Reject duplicate .scale-100.png alongside unsuffixed base PNG (MakePri conflict)
        if (Test-Path -LiteralPath $msixDir) {
            foreach ($s100 in @(Get-ChildItem -LiteralPath $msixDir -Filter '*.scale-100.png' -ErrorAction SilentlyContinue)) {
                $baseName = $s100.Name -replace '\.scale-100\.png$', '.png'
                if (Test-Path -LiteralPath (Join-Path $msixDir $baseName)) {
                    $errors.Add("Duplicate MakePri scale-100 candidate: '$($s100.Name)' coexists with base '$baseName'.")
                }
            }
        }

        $expectedMsix = @(
            @{ Name = 'Square44x44Logo.png'; W = 44; H = 44 },
            @{ Name = 'Square44x44Logo.scale-125.png'; W = 55; H = 55 },
            @{ Name = 'Square44x44Logo.scale-150.png'; W = 66; H = 66 },
            @{ Name = 'Square44x44Logo.scale-200.png'; W = 88; H = 88 },
            @{ Name = 'Square44x44Logo.scale-400.png'; W = 176; H = 176 },
            @{ Name = 'Square150x150Logo.png'; W = 150; H = 150 },
            @{ Name = 'Square150x150Logo.scale-125.png'; W = 188; H = 188 },
            @{ Name = 'Square150x150Logo.scale-150.png'; W = 225; H = 225 },
            @{ Name = 'Square150x150Logo.scale-200.png'; W = 300; H = 300 },
            @{ Name = 'Square150x150Logo.scale-400.png'; W = 600; H = 600 },
            @{ Name = 'Wide310x150Logo.png'; W = 310; H = 150 },
            @{ Name = 'Wide310x150Logo.scale-125.png'; W = 388; H = 188 },
            @{ Name = 'Wide310x150Logo.scale-150.png'; W = 465; H = 225 },
            @{ Name = 'Wide310x150Logo.scale-200.png'; W = 620; H = 300 },
            @{ Name = 'Wide310x150Logo.scale-400.png'; W = 1240; H = 600 },
            @{ Name = 'SmallTile.png'; W = 71; H = 71 },
            @{ Name = 'LargeTile.png'; W = 310; H = 310 },
            @{ Name = 'StoreLogo.png'; W = 50; H = 50 },
            @{ Name = 'StoreLogo.scale-125.png'; W = 63; H = 63 },
            @{ Name = 'StoreLogo.scale-150.png'; W = 75; H = 75 },
            @{ Name = 'StoreLogo.scale-200.png'; W = 100; H = 100 },
            @{ Name = 'StoreLogo.scale-400.png'; W = 200; H = 200 },
            @{ Name = 'SplashScreen.png'; W = 620; H = 300 },
            @{ Name = 'LockScreenLogo.png'; W = 24; H = 24 },
            @{ Name = 'AppLogo.png'; W = 96; H = 96 }
        )
        foreach ($sz in @(16, 24, 32, 48, 256)) {
            $expectedMsix += @{ Name = "Square44x44Logo.targetsize-$sz.png"; W = $sz; H = $sz }
            $expectedMsix += @{ Name = "Square44x44Logo.targetsize-${sz}_altform-unplated.png"; W = $sz; H = $sz }
            $expectedMsix += @{ Name = "Square44x44Logo.targetsize-${sz}_altform-lightunplated.png"; W = $sz; H = $sz }
        }

        foreach ($item in $expectedMsix) {
            $p = Join-Path $msixDir $item.Name
            $null = Test-PngDimensions -FilePath $p -Label "MSIX $($item.Name)" -Errors $errors -AllowedSizes @(@{ W = $item.W; H = $item.H })
        }
    }

    return [pscustomobject]@{
        Errors   = $errors
        Warnings = $warnings
    }
}

# Minimal synthetic PNG writer (valid signature + IHDR + extra tag byte so hashes can differ)
function Write-SyntheticPng {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][int]$Width,
        [Parameter(Mandatory)][int]$Height,
        [byte]$Salt = 0
    )
    $dir = Split-Path -Path $Path -Parent
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    $bytes = New-Object byte[] 33
    # PNG signature
    $sig = @(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)
    for ($i = 0; $i -lt 8; $i++) { $bytes[$i] = $sig[$i] }
    # Chunk length = 13
    $bytes[11] = 13
    # IHDR
    $bytes[12] = 0x49; $bytes[13] = 0x48; $bytes[14] = 0x44; $bytes[15] = 0x52
    # Width (big-endian)
    $bytes[16] = [byte](($Width -shr 24) -band 0xFF)
    $bytes[17] = [byte](($Width -shr 16) -band 0xFF)
    $bytes[18] = [byte](($Width -shr 8) -band 0xFF)
    $bytes[19] = [byte]($Width -band 0xFF)
    # Height (big-endian)
    $bytes[20] = [byte](($Height -shr 24) -band 0xFF)
    $bytes[21] = [byte](($Height -shr 16) -band 0xFF)
    $bytes[22] = [byte](($Height -shr 8) -band 0xFF)
    $bytes[23] = [byte]($Height -band 0xFF)
    $bytes[24] = 8; $bytes[25] = 6 # 8-bit RGBA
    $bytes[32] = $Salt
    [System.IO.File]::WriteAllBytes($Path, $bytes)
}

function Write-SyntheticMp4 {
    param(
        [Parameter(Mandatory)][string]$Path,
        [bool]$FastStart = $true
    )
    $dir = Split-Path -Path $Path -Parent
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    $atoms = if ($FastStart) { @('ftyp', 'moov', 'mdat') } else { @('ftyp', 'mdat', 'moov') }
    $ms = New-Object System.IO.MemoryStream
    try {
        foreach ($a in $atoms) {
            $buf = [byte[]]@(0, 0, 0, 12, 0, 0, 0, 0, 0, 0, 0, 0)
            $t = [System.Text.Encoding]::ASCII.GetBytes($a)
            [Array]::Copy($t, 0, $buf, 4, 4)
            $ms.Write($buf, 0, $buf.Length)
        }
        [System.IO.File]::WriteAllBytes($Path, $ms.ToArray())
    } finally {
        $ms.Dispose()
    }
}

function Invoke-SelfTest {
    param([Parameter(Mandatory)][string]$SourceRepoRoot)

    $tmp = Join-Path ([System.IO.Path]::GetTempPath()) ("ha-store-selftest-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $tmp -Force | Out-Null
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)

    try {
        $schemaSrc = Join-Path $SourceRepoRoot 'store\listing.schema.json'
        $schemaDst = Join-Path $tmp 'store\listing.schema.json'
        New-Item -ItemType Directory -Path (Split-Path $schemaDst -Parent) -Force | Out-Null
        Copy-Item -LiteralPath $schemaSrc -Destination $schemaDst -Force

        # Privacy files
        New-Item -ItemType Directory -Path (Join-Path $tmp 'docs') -Force | Out-Null
        [System.IO.File]::WriteAllText((Join-Path $tmp 'PRIVACY.md'), "# Privacy`n`nZero telemetry.`n", $utf8NoBom)
        [System.IO.File]::WriteAllText((Join-Path $tmp 'docs\privacy.md'), "[!include[Privacy](../PRIVACY.md)]`n", $utf8NoBom)
        [System.IO.File]::WriteAllText((Join-Path $tmp 'store\privacy-policy.txt'), "Privacy`n`nZero telemetry.`n", $utf8NoBom)

        # Release notes
        New-Item -ItemType Directory -Path (Join-Path $tmp 'store\release-notes') -Force | Out-Null
        [System.IO.File]::WriteAllText((Join-Path $tmp 'store\release-notes\v1.0.0.txt'), "Initial release.`n", $utf8NoBom)

        # Minimal csproj + manifest
        New-Item -ItemType Directory -Path (Join-Path $tmp 'src\HAWindows') -Force | Out-Null
        [System.IO.File]::WriteAllText((Join-Path $tmp 'src\HAWindows\HAWindows.csproj'), "<Project><PropertyGroup><Version>1.0.0</Version></PropertyGroup></Project>`n", $utf8NoBom)
        $pubGuid = 'B6D01DFD-4799-4299-9BB8-DC2EB384E18C'
        $manifestXml = @"
<?xml version="1.0" encoding="utf-8"?>
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
         xmlns:uap5="http://schemas.microsoft.com/appx/manifest/uap/windows10/5"
         xmlns:uap17="http://schemas.microsoft.com/appx/manifest/uap/windows10/17"
         xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities">
  <Identity Name="56889Shmuelie.TestApp" Publisher="CN=$pubGuid" Version="1.0.0.0" ProcessorArchitecture="neutral" />
  <Properties>
    <DisplayName>Test App</DisplayName>
    <PublisherDisplayName>Shmuelie</PublisherDisplayName>
    <uap17:UpdateWhileInUse>defer</uap17:UpdateWhileInUse>
  </Properties>
  <Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" MaxVersionTested="10.0.26100.0" />
  </Dependencies>
  <Applications>
    <Application Id="App">
      <Extensions>
        <uap5:Extension Category="windows.appExecutionAlias"><uap5:AppExecutionAlias><uap5:ExecutionAlias Alias="testapp.exe" /></uap5:AppExecutionAlias></uap5:Extension>
      </Extensions>
    </Application>
  </Applications>
  <Capabilities>
    <rescap:Capability Name="runFullTrust" />
  </Capabilities>
</Package>
"@
        [System.IO.File]::WriteAllText((Join-Path $tmp 'src\HAWindows\Package.appxmanifest'), $manifestXml, $utf8NoBom)

        # Synthetic 7 Store PNGs + 1 screenshot + Fast Start trailer + distinct thumbnail + VTT
        Write-SyntheticPng -Path (Join-Path $tmp 'store\assets\store-logo-300x300.png') -Width 300 -Height 300 -Salt 1
        Write-SyntheticPng -Path (Join-Path $tmp 'store\assets\poster-art-1440x2160.png') -Width 1440 -Height 2160 -Salt 2
        Write-SyntheticPng -Path (Join-Path $tmp 'store\assets\box-art-1080x1080.png') -Width 1080 -Height 1080 -Salt 3
        Write-SyntheticPng -Path (Join-Path $tmp 'store\assets\super-hero-1920x1080.png') -Width 1920 -Height 1080 -Salt 4
        Write-SyntheticPng -Path (Join-Path $tmp 'store\assets\square-icon-358x358.png') -Width 358 -Height 358 -Salt 5
        Write-SyntheticPng -Path (Join-Path $tmp 'store\assets\background-1000x800.png') -Width 1000 -Height 800 -Salt 6
        Write-SyntheticPng -Path (Join-Path $tmp 'store\assets\promotional-414x180.png') -Width 414 -Height 180 -Salt 7
        Write-SyntheticPng -Path (Join-Path $tmp 'store\screenshots\01-main.png') -Width 1920 -Height 1080 -Salt 8
        Write-SyntheticPng -Path (Join-Path $tmp 'store\trailers\01-demo-thumbnail.png') -Width 1920 -Height 1080 -Salt 9
        Write-SyntheticMp4 -Path (Join-Path $tmp 'store\trailers\01-demo.mp4') -FastStart $true
        [System.IO.File]::WriteAllText((Join-Path $tmp 'store\trailers\01-demo.en-US.vtt'), "WEBVTT`n`n00:00:00.000 --> 00:00:03.000`nDemo.`n", $utf8NoBom)

        $baseListingJson = @"
{
  "`$schema": "./listing.schema.json",
  "schemaVersion": 1,
  "product": {
    "storeProductId": "9N36V4TCWQ7S",
    "packageIdentityName": "56889Shmuelie.TestApp",
    "publisher": "CN=$pubGuid",
    "publisherDisplayName": "Shmuelie",
    "phonePublisherId": "$pubGuid",
    "manifestDisplayName": "Test App",
    "executionAlias": "testapp.exe",
    "targetDeviceFamily": "Windows.Desktop",
    "minOsVersion": "10.0.19041.0",
    "architectures": ["x64", "ARM64"]
  },
  "properties": {
    "applicationCategory": "UtilitiesAndTools_HomeAutomation",
    "primaryCategory": "Utilities & tools",
    "subcategory": "Home automation",
    "pricing": { "tier": "Free", "freeTrial": false },
    "websiteUrl": "https://example.com/",
    "supportUrl": "https://example.com/support",
    "privacyPolicyUrl": "https://example.com/privacy",
    "privacyPolicyFile": "store/privacy-policy.txt",
    "collectsPersonalInformation": false,
    "capabilities": ["runFullTrust"],
    "appExtensions": [{ "category": "windows.appExecutionAlias", "value": "testapp.exe" }]
  },
  "notesForCertification": "Uses runFullTrust for desktop tray and sensors. Steps: 1. Launch testapp.exe.",
  "listings": {
    "en-US": {
      "title": "Test App",
      "shortTitle": "Test",
      "sortTitle": "Test App",
      "shortDescription": "Concise summary for Windows Store.",
      "description": "Plain text description with no HTML tags and no web links.",
      "features": ["Clean feature without leading bullet"],
      "keywords": ["Home Assistant", "Smart Home", "Windows"],
      "copyrightAndTrademarkInfo": "Copyright (c) Test.",
      "licenseTerms": "",
      "minimumHardware": ["Windows 10 build 19041 or later"],
      "recommendedHardware": ["Windows 11"],
      "images": [
        { "file": "store/assets/store-logo-300x300.png", "imageType": "Icon", "description": "Icon" },
        { "file": "store/assets/poster-art-1440x2160.png", "imageType": "StoreLogo9x16", "description": "Poster" },
        { "file": "store/assets/box-art-1080x1080.png", "imageType": "StoreLogoSquare", "description": "Box" },
        { "file": "store/assets/super-hero-1920x1080.png", "imageType": "PromotionalArt16x9", "description": "Hero" },
        { "file": "store/assets/square-icon-358x358.png", "imageType": "SquareIcon358X358", "description": "Sq" },
        { "file": "store/assets/background-1000x800.png", "imageType": "BackgroundImage1000X800", "description": "Bg" },
        { "file": "store/assets/promotional-414x180.png", "imageType": "PromotionalArtwork414X180", "description": "Promo" },
        { "file": "store/screenshots/01-main.png", "imageType": "Screenshot", "description": "Main window." }
      ],
      "trailers": [
        {
          "title": "Overview",
          "videoFile": "store/trailers/01-demo.mp4",
          "thumbnailFile": "store/trailers/01-demo-thumbnail.png",
          "thumbnailDescription": "Overview thumbnail.",
          "closedCaptionsFile": "store/trailers/01-demo.en-US.vtt"
        }
      ]
    }
  }
}
"@
        $listingDst = Join-Path $tmp 'store\listing.json'
        [System.IO.File]::WriteAllText($listingDst, $baseListingJson, $utf8NoBom)

        # Case 1: Valid fixture
        $res = Invoke-StoreListingValidation -RootDir $tmp -ListingFile $listingDst -SchemaFile $schemaDst -CheckManifest $true -CheckMsixAssets $false -RunFfprobe $false
        if ($res.Errors.Count -ne 0) {
            throw "SelfTest valid fixture failed unexpectedly: $($res.Errors -join '; ')"
        }

        # Helper to run mutated listing JSON and assert expected error substring
        $assertRejects = {
            param([string]$CaseName, [scriptblock]$Mutate, [string]$ExpectedPattern)
            $obj = $baseListingJson | ConvertFrom-Json
            & $Mutate $obj
            $mutPath = Join-Path $tmp "store\listing-$CaseName.json"
            [System.IO.File]::WriteAllText($mutPath, ($obj | ConvertTo-Json -Depth 12), $utf8NoBom)
            $r = Invoke-StoreListingValidation -RootDir $tmp -ListingFile $mutPath -SchemaFile $schemaDst -CheckManifest $true -CheckMsixAssets $false -RunFfprobe $false
            if (-not ($r.Errors | Where-Object { $_ -match $ExpectedPattern })) {
                throw "SelfTest '$CaseName' did not emit expected error matching '$ExpectedPattern'. Actual errors: $($r.Errors -join '; ')"
            }
        }

        # Case 2: > 21 total keyword words
        & $assertRejects 'kw21' { param($o) $o.listings.'en-US'.keywords = @('one two three four', 'five six seven eight', 'nine ten eleven twelve', 'thirteen fourteen fifteen sixteen', 'seventeen eighteen nineteen twenty', 'twentyone twentytwo') } '21-total-word'

        # Case 3: HTML tag in description
        & $assertRejects 'html' { param($o) $o.listings.'en-US'.description = 'Hello <b>world</b>' } 'HTML tags'

        # Case 4: URL in description
        & $assertRejects 'url' { param($o) $o.listings.'en-US'.description = 'Visit https://example.com for more.' } 'must not contain URLs'

        # Case 5: Leading bullet in features
        & $assertRejects 'bullet' { param($o) $o.listings.'en-US'.features = @('- Leading hyphen') } 'leading bullet'

        # Case 6: Missing PromotionalArt16x9 when trailer exists
        & $assertRejects 'nohero' { param($o) $o.listings.'en-US'.images = @($o.listings.'en-US'.images | Where-Object { $_.imageType -ne 'PromotionalArt16x9' }) } 'PromotionalArt16x9'

        # Case 7: Reused thumbnail bytes (same as screenshot)
        & $assertRejects 'reusedthumb' { param($o) $o.listings.'en-US'.trailers[0].thumbnailFile = 'store/screenshots/01-main.png' } 'must be distinct'

        # Case 8: Path traversal
        & $assertRejects 'traversal' { param($o) $o.listings.'en-US'.images[0].file = '../outside.png' } 'Path traversal'

        # Case 9: Bad PNG dimensions
        Write-SyntheticPng -Path (Join-Path $tmp 'store\assets\bad-icon.png') -Width 256 -Height 256 -Salt 99
        & $assertRejects 'baddim' { param($o) $o.listings.'en-US'.images[0].file = 'store/assets/bad-icon.png' } 'dimension mismatch'

        # Case 10: Non-Fast-Start MP4 (mdat before moov)
        Write-SyntheticMp4 -Path (Join-Path $tmp 'store\trailers\02-slow.mp4') -FastStart $false
        & $assertRejects 'slowmp4' { param($o) $o.listings.'en-US'.trailers[0].videoFile = 'store/trailers/02-slow.mp4' } 'not Fast Start'

        # Case 11: Version mismatch
        $rVer = Invoke-StoreListingValidation -RootDir $tmp -ListingFile $listingDst -SchemaFile $schemaDst -TargetVersion '2.0.0' -OverrideReleaseNotes 'store/release-notes/v1.0.0.txt' -CheckManifest $true -CheckMsixAssets $false -RunFfprobe $false
        if (-not ($rVer.Errors | Where-Object { $_ -match 'Manifest Identity Version' })) {
            throw "SelfTest version mismatch did not fail as expected."
        }

        # Case 12: Release notes > 1,500 characters
        $longNotesPath = Join-Path $tmp 'store\release-notes\v1.0.0-long.txt'
        [System.IO.File]::WriteAllText($longNotesPath, ('X' * 1501), $utf8NoBom)
        $rLong = Invoke-StoreListingValidation -RootDir $tmp -ListingFile $listingDst -SchemaFile $schemaDst -OverrideReleaseNotes 'store/release-notes/v1.0.0-long.txt' -CheckManifest $true -CheckMsixAssets $false -RunFfprobe $false
        if (-not ($rLong.Errors | Where-Object { $_ -match '1,500-char limit' })) {
            throw "SelfTest release notes > 1,500 chars did not fail as expected."
        }

        # Case 13: Implementation jargon rejected in description
        & $assertRejects 'jargon-desc' { param($o) $o.listings.'en-US'.description = 'Built as a native WinUI 3 app with DPAPI storage.' } "Implementation jargon 'WinUI 3'"

        # Case 14: Implementation jargon rejected in features
        & $assertRejects 'jargon-feat' { param($o) $o.listings.'en-US'.features = @('Packaged as self-contained Native AOT MSIX') } "Implementation jargon"

        # Case 15: Implementation jargon rejected in image description
        & $assertRejects 'jargon-img' { param($o) $o.listings.'en-US'.images[7].description = 'Dashboard rendered in WebView2.' } "Implementation jargon 'WebView2'"

        # Case 16: Implementation jargon rejected in trailer WebVTT captions
        $badVttPath = Join-Path $tmp 'store\trailers\01-bad.en-US.vtt'
        [System.IO.File]::WriteAllText($badVttPath, "WEBVTT`n`n00:00:00.000 --> 00:00:03.000`nNative WinUI 3 companion with DPAPI encryption.`n", $utf8NoBom)
        & $assertRejects 'jargon-vtt' { param($o) $o.listings.'en-US'.trailers[0].closedCaptionsFile = 'store/trailers/01-bad.en-US.vtt' } "Implementation jargon 'WinUI 3'"

        # Case 17: Implementation jargon rejected in release notes
        $jargonNotesPath = Join-Path $tmp 'store\release-notes\v1.0.0-jargon.txt'
        [System.IO.File]::WriteAllText($jargonNotesPath, "Shipped self-contained Native AOT MSIX build on .NET 11.`n", $utf8NoBom)
        $rJargonNotes = Invoke-StoreListingValidation -RootDir $tmp -ListingFile $listingDst -SchemaFile $schemaDst -OverrideReleaseNotes 'store/release-notes/v1.0.0-jargon.txt' -CheckManifest $true -CheckMsixAssets $false -RunFfprobe $false
        if (-not ($rJargonNotes.Errors | Where-Object { $_ -match 'Implementation jargon' })) {
            throw "SelfTest release notes with implementation jargon did not fail as expected."
        }

        # Case 18: Exempted fields (notesForCertification, minimumHardware, recommendedHardware) and -AllowedJargon permit technical terms
        $exemptObj = $baseListingJson | ConvertFrom-Json
        $exemptObj.notesForCertification = 'Uses runFullTrust for WinUI 3 desktop app with DPAPI CurrentUser encryption and CapabilityAccessManager.'
        $exemptObj.listings.'en-US'.minimumHardware = @('Windows 10 build 19041 or later (MSIX x64/ARM64)')
        $exemptObj.listings.'en-US'.recommendedHardware = @('Microsoft Edge WebView2 Runtime (preinstalled on Windows 11)')
        $exemptObj.listings.'en-US'.description = 'Plain description mentioning WebView2 when explicitly allowlisted.'
        $exemptPath = Join-Path $tmp 'store\listing-exempt.json'
        [System.IO.File]::WriteAllText($exemptPath, ($exemptObj | ConvertTo-Json -Depth 12), $utf8NoBom)
        $rExempt = Invoke-StoreListingValidation -RootDir $tmp -ListingFile $exemptPath -SchemaFile $schemaDst -AllowedJargonTerms @('WebView2') -CheckManifest $true -CheckMsixAssets $false -RunFfprobe $false
        if ($rExempt.Errors.Count -ne 0) {
            throw "SelfTest exempted fields + AllowedJargon failed unexpectedly: $($rExempt.Errors -join '; ')"
        }
    } finally {
        Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
    }

    Write-Host 'Test-StoreListing.ps1 -SelfTest: ALL PASSED (18/18 cases)'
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

if (-not $ListingPath) { $ListingPath = Join-Path $RepoRoot 'store\listing.json' }
if (-not $SchemaPath)  { $SchemaPath  = Join-Path $RepoRoot 'store\listing.schema.json' }

$result = Invoke-StoreListingValidation `
    -RootDir $RepoRoot `
    -ListingFile $ListingPath `
    -SchemaFile $SchemaPath `
    -TargetVersion $Version `
    -OverrideReleaseNotes $ReleaseNotesPath `
    -AllowedJargonTerms $AllowedJargon `
    -CheckManifest (-not $SkipManifestParity) `
    -CheckMsixAssets (-not $SkipMsixAssetCheck) `
    -RunFfprobe (-not $SkipFfprobe)

foreach ($w in $result.Warnings) {
    Write-Warning $w
}

if ($result.Errors.Count -gt 0) {
    foreach ($e in $result.Errors) {
        Write-Error $e
    }
    exit 1
}

Write-Host "Store listing validation passed: $ListingPath"
