---
title: Building & Testing
description: Build HA Windows with Visual Studio 2026 and MSBuild, run the HAWindows.Tests suite, and verify Native AOT MSIX packages.
---

# Building & Testing

## Prerequisites

- Windows 10 (`19041+`) or Windows 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- **Visual Studio 2026** (MSBuild `18.x`) with:
  - **.NET desktop development**
  - **Windows application development** (required for WinUI 3 / MSIX PRI generation)
  - **Desktop development with C++** (required for Release Native AOT builds)

> [!IMPORTANT]
> Visual Studio 2022 (MSBuild `17.x`) cannot load .NET 10 SDK projects, and `dotnet msbuild` cannot execute DesktopBridge / single-project MSIX packaging targets. Use Visual Studio 2026 MSBuild for MSIX builds.

## Building the App

From a Visual Studio 2026 Developer PowerShell:

```powershell
# Restore and build Debug MSIX layout (x64 or arm64)
msbuild src\HAWindows\HAWindows.csproj -p:Platform=x64 -p:Configuration=Debug -restore

# Or compile code with dotnet CLI (non-MSIX packaging)
dotnet restore HAWindows.slnx
dotnet build src\HAWindows\HAWindows.csproj -p:Platform=x64
```

## Running Tests

`tests/HAWindows.Tests` compiles shared source files directly (Models, Helpers, Sensors, and core Services) so tests run outside a packaged WinUI host without triggering the Windows App SDK module initializer.

```powershell
# Build and run all unit tests
msbuild tests\HAWindows.Tests\HAWindows.Tests.csproj -p:Platform=x64 -restore
dotnet test tests\HAWindows.Tests\HAWindows.Tests.csproj -p:Platform=x64 --no-build

# Run a single test by filter
dotnet test tests\HAWindows.Tests\HAWindows.Tests.csproj -p:Platform=x64 --no-build --filter "FullyQualifiedName~TokenResponse_Deserializes"
```

## Building & Verifying a Release Native AOT MSIX

```powershell
msbuild src\HAWindows\HAWindows.csproj `
  -p:Platform=x64 `
  -p:Configuration=Release `
  -p:RuntimeIdentifier=win-x64 `
  -p:SelfContained=true `
  -p:WindowsAppSDKSelfContained=true `
  -p:ContinuousIntegrationBuild=true `
  -p:GenerateAppxPackageOnBuild=true `
  -p:AppxBundle=Never `
  -p:AppxPackageSigningEnabled=false `
  -p:UapAppxPackageBuildMode=SideloadOnly

# Verify Native AOT PE (HasCLR=False), architecture, self-contained manifest, loose assets, and zero leaked local paths
$msix = Get-ChildItem src\HAWindows\AppPackages -Filter *.msix -Recurse | Select-Object -First 1
& scripts\Verify-Msix.ps1 -MsixPath $msix.FullName -ExpectedArch x64 -ExpectNativeAot -ExpectSelfContained
```

## Building These Docs Locally

DocFX is pinned in `.config/dotnet-tools.json`:

```powershell
dotnet tool restore
dotnet docfx docs/docfx.json --warningsAsErrors
dotnet docfx docs/docfx.json --serve
```
