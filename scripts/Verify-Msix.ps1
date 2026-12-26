[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$MsixPath,

    [Parameter(Mandatory)]
    [ValidateSet('x64', 'arm64')]
    [string]$ExpectedArch,

    [string]$PdbPath,

    [switch]$ExpectNativeAot,

    [switch]$ExpectSelfContained
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.IO.Compression.FileSystem

$resolvedMsix = (Resolve-Path -LiteralPath $MsixPath).Path
$zip = [System.IO.Compression.ZipFile]::OpenRead($resolvedMsix)
$failures = New-Object System.Collections.Generic.List[string]

try {
    # 1. Inspect AppxManifest.xml
    $manifestEntry = $zip.GetEntry('AppxManifest.xml')
    if (-not $manifestEntry) {
        $failures.Add("AppxManifest.xml missing from $resolvedMsix")
    } else {
        $reader = New-Object System.IO.StreamReader($manifestEntry.Open())
        try {
            $manifestText = $reader.ReadToEnd()
        } finally {
            $reader.Dispose()
        }

        if ($ExpectSelfContained -and ($manifestText -match '<PackageDependency\b[^>]*WindowsAppRuntime')) {
            $failures.Add('AppxManifest.xml still contains a WindowsAppRuntime PackageDependency despite self-contained packaging.')
        }

        if ($manifestText -match '\$(targetnametoken|targetentrypoint)\$') {
            $failures.Add('AppxManifest.xml contains unexpanded MSBuild manifest tokens ($targetnametoken$ or $targetentrypoint$).')
        }

        if ($manifestText -match '<Identity\b[^>]*\bName="HAWindows"' -or $manifestText -match '<Identity\b[^>]*\bPublisher="CN=HAWindows"') {
            $failures.Add('AppxManifest.xml still uses placeholder Identity Name or Publisher.')
        }

        if ($manifestText -notmatch 'UpdateWhileInUse>defer<') {
            $failures.Add('AppxManifest.xml is missing UpdateWhileInUse=defer.')
        }

        $phoneMatch = [regex]::Match($manifestText, '<(?:[a-zA-Z0-9_]+:)?PhoneIdentity\b([^>]*)/?>')
        if ($phoneMatch.Success) {
            $attrs = $phoneMatch.Groups[1].Value
            $ppId = [regex]::Match($attrs, 'PhoneProductId="([^"]*)"')
            $pPubId = [regex]::Match($attrs, 'PhonePublisherId="([^"]*)"')
            $guidRegex = '^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$'
            $zeroGuid = '00000000-0000-0000-0000-000000000000'
            if (-not $ppId.Success -or $ppId.Groups[1].Value -notmatch $guidRegex -or $ppId.Groups[1].Value -eq $zeroGuid) {
                $failures.Add('AppxManifest.xml PhoneIdentity has missing, invalid, or all-zero PhoneProductId.')
            }
            if (-not $pPubId.Success -or $pPubId.Groups[1].Value -notmatch $guidRegex -or $pPubId.Groups[1].Value -eq $zeroGuid) {
                $failures.Add('AppxManifest.xml PhoneIdentity has missing, invalid, or all-zero PhonePublisherId.')
            } else {
                $pubMatch = [regex]::Match($manifestText, '<Identity\b[^>]*\bPublisher="CN=([^"]+)"')
                if ($pubMatch.Success -and ($pPubId.Groups[1].Value -ine $pubMatch.Groups[1].Value)) {
                    $failures.Add("AppxManifest.xml PhonePublisherId ('$($pPubId.Groups[1].Value)') does not match Identity Publisher GUID ('$($pubMatch.Groups[1].Value)').")
                }
            }
        }
    }

    # 2. Inspect HAWindows.exe PE header & leaked paths
    $exeEntry = $zip.Entries | Where-Object { $_.FullName -ieq 'HAWindows.exe' } | Select-Object -First 1
    if (-not $exeEntry) {
        $failures.Add("HAWindows.exe missing from $resolvedMsix")
    } else {
        $ms = New-Object System.IO.MemoryStream
        $stream = $exeEntry.Open()
        try {
            $stream.CopyTo($ms)
        } finally {
            $stream.Dispose()
        }
        $bytes = $ms.ToArray()
        $ms.Dispose()

        if ($bytes.Length -lt 0x100 -or $bytes[0] -ne 0x4D -or $bytes[1] -ne 0x5A) {
            $failures.Add('HAWindows.exe is not a valid PE file.')
        } else {
            $peOffset = [BitConverter]::ToInt32($bytes, 0x3C)
            $machine = [BitConverter]::ToUInt16($bytes, $peOffset + 4)
            $expectedMachine = if ($ExpectedArch -eq 'x64') { 0x8664 } else { 0xAA64 }
            if ($machine -ne $expectedMachine) {
                $failures.Add("HAWindows.exe machine mismatch: got 0x$($machine.ToString('X4')), expected 0x$($expectedMachine.ToString('X4')) ($ExpectedArch).")
            }

            $optMagic = [BitConverter]::ToUInt16($bytes, $peOffset + 24)
            # PE32+ CLR runtime header data directory is index 14 at offset 112 + 14*8 = 224 in optional header
            $clrDirOffset = if ($optMagic -eq 0x20B) { $peOffset + 24 + 224 } else { $peOffset + 24 + 208 }
            $clrRva = [BitConverter]::ToUInt32($bytes, $clrDirOffset)
            $clrSize = [BitConverter]::ToUInt32($bytes, $clrDirOffset + 4)
            $hasClr = ($clrRva -ne 0) -or ($clrSize -ne 0)

            Write-Host "PE check: Machine=0x$($machine.ToString('X4')) ($ExpectedArch), HasCLR=$hasClr, Size=$($bytes.Length) bytes"
            if ($ExpectNativeAot -and $hasClr) {
                $failures.Add('HAWindows.exe contains a CLR header (HasCLR=True); expected a Native AOT binary.')
            }

            # Scan HAWindows.exe for leaked user-profile or local workspace paths
            $ascii = [System.Text.Encoding]::ASCII.GetString($bytes)
            $leaks = [regex]::Matches($ascii, '(?i)[A-Z]:\\(?:Users|source)\\[^\x00-\x1F"''<>|]{3,80}') |
                ForEach-Object { $_.Value } |
                Sort-Object -Unique |
                Select-Object -First 5
            if ($leaks) {
                $failures.Add("Leaked local paths found in HAWindows.exe: $($leaks -join '; ')")
            }
        }
    }

    # 3. Verify loose Assets\trayicon.ico and DSC v3 resource manifests are present inside MSIX
    $icoEntry = $zip.Entries | Where-Object { $_.FullName -ieq 'Assets/trayicon.ico' -or $_.FullName -ieq 'Assets\trayicon.ico' } | Select-Object -First 1
    if (-not $icoEntry) {
        $failures.Add('Assets/trayicon.ico missing from MSIX package.')
    }

    foreach ($dscManifest in @('shmuelie.hawindows.settings.dsc.resource.json', 'shmuelie.hawindows.sensor.dsc.resource.json')) {
        $entry = $zip.Entries | Where-Object { $_.FullName -ieq $dscManifest } | Select-Object -First 1
        if (-not $entry) {
            $failures.Add("$dscManifest missing from MSIX package root.")
        }
    }
} finally {
    $zip.Dispose()
}

# 4. Optional PDB path-leak check (user-profile paths or unmapped local .cs source paths)
if ($PdbPath -and (Test-Path -LiteralPath $PdbPath)) {
    $pdbBytes = [System.IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $PdbPath).Path)
    $pdbText = [System.Text.Encoding]::ASCII.GetString($pdbBytes)
    $pdbUserLeaks = [regex]::Matches($pdbText, '(?i)[A-Z]:\\Users\\[^\x00-\x1F"''<>|]{3,80}') |
        ForEach-Object { $_.Value } |
        Sort-Object -Unique |
        Select-Object -First 5
    if ($pdbUserLeaks) {
        $failures.Add("Leaked user-profile paths found in PDB ($PdbPath): $($pdbUserLeaks -join '; ')")
    }

    $pdbSourceLeaks = [regex]::Matches($pdbText, '(?i)[A-Z]:\\source\\[^\x00-\x1F"''<>|]{3,120}\.cs') |
        ForEach-Object { $_.Value } |
        Sort-Object -Unique |
        Select-Object -First 5
    if ($pdbSourceLeaks) {
        $failures.Add("Leaked unmapped local .cs source paths found in PDB ($PdbPath): $($pdbSourceLeaks -join '; ')")
    }
}

if ($failures.Count -gt 0) {
    foreach ($f in $failures) {
        Write-Error $f
    }
    exit 1
}

Write-Host "MSIX verification passed: $resolvedMsix"
