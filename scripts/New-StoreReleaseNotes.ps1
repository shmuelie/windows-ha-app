[CmdletBinding()]
param(
    [string]$Version,
    [string]$RepoRoot,
    [string]$ChangelogPath,
    [string]$OutputPath,
    [switch]$IncludeDetails,
    [switch]$AsError,
    [switch]$PassThru,
    [switch]$SelfTest
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$MaxReleaseNotesLength = 1500

function Convert-MarkdownInlineToPlainText {
    param([AllowEmptyString()][string]$Text)

    $s = $Text
    # Remove HTML comments
    $s = [regex]::Replace($s, '<!--.*?-->', '')
    # [label](url) -> label
    $s = [regex]::Replace($s, '\[([^\]]+)\]\((?:[^()\s]+|\([^)]*\))+\)', '$1')
    # [label][ref] -> label
    $s = [regex]::Replace($s, '\[([^\]]+)\]\[[^\]]*\]', '$1')
    # Inline code `x` -> x
    $s = [regex]::Replace($s, '`([^`]+)`', '$1')
    # Bold **x** or __x__ -> x
    $s = [regex]::Replace($s, '\*\*([^*]+)\*\*', '$1')
    $s = [regex]::Replace($s, '(?<!\w)__([^_]+)__(?!\w)', '$1')
    # Italic *x* or _x_ -> x (preserve snake_case identifiers)
    $s = [regex]::Replace($s, '(?<!\*)\*([^*]+)\*(?!\*)', '$1')
    $s = [regex]::Replace($s, '(?<!\w)_([^_]+)_(?!\w)', '$1')
    # Collapse excess spaces
    $s = [regex]::Replace($s, '\s+', ' ').Trim()
    return $s
}

function Get-SectionLabel {
    param([Parameter(Mandatory)][string]$Heading)

    switch ($Heading.Trim().ToLowerInvariant()) {
        'added'      { return 'New features:' }
        'changed'    { return 'Changes:' }
        'fixed'      { return 'Fixes:' }
        'deprecated' { return 'Deprecations:' }
        'removed'    { return 'Removed:' }
        'security'   { return 'Security:' }
        default      { return "$($Heading.Trim()):" }
    }
}

function ConvertFrom-ChangelogSection {
    param(
        [Parameter(Mandatory)][string]$ChangelogContent,
        [Parameter(Mandatory)][string]$TargetVersion,
        [switch]$WithDetails
    )

    $cleanVer = $TargetVersion.Trim().TrimStart('v', 'V')
    $norm = $ChangelogContent -replace "`r`n", "`n" -replace "`r", "`n"
    $lines = $norm -split "`n"

    # Find matching ## [X.Y.Z] heading
    $inSection = $false
    $sectionLines = New-Object System.Collections.Generic.List[string]
    $escapedVer = [regex]::Escape($cleanVer)
    $targetPattern = "^##\s+\[?v?$escapedVer\]?(?:\s|$|-)"

    foreach ($line in $lines) {
        if ($line -match '^##\s+') {
            if ($inSection) {
                break
            }
            if ($line -match $targetPattern) {
                $inSection = $true
                continue
            }
        } elseif ($inSection) {
            $sectionLines.Add($line)
        }
    }

    if (-not $inSection) {
        throw "Version section '[$cleanVer]' was not found in CHANGELOG.md."
    }

    # Drop Markdown reference-link definitions (e.g. [1.0.0]: https://...)
    $filteredLines = New-Object System.Collections.Generic.List[string]
    foreach ($line in $sectionLines) {
        if ($line -match '^\s*\[[^\]]+\]:\s+\S+') {
            continue
        }
        $filteredLines.Add($line)
    }

    # Parse ### subsections and multi-paragraph list items
    $sections = New-Object System.Collections.Generic.List[object]
    $currentHeading = ''
    $currentItems = New-Object System.Collections.Generic.List[object]
    $activeItem = $null

    $flushItem = {
        if ($null -ne $activeItem) {
            $currentItems.Add($activeItem)
            $activeItem = $null
        }
    }

    $flushSection = {
        & $flushItem
        if ($currentItems.Count -gt 0) {
            $sections.Add([pscustomobject]@{
                Heading = $currentHeading
                Items   = @($currentItems.ToArray())
            })
            $currentItems.Clear()
        }
    }

    foreach ($line in $filteredLines) {
        if ($line -match '^###\s+(.+)$') {
            & $flushSection
            $currentHeading = $Matches[1].Trim()
            continue
        }

        if ($line -match '^[-*]\s+(.+)$') {
            & $flushItem
            $rawSynopsis = $Matches[1]
            $isInternal = ($rawSynopsis -imatch '<!--\s*internal\s*-->')
            $activeItem = [pscustomobject]@{
                Synopsis   = $rawSynopsis
                Details    = (New-Object System.Collections.Generic.List[string])
                IsInternal = $isInternal
                PendingGap = $false
            }
            continue
        }

        if ($null -ne $activeItem) {
            if ($line.Trim() -eq '') {
                $activeItem.PendingGap = $true
            } elseif ($line -match '^\s{2,}(.+)$') {
                $detailText = $Matches[1]
                if ($detailText -imatch '<!--\s*internal\s*-->') {
                    $activeItem.IsInternal = $true
                }
                if ($activeItem.Details.Count -eq 0 -or $activeItem.PendingGap) {
                    $activeItem.Details.Add($detailText)
                } else {
                    $lastIdx = $activeItem.Details.Count - 1
                    $activeItem.Details[$lastIdx] = ($activeItem.Details[$lastIdx] + ' ' + $detailText)
                }
                $activeItem.PendingGap = $false
            }
        }
    }
    & $flushSection

    # Render plain text, suppressing internal items and empty sections
    $outBlocks = New-Object System.Collections.Generic.List[string]
    foreach ($sec in $sections) {
        $visibleLines = New-Object System.Collections.Generic.List[string]
        foreach ($item in $sec.Items) {
            if ($item.IsInternal) { continue }
            $syn = Convert-MarkdownInlineToPlainText -Text $item.Synopsis
            if (-not $syn) { continue }
            $visibleLines.Add("- $syn")
            if ($WithDetails -and $item.Details.Count -gt 0) {
                foreach ($d in $item.Details) {
                    $cleanDetail = Convert-MarkdownInlineToPlainText -Text $d
                    if ($cleanDetail) {
                        $visibleLines.Add("  $cleanDetail")
                    }
                }
            }
        }
        if ($visibleLines.Count -gt 0) {
            $block = New-Object System.Collections.Generic.List[string]
            if ($sec.Heading) {
                $block.Add((Get-SectionLabel -Heading $sec.Heading))
            }
            foreach ($vl in $visibleLines) {
                $block.Add($vl)
            }
            $outBlocks.Add(($block -join "`n"))
        }
    }

    if ($outBlocks.Count -eq 0) {
        throw "Version section '[$cleanVer]' produced no public release note items."
    }

    return ($outBlocks -join "`n`n")
}

function Invoke-SelfTest {
    $sampleChangelog = @"
# Changelog

## [1.2.0] - 2026-12-24

### Added
- Added **dark mode** [dashboard](https://example.com/dash) and ``microphone_in_use`` sensor.

  Indented implementation detail mentioning ``SettingsService`` and extra context.
- Internal CI pipeline tweak <!-- internal -->
- Another visible feature with _italic_ text and [ref link][r1].
  <!-- internal --> hidden detail marks the whole item internal.

### Changed
- Internal-only refactor <!-- internal -->

### Fixed
- Fixed *WebSocket* reconnect delay after resume.

[r1]: https://example.com/ref
[1.2.0]: https://example.com/v1.2.0

## [1.1.0] - 2026-11-01
### Added
- Older item.
"@

    # 1. Default synopsis-only mode: drops internal items, suppresses empty Changed section, strips markdown, keeps snake_case
    $defaultNotes = ConvertFrom-ChangelogSection -ChangelogContent $sampleChangelog -TargetVersion '1.2.0'
    if ($defaultNotes -notmatch 'New features:') { throw 'SelfTest failed: missing mapped New features: heading.' }
    if ($defaultNotes -notmatch 'Fixes:') { throw 'SelfTest failed: missing mapped Fixes: heading.' }
    if ($defaultNotes -match 'Changes:') { throw 'SelfTest failed: empty Changes section should be suppressed.' }
    if ($defaultNotes -match 'Internal CI' -or $defaultNotes -match 'hidden detail' -or $defaultNotes -match 'Another visible') {
        throw 'SelfTest failed: internal-tagged items (synopsis or detail) were not dropped.'
    }
    if ($defaultNotes -match 'Indented implementation detail') {
        throw 'SelfTest failed: detail paragraph should be omitted in default synopsis mode.'
    }
    if ($defaultNotes -notmatch 'microphone_in_use') {
        throw 'SelfTest failed: snake_case identifier was corrupted.'
    }
    if ($defaultNotes -match 'https://|\*\*|`') {
        throw 'SelfTest failed: markdown formatting or URLs leaked into plain text.'
    }

    # 2. -IncludeDetails appends indented detail paragraphs
    $detailedNotes = ConvertFrom-ChangelogSection -ChangelogContent $sampleChangelog -TargetVersion 'v1.2.0' -WithDetails
    if ($detailedNotes -notmatch '  Indented implementation detail mentioning SettingsService and extra context\.') {
        throw 'SelfTest failed: -IncludeDetails did not include detail paragraph.'
    }

    # 3. File output check (LF-only UTF-8 without BOM) & -AsError overflow check
    $tmpDir = Join-Path ([System.IO.Path]::GetTempPath()) ("ha-relnotes-test-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $tmpDir -Force | Out-Null
    try {
        $clPath = Join-Path $tmpDir 'CHANGELOG.md'
        $outFile = Join-Path $tmpDir 'v1.2.0.txt'
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllText($clPath, $sampleChangelog, $utf8NoBom)

        & $PSCommandPath -Version '1.2.0' -ChangelogPath $clPath -OutputPath $outFile -AsError
        $rawBytes = [System.IO.File]::ReadAllBytes($outFile)
        if ($rawBytes.Length -ge 3 -and $rawBytes[0] -eq 0xEF -and $rawBytes[1] -eq 0xBB -and $rawBytes[2] -eq 0xBF) {
            throw 'SelfTest failed: output file contains UTF-8 BOM.'
        }
        $rawText = [System.Text.Encoding]::UTF8.GetString($rawBytes)
        if ($rawText.Contains("`r")) {
            throw 'SelfTest failed: output file contains CR characters.'
        }
        if (-not $rawText.EndsWith("`n")) {
            throw 'SelfTest failed: output file does not end with LF.'
        }

        # Overflow test (> 1,500 chars with -AsError)
        $longLine = 'A' * 1600
        $longCl = "## [9.9.9]`n### Added`n- $longLine`n"
        $longClPath = Join-Path $tmpDir 'CHANGELOG-long.md'
        $longOut = Join-Path $tmpDir 'v9.9.9.txt'
        [System.IO.File]::WriteAllText($longClPath, $longCl, $utf8NoBom)
        $threw = $false
        try {
            & $PSCommandPath -Version '9.9.9' -ChangelogPath $longClPath -OutputPath $longOut -AsError
        } catch {
            $threw = $true
        }
        if (-not $threw) {
            throw 'SelfTest failed: -AsError did not reject release notes > 1,500 characters.'
        }
    } finally {
        Remove-Item -LiteralPath $tmpDir -Recurse -Force -ErrorAction SilentlyContinue
    }

    Write-Host 'New-StoreReleaseNotes.ps1 -SelfTest: ALL PASSED'
}

if ($SelfTest) {
    Invoke-SelfTest
    exit 0
}

if (-not $Version) {
    throw 'Parameter -Version is required unless -SelfTest is specified.'
}

if (-not $RepoRoot) {
    $RepoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
} else {
    $RepoRoot = (Resolve-Path -LiteralPath $RepoRoot).Path
}

if (-not $ChangelogPath) {
    $ChangelogPath = Join-Path $RepoRoot 'CHANGELOG.md'
}
if (-not (Test-Path -LiteralPath $ChangelogPath)) {
    throw "CHANGELOG.md not found: $ChangelogPath"
}

$cleanVersion = $Version.Trim().TrimStart('v', 'V')
if (-not $OutputPath) {
    $OutputPath = Join-Path $RepoRoot ("store\release-notes\v$cleanVersion.txt")
}

$changelogRaw = Get-Content -LiteralPath $ChangelogPath -Raw
$notes = ConvertFrom-ChangelogSection -ChangelogContent $changelogRaw -TargetVersion $cleanVersion -WithDetails:$IncludeDetails

if ($notes.Length -gt $MaxReleaseNotesLength) {
    $msg = "Generated release notes for v$cleanVersion exceed Partner Center limit ($($notes.Length) > $MaxReleaseNotesLength characters)."
    if ($AsError) {
        throw $msg
    } else {
        Write-Warning $msg
    }
}

$outDir = Split-Path -Path $OutputPath -Parent
if ($outDir -and -not (Test-Path -LiteralPath $outDir)) {
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($OutputPath, ($notes + "`n"), $utf8NoBom)
Write-Host "Wrote Store release notes ($($notes.Length) chars): $OutputPath"

if ($PassThru) {
    return $notes
}
