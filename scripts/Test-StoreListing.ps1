[CmdletBinding()]
param(
    [string]$RepoRoot,
    [string]$ListingPath,
    [string]$SchemaPath,
    [string]$ReleaseNotesPath,
    [switch]$SkipManifestParity,
    [switch]$SkipMsixAssetCheck,
    [switch]$SelfTest
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

function Normalize-PrivacyMarkdownToText {
    param([Parameter(Mandatory)][string]$Markdown)

    $text = $Markdown -replace "`r`n", "`n" -replace "`r", "`n"
    # Convert markdown links [label](url) -> label (url) or url if label looks like domain
    $text = [regex]::Replace($text, '\[([^\]]+)\]\((https?://[^)]+)\)', {
        param($m)
        $label = $m.Groups[1].Value
        $url = $m.Groups[2].Value
        if ($url -like "*$label*") { return $url }
        return "$label ($url)"
    })
    # Strip heading markers, bold/italic markers, inline code backticks
    $text = [regex]::Replace($text, '(?m)^#{1,6}\s+', '')
    $text = $text -replace '\*\*([^*]+)\*\*', '$1'
    $text = $text -replace '`([^`]+)`', '$1'
    # Normalize whitespace for parity comparison
    $lines = $text -split "`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' }
    return ($lines -join "`n")
}

function Normalize-PlainText {
    param([Parameter(Mandatory)][string]$Text)
    $norm = $Text -replace "`r`n", "`n" -replace "`r", "`n"
    $lines = $norm -split "`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' }
    return ($lines -join "`n")
}

function Test-PngFile {
    param(
        [Parameter(Mandatory)][string]$FilePath,
        [Parameter(Mandatory)][int]$ExpectedWidth,
        [Parameter(Mandatory)][int]$ExpectedHeight,
        [Parameter(Mandatory)][string]$Label,
        [System.Collections.Generic.List[string]]$Errors
    )

    if (-not (Test-Path -LiteralPath $FilePath)) {
        $Errors.Add("Missing PNG for ${Label}: $FilePath")
        return
    }

    try {
        $bmp = New-Object System.Drawing.Bitmap($FilePath)
        try {
            if ($bmp.Width -ne $ExpectedWidth -or $bmp.Height -ne $ExpectedHeight) {
                $Errors.Add("Dimension mismatch for ${Label}: got $($bmp.Width)x$($bmp.Height), expected ${ExpectedWidth}x${ExpectedHeight} ($FilePath)")
                return
            }

            # Sample a grid to confirm image is non-empty (has visible pixels)
            $stepX = [Math]::Max(1, [int]($bmp.Width / 24))
            $stepY = [Math]::Max(1, [int]($bmp.Height / 24))
            $visible = 0
            for ($y = 0; $y -lt $bmp.Height; $y += $stepY) {
                for ($x = 0; $x -lt $bmp.Width; $x += $stepX) {
                    $px = $bmp.GetPixel($x, $y)
                    if ($px.A -gt 0 -and ($px.R -gt 0 -or $px.G -gt 0 -or $px.B -gt 0)) {
                        $visible++
                    }
                }
            }
            if ($visible -eq 0) {
                $Errors.Add("Image appears visually empty for ${Label}: $FilePath")
            }
        } finally {
            $bmp.Dispose()
        }
    } catch {
        $Errors.Add("Invalid PNG image for ${Label} ($FilePath): $($_.Exception.Message)")
    }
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
        return
    }
    if ($prop.Value -isnot [string]) {
        $Errors.Add("Field '$Name' in $Context must be a string.")
        return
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
}

function Invoke-StoreListingValidation {
    param(
        [Parameter(Mandatory)][string]$RootDir,
        [Parameter(Mandatory)][string]$ListingFile,
        [Parameter(Mandatory)][string]$SchemaFile,
        [string]$OverrideReleaseNotes = '',
        [bool]$CheckManifest = $true,
        [bool]$CheckMsixAssets = $true
    )

    $errors = New-Object System.Collections.Generic.List[string]

    if (-not (Test-Path -LiteralPath $SchemaFile)) {
        $errors.Add("Schema file not found: $SchemaFile")
        return $errors
    }
    try {
        $null = Get-Content -LiteralPath $SchemaFile -Raw | ConvertFrom-Json
    } catch {
        $errors.Add("Schema file is not valid JSON ($SchemaFile): $($_.Exception.Message)")
        return $errors
    }

    if (-not (Test-Path -LiteralPath $ListingFile)) {
        $errors.Add("Listing file not found: $ListingFile")
        return $errors
    }

    $listing = $null
    try {
        $listing = Get-Content -LiteralPath $ListingFile -Raw | ConvertFrom-Json
    } catch {
        $errors.Add("Listing file is not valid JSON ($ListingFile): $($_.Exception.Message)")
        return $errors
    }

    $allowedTopKeys = @(
        'schemaVersion', 'productId', 'packageIdentityName', 'publisherDisplayName',
        'language', 'title', 'shortTitle', 'shortDescription', 'description',
        'features', 'searchTerms', 'category', 'subcategory',
        'privacyPolicyUrl', 'privacyPolicyTextPath', 'supportUrl', 'websiteUrl',
        'licenseTermsUrl', 'copyrightAndTrademarkInfo', 'releaseNotesPath',
        'notesForCertification', 'capabilityJustifications', 'ageRating',
        'assets', 'screenshots', 'trailers'
    )
    Test-ObjectKeysAllowed -Obj $listing -AllowedKeys $allowedTopKeys -Context 'listing.json' -Errors $errors

    if ($null -eq $listing.PSObject.Properties['schemaVersion'] -or $listing.schemaVersion -ne 1) {
        $errors.Add("Field 'schemaVersion' must equal 1.")
    }

    Test-StringField -Obj $listing -Name 'productId' -Pattern '^9[A-Z0-9]{11}$' -Errors $errors
    Test-StringField -Obj $listing -Name 'packageIdentityName' -MinLength 3 -MaxLength 50 -Errors $errors
    Test-StringField -Obj $listing -Name 'publisherDisplayName' -MinLength 1 -MaxLength 256 -Errors $errors
    Test-StringField -Obj $listing -Name 'language' -Pattern '^[a-z]{2}-[A-Z]{2}$' -Errors $errors
    Test-StringField -Obj $listing -Name 'title' -MinLength 1 -MaxLength 200 -Errors $errors
    Test-StringField -Obj $listing -Name 'shortTitle' -MinLength 1 -MaxLength 40 -Errors $errors
    Test-StringField -Obj $listing -Name 'shortDescription' -MinLength 10 -MaxLength 300 -Errors $errors
    Test-StringField -Obj $listing -Name 'description' -MinLength 50 -MaxLength 10000 -Errors $errors
    Test-StringField -Obj $listing -Name 'category' -MinLength 1 -MaxLength 100 -Errors $errors
    Test-StringField -Obj $listing -Name 'subcategory' -MinLength 0 -MaxLength 100 -Required $false -Errors $errors
    Test-StringField -Obj $listing -Name 'privacyPolicyUrl' -Pattern '^https://' -Errors $errors
    Test-StringField -Obj $listing -Name 'privacyPolicyTextPath' -MinLength 1 -Errors $errors
    Test-StringField -Obj $listing -Name 'supportUrl' -Pattern '^https://' -Errors $errors
    Test-StringField -Obj $listing -Name 'websiteUrl' -Pattern '^https://' -Errors $errors
    Test-StringField -Obj $listing -Name 'licenseTermsUrl' -Pattern '^https://' -Required $false -Errors $errors
    Test-StringField -Obj $listing -Name 'copyrightAndTrademarkInfo' -MinLength 0 -MaxLength 200 -Required $false -Errors $errors
    Test-StringField -Obj $listing -Name 'releaseNotesPath' -MinLength 1 -Errors $errors
    Test-StringField -Obj $listing -Name 'notesForCertification' -MinLength 0 -MaxLength 4000 -Required $false -Errors $errors

    # Features (1..20, each 5..200 chars)
    $featuresProp = $listing.PSObject.Properties['features']
    if ($null -eq $featuresProp -or $null -eq $featuresProp.Value) {
        $errors.Add("Missing required array 'features'.")
    } else {
        $features = @($featuresProp.Value)
        if ($features.Count -lt 1 -or $features.Count -gt 20) {
            $errors.Add("Field 'features' must contain between 1 and 20 items (got $($features.Count)).")
        }
        for ($i = 0; $i -lt $features.Count; $i++) {
            $f = [string]$features[$i]
            if ($f.Length -lt 5 -or $f.Length -gt 200) {
                $errors.Add("features[$i] length $($f.Length) must be between 5 and 200.")
            }
        }
    }

    # Search terms (1..7, each 1..30 chars)
    $termsProp = $listing.PSObject.Properties['searchTerms']
    if ($null -eq $termsProp -or $null -eq $termsProp.Value) {
        $errors.Add("Missing required array 'searchTerms'.")
    } else {
        $terms = @($termsProp.Value)
        if ($terms.Count -lt 1 -or $terms.Count -gt 7) {
            $errors.Add("Field 'searchTerms' must contain between 1 and 7 items (got $($terms.Count)).")
        }
        for ($i = 0; $i -lt $terms.Count; $i++) {
            $t = [string]$terms[$i]
            if ($t.Length -lt 1 -or $t.Length -gt 30) {
                $errors.Add("searchTerms[$i] '$t' length $($t.Length) exceeds Partner Center limit (1..30).")
            }
        }
    }

    # Capability justifications
    $capProp = $listing.PSObject.Properties['capabilityJustifications']
    if ($null -eq $capProp -or $null -eq $capProp.Value) {
        $errors.Add("Missing required object 'capabilityJustifications'.")
    } else {
        $caps = $capProp.Value
        $reqCaps = @('runFullTrust', 'privateNetworkClientServer', 'location', 'bluetooth')
        Test-ObjectKeysAllowed -Obj $caps -AllowedKeys $reqCaps -Context 'capabilityJustifications' -Errors $errors
        foreach ($capName in $reqCaps) {
            Test-StringField -Obj $caps -Name $capName -MinLength 20 -MaxLength 1000 -Context 'capabilityJustifications' -Errors $errors
        }
    }

    # Age rating
    $ageProp = $listing.PSObject.Properties['ageRating']
    if ($null -eq $ageProp -or $null -eq $ageProp.Value) {
        $errors.Add("Missing required object 'ageRating'.")
    } else {
        $age = $ageProp.Value
        Test-ObjectKeysAllowed -Obj $age -AllowedKeys @('category', 'hasUserInteraction', 'sharesPersonalInfo', 'sharesLocation', 'hasDigitalPurchases', 'notes') -Context 'ageRating' -Errors $errors
        Test-StringField -Obj $age -Name 'category' -MinLength 1 -Context 'ageRating' -Errors $errors
        Test-StringField -Obj $age -Name 'notes' -MinLength 10 -MaxLength 1000 -Context 'ageRating' -Errors $errors
        foreach ($bKey in @('hasUserInteraction', 'sharesPersonalInfo', 'sharesLocation', 'hasDigitalPurchases')) {
            $bp = $age.PSObject.Properties[$bKey]
            if ($null -eq $bp -or $bp.Value -isnot [bool]) {
                $errors.Add("ageRating.$bKey must be a boolean.")
            }
        }
    }

    # Partner Center 7 Artwork Assets
    $expectedAssets = [ordered]@{
        Icon              = @{ W = 300; H = 300 }
        StoreLogoSquare   = @{ W = 1080; H = 1080 }
        StoreLogo9x16     = @{ W = 1440; H = 2160 }
        PromotionalArt16x9 = @{ W = 1920; H = 1080 }
        BoxArt            = @{ W = 358; H = 358 }
        FeatureBanner     = @{ W = 1000; H = 800 }
        CompactBanner     = @{ W = 414; H = 180 }
    }
    $assetsProp = $listing.PSObject.Properties['assets']
    if ($null -eq $assetsProp -or $null -eq $assetsProp.Value) {
        $errors.Add("Missing required object 'assets'.")
    } else {
        $assetsObj = $assetsProp.Value
        Test-ObjectKeysAllowed -Obj $assetsObj -AllowedKeys @($expectedAssets.Keys) -Context 'assets' -Errors $errors
        foreach ($assetName in $expectedAssets.Keys) {
            $spec = $expectedAssets[$assetName]
            $ap = $assetsObj.PSObject.Properties[$assetName]
            if ($null -eq $ap -or $null -eq $ap.Value) {
                $errors.Add("Missing required Store asset entry 'assets.$assetName'.")
                continue
            }
            $entry = $ap.Value
            Test-ObjectKeysAllowed -Obj $entry -AllowedKeys @('path', 'width', 'height', 'imageType') -Context "assets.$assetName" -Errors $errors
            if ($entry.width -ne $spec.W -or $entry.height -ne $spec.H) {
                $errors.Add("assets.$assetName declared dimensions $($entry.width)x$($entry.height) must be $($spec.W)x$($spec.H).")
            }
            $fullAssetPath = Join-Path $RootDir ($entry.path -replace '/', '\')
            Test-PngFile -FilePath $fullAssetPath -ExpectedWidth $spec.W -ExpectedHeight $spec.H -Label "assets.$assetName" -Errors $errors
        }
    }

    # Screenshots (1..10, 1920x1080 PNG)
    $shotsProp = $listing.PSObject.Properties['screenshots']
    if ($null -eq $shotsProp -or $null -eq $shotsProp.Value) {
        $errors.Add("Missing required array 'screenshots'.")
    } else {
        $shots = @($shotsProp.Value)
        if ($shots.Count -lt 1 -or $shots.Count -gt 10) {
            $errors.Add("Field 'screenshots' must contain between 1 and 10 desktop images (got $($shots.Count)).")
        }
        for ($i = 0; $i -lt $shots.Count; $i++) {
            $s = $shots[$i]
            Test-ObjectKeysAllowed -Obj $s -AllowedKeys @('path', 'caption', 'width', 'height') -Context "screenshots[$i]" -Errors $errors
            Test-StringField -Obj $s -Name 'caption' -MinLength 5 -MaxLength 200 -Context "screenshots[$i]" -Errors $errors
            if ($s.width -ne 1920 -or $s.height -ne 1080) {
                $errors.Add("screenshots[$i] declared dimensions must be 1920x1080.")
            }
            $fullShotPath = Join-Path $RootDir ($s.path -replace '/', '\')
            Test-PngFile -FilePath $fullShotPath -ExpectedWidth 1920 -ExpectedHeight 1080 -Label "screenshots[$i]" -Errors $errors
        }
    }

    # Optional Trailers (each requires .mp4 + 1920x1080 .png thumbnail + WEBVTT .vtt captions)
    $trailersProp = $listing.PSObject.Properties['trailers']
    if ($null -ne $trailersProp -and $null -ne $trailersProp.Value) {
        $trailers = @($trailersProp.Value)
        if ($trailers.Count -gt 15) {
            $errors.Add("Field 'trailers' exceeds Partner Center maximum of 15.")
        }
        for ($i = 0; $i -lt $trailers.Count; $i++) {
            $tr = $trailers[$i]
            Test-ObjectKeysAllowed -Obj $tr -AllowedKeys @('title', 'videoPath', 'thumbnailPath', 'captionsPath') -Context "trailers[$i]" -Errors $errors
            Test-StringField -Obj $tr -Name 'title' -MinLength 1 -MaxLength 200 -Context "trailers[$i]" -Errors $errors
            Test-StringField -Obj $tr -Name 'videoPath' -Pattern '\.mp4$' -Context "trailers[$i]" -Errors $errors
            Test-StringField -Obj $tr -Name 'thumbnailPath' -Pattern '\.png$' -Context "trailers[$i]" -Errors $errors
            Test-StringField -Obj $tr -Name 'captionsPath' -Pattern '\.vtt$' -Context "trailers[$i]" -Errors $errors

            $vPath = Join-Path $RootDir ($tr.videoPath -replace '/', '\')
            $tPath = Join-Path $RootDir ($tr.thumbnailPath -replace '/', '\')
            $cPath = Join-Path $RootDir ($tr.captionsPath -replace '/', '\')

            if (-not (Test-Path -LiteralPath $vPath)) {
                $errors.Add("Missing trailer video for trailers[$i]: $vPath")
            }
            Test-PngFile -FilePath $tPath -ExpectedWidth 1920 -ExpectedHeight 1080 -Label "trailers[$i].thumbnail" -Errors $errors
            if (-not (Test-Path -LiteralPath $cPath)) {
                $errors.Add("Missing trailer captions for trailers[$i]: $cPath")
            } else {
                $vtt = Get-Content -LiteralPath $cPath -Raw
                if ($vtt -notmatch '^\s*WEBVTT\b') {
                    $errors.Add("Trailer captions for trailers[$i] must begin with WEBVTT header: $cPath")
                }
            }
        }
    }

    # Release notes (<= 1,500 characters, plain text)
    $rnPath = if ($OverrideReleaseNotes) {
        $OverrideReleaseNotes
    } elseif ($null -ne $listing.PSObject.Properties['releaseNotesPath'] -and $listing.releaseNotesPath) {
        Join-Path $RootDir ($listing.releaseNotesPath -replace '/', '\')
    } else {
        ''
    }
    if ($rnPath) {
        if (-not (Test-Path -LiteralPath $rnPath)) {
            $errors.Add("Release notes file not found: $rnPath")
        } else {
            $rnRaw = (Get-Content -LiteralPath $rnPath -Raw) -replace "`r`n", "`n"
            $rnTrimmed = $rnRaw.Trim()
            if ($rnTrimmed.Length -eq 0) {
                $errors.Add("Release notes file is empty: $rnPath")
            } elseif ($rnTrimmed.Length -gt 1500) {
                $errors.Add("Release notes exceed Partner Center 1,500-character limit ($($rnTrimmed.Length) chars): $rnPath")
            }
            if ($rnTrimmed -match '(?m)^#{1,6}\s+' -or $rnTrimmed -match '\[[^\]]+\]\(https?://') {
                $errors.Add("Release notes must be plain text without Markdown headings or links: $rnPath")
            }
        }
    }

    # Privacy Policy parity (PRIVACY.md <-> store/privacy-policy.txt)
    if ($null -ne $listing.PSObject.Properties['privacyPolicyTextPath'] -and $listing.privacyPolicyTextPath) {
        $ppTextFile = Join-Path $RootDir ($listing.privacyPolicyTextPath -replace '/', '\')
        $ppMdFile = Join-Path $RootDir 'PRIVACY.md'
        if (-not (Test-Path -LiteralPath $ppTextFile)) {
            $errors.Add("Privacy policy plain-text mirror not found: $ppTextFile")
        } elseif (Test-Path -LiteralPath $ppMdFile) {
            $mdNorm = Normalize-PrivacyMarkdownToText -Markdown (Get-Content -LiteralPath $ppMdFile -Raw)
            $txtNorm = Normalize-PlainText -Text (Get-Content -LiteralPath $ppTextFile -Raw)
            if ($mdNorm -cne $txtNorm) {
                $errors.Add("Privacy policy parity mismatch between PRIVACY.md and $($listing.privacyPolicyTextPath).")
            }
        }
    }

    # Manifest identity parity
    if ($CheckManifest) {
        $manifestPath = Join-Path $RootDir 'src\HAWindows\Package.appxmanifest'
        if (-not (Test-Path -LiteralPath $manifestPath)) {
            $errors.Add("Package.appxmanifest not found at $manifestPath")
        } else {
            [xml]$manifest = Get-Content -LiteralPath $manifestPath -Raw
            $ns = New-Object System.Xml.XmlNamespaceManager($manifest.NameTable)
            $ns.AddNamespace('m', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
            $identityNode = $manifest.SelectSingleNode('/m:Package/m:Identity', $ns)
            $displayNameNode = $manifest.SelectSingleNode('/m:Package/m:Properties/m:DisplayName', $ns)
            $pubDisplayNode = $manifest.SelectSingleNode('/m:Package/m:Properties/m:PublisherDisplayName', $ns)

            if ($identityNode -and $identityNode.GetAttribute('Name') -cne $listing.packageIdentityName) {
                $errors.Add("Manifest Identity Name '$($identityNode.GetAttribute('Name'))' does not match listing.packageIdentityName '$($listing.packageIdentityName)'.")
            }
            if ($displayNameNode -and $displayNameNode.InnerText -cne $listing.title) {
                $errors.Add("Manifest DisplayName '$($displayNameNode.InnerText)' does not match listing.title '$($listing.title)'.")
            }
            if ($pubDisplayNode -and $pubDisplayNode.InnerText -cne $listing.publisherDisplayName) {
                $errors.Add("Manifest PublisherDisplayName '$($pubDisplayNode.InnerText)' does not match listing.publisherDisplayName '$($listing.publisherDisplayName)'.")
            }
        }
    }

    # Required Windows 11 HiDPI/unplated MSIX assets
    if ($CheckMsixAssets) {
        $msixDir = Join-Path $RootDir 'src\HAWindows\Assets'
        foreach ($sz in @(16, 24, 32, 48, 256)) {
            Test-PngFile -FilePath (Join-Path $msixDir "Square44x44Logo.targetsize-$sz.png") -ExpectedWidth $sz -ExpectedHeight $sz -Label "MSIX targetsize-$sz" -Errors $errors
            Test-PngFile -FilePath (Join-Path $msixDir "Square44x44Logo.targetsize-${sz}_altform-unplated.png") -ExpectedWidth $sz -ExpectedHeight $sz -Label "MSIX targetsize-${sz}_altform-unplated" -Errors $errors
            Test-PngFile -FilePath (Join-Path $msixDir "Square44x44Logo.targetsize-${sz}_altform-lightunplated.png") -ExpectedWidth $sz -ExpectedHeight $sz -Label "MSIX targetsize-${sz}_altform-lightunplated" -Errors $errors
        }
        Test-PngFile -FilePath (Join-Path $msixDir 'AppLogo.png') -ExpectedWidth 96 -ExpectedHeight 96 -Label 'MSIX AppLogo.png' -Errors $errors
        if (-not (Test-Path -LiteralPath (Join-Path $msixDir 'trayicon.ico'))) {
            $errors.Add('Missing MSIX asset: src\HAWindows\Assets\trayicon.ico')
        }
    }

    return ,$errors
}

function New-SolidTestPng {
    param([string]$Path, [int]$W, [int]$H)
    $dir = Split-Path -Path $Path -Parent
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    $bmp = New-Object System.Drawing.Bitmap($W, $H)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.Clear([System.Drawing.Color]::FromArgb(255, 41, 182, 246))
        $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    } finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

function Invoke-SelfTests {
    param([string]$SourceRepoRoot)

    Write-Host 'Running Test-StoreListing.ps1 self-tests...'
    $tmp = Join-Path ([System.IO.Path]::GetTempPath()) ("ha-listing-selftest-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $tmp -Force | Out-Null
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)

    try {
        # Prepare a minimal valid fixture workspace
        $schemaSrc = Join-Path $SourceRepoRoot 'store\listing.schema.json'
        $listingSrc = Join-Path $SourceRepoRoot 'store\listing.json'
        $storeDir = Join-Path $tmp 'store'
        New-Item -ItemType Directory -Path (Join-Path $storeDir 'assets') -Force | Out-Null
        New-Item -ItemType Directory -Path (Join-Path $storeDir 'screenshots') -Force | Out-Null
        New-Item -ItemType Directory -Path (Join-Path $storeDir 'release-notes') -Force | Out-Null
        New-Item -ItemType Directory -Path (Join-Path $storeDir 'trailers') -Force | Out-Null

        Copy-Item -LiteralPath $schemaSrc -Destination (Join-Path $storeDir 'listing.schema.json')
        Copy-Item -LiteralPath $listingSrc -Destination (Join-Path $storeDir 'listing.json')
        [System.IO.File]::WriteAllText((Join-Path $tmp 'PRIVACY.md'), "# Privacy Policy`n`nZero telemetry. See [Home](https://example.com).", $utf8NoBom)
        [System.IO.File]::WriteAllText((Join-Path $storeDir 'privacy-policy.txt'), "Privacy Policy`n`nZero telemetry. See Home (https://example.com).", $utf8NoBom)
        [System.IO.File]::WriteAllText((Join-Path $storeDir 'release-notes\v1.0.0.txt'), "Plain text release notes for v1.0.0.", $utf8NoBom)

        New-SolidTestPng -Path (Join-Path $storeDir 'assets\Icon.png') -W 300 -H 300
        New-SolidTestPng -Path (Join-Path $storeDir 'assets\StoreLogoSquare.png') -W 1080 -H 1080
        New-SolidTestPng -Path (Join-Path $storeDir 'assets\StoreLogo9x16.png') -W 1440 -H 2160
        New-SolidTestPng -Path (Join-Path $storeDir 'assets\PromotionalArt16x9.png') -W 1920 -H 1080
        New-SolidTestPng -Path (Join-Path $storeDir 'assets\BoxArt.png') -W 358 -H 358
        New-SolidTestPng -Path (Join-Path $storeDir 'assets\FeatureBanner.png') -W 1000 -H 800
        New-SolidTestPng -Path (Join-Path $storeDir 'assets\CompactBanner.png') -W 414 -H 180
        foreach ($s in @('01-dashboard.png', '02-sensors.png', '03-notifications.png', '04-settings.png')) {
            New-SolidTestPng -Path (Join-Path $storeDir "screenshots\$s") -W 1920 -H 1080
        }

        $listingFile = Join-Path $storeDir 'listing.json'
        $schemaFile = Join-Path $storeDir 'listing.schema.json'
        $baseJson = Get-Content -LiteralPath $listingFile -Raw

        # Case 1: Valid baseline passes
        $errs = Invoke-StoreListingValidation -RootDir $tmp -ListingFile $listingFile -SchemaFile $schemaFile -CheckManifest $false -CheckMsixAssets $false
        if ($errs.Count -ne 0) { throw "SelfTest Case 1 (valid baseline) failed unexpectedly: $($errs -join '; ')" }

        # Case 2: Missing required field fails
        $obj = $baseJson | ConvertFrom-Json
        $obj.PSObject.Properties.Remove('shortDescription')
        [System.IO.File]::WriteAllText($listingFile, ($obj | ConvertTo-Json -Depth 10), $utf8NoBom)
        $errs = Invoke-StoreListingValidation -RootDir $tmp -ListingFile $listingFile -SchemaFile $schemaFile -CheckManifest $false -CheckMsixAssets $false
        if ($errs.Count -eq 0) { throw 'SelfTest Case 2 (missing required field) did not fail as expected.' }

        # Case 3: Search term character-limit overflow (> 30 chars) fails
        $obj = $baseJson | ConvertFrom-Json
        $obj.searchTerms = @('This search term is way longer than thirty characters')
        [System.IO.File]::WriteAllText($listingFile, ($obj | ConvertTo-Json -Depth 10), $utf8NoBom)
        $errs = Invoke-StoreListingValidation -RootDir $tmp -ListingFile $listingFile -SchemaFile $schemaFile -CheckManifest $false -CheckMsixAssets $false
        if ($errs.Count -eq 0) { throw 'SelfTest Case 3 (search term overflow) did not fail as expected.' }

        # Case 4: Release notes > 1,500 chars fails
        [System.IO.File]::WriteAllText($listingFile, $baseJson, $utf8NoBom)
        [System.IO.File]::WriteAllText((Join-Path $storeDir 'release-notes\v1.0.0.txt'), ('A' * 1501), $utf8NoBom)
        $errs = Invoke-StoreListingValidation -RootDir $tmp -ListingFile $listingFile -SchemaFile $schemaFile -CheckManifest $false -CheckMsixAssets $false
        if ($errs.Count -eq 0) { throw 'SelfTest Case 4 (release notes > 1500 chars) did not fail as expected.' }
        [System.IO.File]::WriteAllText((Join-Path $storeDir 'release-notes\v1.0.0.txt'), 'Plain text release notes for v1.0.0.', $utf8NoBom)

        # Case 5: Wrong image dimensions fail
        New-SolidTestPng -Path (Join-Path $storeDir 'assets\Icon.png') -W 256 -H 256
        $errs = Invoke-StoreListingValidation -RootDir $tmp -ListingFile $listingFile -SchemaFile $schemaFile -CheckManifest $false -CheckMsixAssets $false
        if ($errs.Count -eq 0) { throw 'SelfTest Case 5 (wrong image dimensions) did not fail as expected.' }
        New-SolidTestPng -Path (Join-Path $storeDir 'assets\Icon.png') -W 300 -H 300

        # Case 6: Missing trailer companions (thumbnail/captions) fails
        $obj = $baseJson | ConvertFrom-Json
        $obj.trailers = @([pscustomobject]@{
            title = 'Demo'
            videoPath = 'store/trailers/demo.mp4'
            thumbnailPath = 'store/trailers/demo.png'
            captionsPath = 'store/trailers/demo.vtt'
        })
        [System.IO.File]::WriteAllText($listingFile, ($obj | ConvertTo-Json -Depth 10), $utf8NoBom)
        $errs = Invoke-StoreListingValidation -RootDir $tmp -ListingFile $listingFile -SchemaFile $schemaFile -CheckManifest $false -CheckMsixAssets $false
        if ($errs.Count -lt 3) { throw "SelfTest Case 6 (missing trailer files) expected >= 3 errors, got $($errs.Count)." }

        # Case 7: Broken privacy-policy parity fails
        [System.IO.File]::WriteAllText($listingFile, $baseJson, $utf8NoBom)
        [System.IO.File]::WriteAllText((Join-Path $storeDir 'privacy-policy.txt'), 'Out of sync privacy text.', $utf8NoBom)
        $errs = Invoke-StoreListingValidation -RootDir $tmp -ListingFile $listingFile -SchemaFile $schemaFile -CheckManifest $false -CheckMsixAssets $false
        if ($errs.Count -eq 0) { throw 'SelfTest Case 7 (privacy policy mismatch) did not fail as expected.' }

        Write-Host 'All 7 Test-StoreListing.ps1 self-tests passed!'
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

if (-not $ListingPath) { $ListingPath = Join-Path $RepoRoot 'store\listing.json' }
if (-not $SchemaPath) { $SchemaPath = Join-Path $RepoRoot 'store\listing.schema.json' }

$validationErrors = Invoke-StoreListingValidation `
    -RootDir $RepoRoot `
    -ListingFile $ListingPath `
    -SchemaFile $SchemaPath `
    -OverrideReleaseNotes $ReleaseNotesPath `
    -CheckManifest (-not $SkipManifestParity) `
    -CheckMsixAssets (-not $SkipMsixAssetCheck)

if ($validationErrors.Count -gt 0) {
    foreach ($err in $validationErrors) {
        Write-Error $err
    }
    exit 1
}

Write-Host "Store listing validation passed: $ListingPath"
