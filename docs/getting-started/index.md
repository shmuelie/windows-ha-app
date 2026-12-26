---
title: Getting Started
description: System requirements and installation options for HA Windows on Windows 10 and Windows 11.
---

# Getting Started

HA Windows is distributed as an MSIX package targeting Windows 10 and Windows 11 on both `x64` and `arm64`.

## System Requirements

| Requirement | Details |
|-------------|---------|
| **Operating System** | Windows 10 version 2004 (build `19041`) or later, or Windows 11 |
| **Architecture** | `x64` (`win-x64`) or `ARM64` (`win-arm64`) |
| **WebView2 Runtime** | Microsoft Edge WebView2 Runtime (preinstalled on Windows 11 and modern Windows 10) |
| **Home Assistant** | Home Assistant instance with the built-in `mobile_app` integration enabled |

Self-contained Native AOT MSIX releases bundle the .NET and Windows App SDK runtimes—no separate runtime installation is required.

> [!NOTE]
> Framework-dependent development builds require the [.NET 11 Runtime](https://dotnet.microsoft.com/download/dotnet/11.0) and [Windows App SDK 1.8+ Runtime](https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads).

## Installing HA Windows

### Option 1: Install from the Microsoft Store (Recommended)

Install **Home Assistant App for Windows** directly from the Microsoft Store for automatic updates on Windows 10 and Windows 11 (`x64` and `arm64`):

<div class="store-badge-wrap">
  <ms-store-badge
    productid="9N36V4TCWQ7S"
    productname="Home Assistant App for Windows"
    window-mode="direct"
    theme="auto"
    size="large"
    language="en-us"
    animation="on">
  </ms-store-badge>
  <a class="btn btn-primary store-badge-fallback" href="https://apps.microsoft.com/detail/9N36V4TCWQ7S" target="_blank" rel="noopener noreferrer">
    Get Home Assistant App for Windows from Microsoft Store
  </a>
</div>

You can also open the [Microsoft Store listing directly](https://apps.microsoft.com/detail/9N36V4TCWQ7S).

### Option 2: Install a Packaged MSIX

1. Download the `.msix` package matching your CPU architecture (`x64` or `arm64`) from the project's GitHub Releases or CI artifacts.
2. If sideloading a self-signed test build, trust the signing certificate in the **Local Machine → Trusted People** certificate store (or enable Developer Mode in **Windows Settings → System → For developers**).
3. Double-click the `.msix` file (or run `Add-AppxPackage -Path .\HAWindows.msix` in PowerShell) to install.

### Option 3: Build from Source

See [Building & Testing](../development/index.md) for Visual Studio 2026 / MSBuild instructions.

## Next Step

Once installed, launch **HA Windows** from the Start menu or via the `hawindows.exe` app execution alias and follow [Connecting to Home Assistant](setup.md).
