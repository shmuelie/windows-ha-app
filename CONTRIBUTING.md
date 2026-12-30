# Contributing to HA Windows

Thank you for your interest in contributing to HA Windows!

## Prerequisites

- Windows 10 (19041+) or Windows 11
- [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0)
- **Visual Studio 2026** (MSBuild 18.x) with the **.NET desktop development** and **Windows application development** workloads (required for WinUI 3 / MSIX PRI packaging; VS 2022 cannot load .NET 11 projects)
- Desktop development with C++ workload (required for Release Native AOT builds)

## Getting Started

1. Fork and clone the repository.
2. Open `HAWindows.slnx` in Visual Studio 2026 (select `x64` or `arm64`, not `AnyCPU`), or build from a Visual Studio Developer PowerShell:
   ```powershell
   msbuild src\HAWindows\HAWindows.csproj -p:Platform=x64 -p:Configuration=Debug -restore
   ```
3. Run the unit test suite:
   ```powershell
   msbuild tests\HAWindows.Tests\HAWindows.Tests.csproj -p:Platform=x64 -restore
   dotnet test tests\HAWindows.Tests\HAWindows.Tests.csproj -p:Platform=x64 --no-build
   ```

## Guidelines

- **Native AOT & Trimming:** Register any new JSON DTOs in `src/HAWindows/Helpers/AppJsonContext.cs`, avoid reflection-based APIs (`System.Management` / WMI, reflection JSON, `[ComImport]`), and ensure warnings stay at zero (`TreatWarningsAsErrors` is enabled).
- **Adding a New Sensor:**
  1. Create a class in `src/HAWindows/Sensors/` implementing `ISensor`.
  2. Register it in `SensorManager`'s constructor (`src/HAWindows/Services/SensorManager.cs`).
  3. Add its default enabled state in `AppSettings.CreateDefaultEnabledSensors()` (`src/HAWindows/Models/AppSettings.cs`).
  4. Add unit tests under `tests/HAWindows.Tests/`.
- **Pull Requests:** Keep PRs focused, include unit tests for new behavior or bug fixes, and verify CI builds pass on both `x64` and `arm64`.
- **Changelog:** Update `CHANGELOG.md` under `## [Unreleased]` in the same PR for any user-facing feature, bug fix, or notable internal change using Keep a Changelog subsections (`Added`, `Changed`, `Deprecated`, `Removed`, `Fixed`, `Security`). Append `<!-- internal -->` to internal-only items (refactors, CI, or developer docs) so `scripts/New-StoreReleaseNotes.ps1` omits them from Microsoft Store release notes.
- **Security Issues:** Please report security vulnerabilities privately as described in [SECURITY.md](SECURITY.md).
