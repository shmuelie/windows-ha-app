[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$Version,

    [Parameter(Mandatory)]
    [string]$X64MsixPath,

    [Parameter(Mandatory)]
    [string]$Arm64MsixPath,

    [Parameter(Mandatory)]
    [string]$X64PdbPath,

    [Parameter(Mandatory)]
    [string]$Arm64PdbPath,

    [Parameter(Mandatory)]
    [string]$OutputDir
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Find-MakeAppx {
    $cmd = Get-Command makeappx.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $sdkBin = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.*\x64\makeappx.exe' -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending |
        Select-Object -First 1
    if ($sdkBin) { return $sdkBin.FullName }
    throw 'makeappx.exe was not found on PATH or under Windows Kits 10.'
}

function New-AppxSymFromPdb {
    param(
        [Parameter(Mandatory)][string]$PdbPath,
        [Parameter(Mandatory)][string]$AppxSymPath
    )

    if (-not (Test-Path -LiteralPath $PdbPath)) {
        throw "Publish PDB not found: $PdbPath"
    }
    $resolvedPdb = (Resolve-Path -LiteralPath $PdbPath).Path
    if (Test-Path -LiteralPath $AppxSymPath) {
        Remove-Item -LiteralPath $AppxSymPath -Force
    }

    $fs = [System.IO.File]::Create($AppxSymPath)
    $zip = New-Object System.IO.Compression.ZipArchive($fs, [System.IO.Compression.ZipArchiveMode]::Create, $false)
    try {
        $entryName = Split-Path -Path $resolvedPdb -Leaf
        $entry = $zip.CreateEntry($entryName, [System.IO.Compression.CompressionLevel]::Optimal)
        $src = [System.IO.File]::OpenRead($resolvedPdb)
        $dst = $entry.Open()
        try {
            $src.CopyTo($dst)
        } finally {
            $dst.Dispose()
            $src.Dispose()
        }
    } finally {
        $zip.Dispose()
        $fs.Dispose()
    }
}

$makeAppx = Find-MakeAppx
$x64Msix = (Resolve-Path -LiteralPath $X64MsixPath).Path
$arm64Msix = (Resolve-Path -LiteralPath $Arm64MsixPath).Path
$x64Pdb = (Resolve-Path -LiteralPath $X64PdbPath).Path
$arm64Pdb = (Resolve-Path -LiteralPath $Arm64PdbPath).Path

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
$outFull = (Resolve-Path -LiteralPath $OutputDir).Path

$stageDir = Join-Path ([System.IO.Path]::GetTempPath()) ("ha-msixupload-" + [Guid]::NewGuid().ToString('N'))
$bundleInputDir = Join-Path $stageDir 'bundle-in'
New-Item -ItemType Directory -Path $bundleInputDir -Force | Out-Null

try {
    $x64Name = "HAWindows_${Version}.0_x64.msix"
    $arm64Name = "HAWindows_${Version}.0_arm64.msix"
    Copy-Item -LiteralPath $x64Msix -Destination (Join-Path $bundleInputDir $x64Name) -Force
    Copy-Item -LiteralPath $arm64Msix -Destination (Join-Path $bundleInputDir $arm64Name) -Force

    # 1. Create dual-arch .msixbundle
    $bundlePath = Join-Path $outFull "HAWindows_${Version}.0_x64_arm64.msixbundle"
    if (Test-Path -LiteralPath $bundlePath) { Remove-Item -LiteralPath $bundlePath -Force }
    & $makeAppx bundle /d "$bundleInputDir" /p "$bundlePath" /bv "${Version}.0" /o
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $bundlePath)) {
        throw "makeappx bundle failed with exit code $LASTEXITCODE"
    }

    # 2. Pack real Native AOT publish PDBs into per-arch .appxsym files
    $x64SymPath = Join-Path $stageDir "HAWindows_${Version}.0_x64.appxsym"
    $arm64SymPath = Join-Path $stageDir "HAWindows_${Version}.0_arm64.appxsym"
    New-AppxSymFromPdb -PdbPath $x64Pdb -AppxSymPath $x64SymPath
    New-AppxSymFromPdb -PdbPath $arm64Pdb -AppxSymPath $arm64SymPath

    # 3. Assemble Partner Center .msixupload (contains .msixbundle + both .appxsym archives)
    $uploadPath = Join-Path $outFull "HAWindows_${Version}.0_x64_arm64.msixupload"
    if (Test-Path -LiteralPath $uploadPath) { Remove-Item -LiteralPath $uploadPath -Force }

    $fs = [System.IO.File]::Create($uploadPath)
    $zip = New-Object System.IO.Compression.ZipArchive($fs, [System.IO.Compression.ZipArchiveMode]::Create, $false)
    try {
        foreach ($item in @($bundlePath, $x64SymPath, $arm64SymPath)) {
            $leaf = Split-Path -Path $item -Leaf
            # Partner Center expects .msixbundle and .appxsym stored inside .msixupload
            $entry = $zip.CreateEntry($leaf, [System.IO.Compression.CompressionLevel]::NoCompression)
            $src = [System.IO.File]::OpenRead($item)
            $dst = $entry.Open()
            try {
                $src.CopyTo($dst)
            } finally {
                $dst.Dispose()
                $src.Dispose()
            }
        }
    } finally {
        $zip.Dispose()
        $fs.Dispose()
    }

    # Verify assembled .msixupload contains exactly 1 .msixbundle and 2 .appxsym entries
    $verifyZip = [System.IO.Compression.ZipFile]::OpenRead($uploadPath)
    try {
        $bundleEntries = @($verifyZip.Entries | Where-Object { $_.FullName -like '*.msixbundle' })
        $symEntries = @($verifyZip.Entries | Where-Object { $_.FullName -like '*.appxsym' })
        if ($bundleEntries.Count -ne 1 -or $symEntries.Count -ne 2 -or $verifyZip.Entries.Count -ne 3) {
            throw "Unexpected .msixupload contents: expected 1 .msixbundle + 2 .appxsym (total 3), got bundle=$($bundleEntries.Count), appxsym=$($symEntries.Count), total=$($verifyZip.Entries.Count)."
        }
    } finally {
        $verifyZip.Dispose()
    }

    # Also copy standalone per-arch .msix into OutputDir for GitHub Release convenience
    Copy-Item -LiteralPath $x64Msix -Destination (Join-Path $outFull $x64Name) -Force
    Copy-Item -LiteralPath $arm64Msix -Destination (Join-Path $outFull $arm64Name) -Force

    Write-Host "Created Store bundle: $bundlePath"
    Write-Host "Created Store upload: $uploadPath"

    [pscustomobject]@{
        MsixBundlePath = $bundlePath
        MsixUploadPath = $uploadPath
        X64MsixPath    = (Join-Path $outFull $x64Name)
        Arm64MsixPath  = (Join-Path $outFull $arm64Name)
    }
} finally {
    if (Test-Path -LiteralPath $stageDir) {
        Remove-Item -LiteralPath $stageDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
