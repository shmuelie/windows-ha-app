---
title: Localization & High Contrast Guide
description: How to localize HA Windows into additional languages and verify Windows High Contrast accessibility.
---

# Localization & High Contrast Guide

## Localization Architecture

HA Windows uses standard Windows App SDK `.resw` string tables compiled into `resources.pri` during MSIX packaging:

- Base English strings live in `src/HAWindows/Strings/en-US/Resources.resw`.
- `src/HAWindows/Package.appxmanifest` declares `<Resource Language="x-generate"/>`, so MSBuild automatically includes every locale folder under `src/HAWindows/Strings/<bcp47>/` in the MSIX PRI index.
- XAML elements reference localized properties via `x:Uid`, and code-behind resolves localized strings via `ResourceStrings.Get(key, fallback)` (`src/HAWindows/Platform/ResourceStrings.cs`).

### Adding a New Locale

1. Copy `src/HAWindows/Strings/en-US/Resources.resw` to `src/HAWindows/Strings/<bcp47>/Resources.resw` (for example, `de-DE`, `es-ES`, `fr-FR`, or `he-IL`).
2. Translate the `<value>` entries while keeping every `<data name="...">` key identical to `en-US`.
3. For right-to-left (RTL) locales such as `he-IL` or `ar-SA`, verify layouts with `FlowDirection="RightToLeft"` in Windows Display Language settings.
4. Build and test:
   ```powershell
   msbuild src\HAWindows\HAWindows.csproj -p:Platform=x64 -p:Configuration=Debug -restore
   dotnet test tests\HAWindows.Tests\HAWindows.Tests.csproj -p:Platform=x64
   ```
   `LocalizationAndAccessibilityTests` automatically validates `.resw` XML integrity, duplicate/empty keys, and `x:Uid` coverage.

## Windows High Contrast Accessibility

HA Windows adapts automatically to all four Windows 11 Contrast Themes (**Aquatic**, **Desert**, **Dusk**, and **Night Sky**):

- All XAML views use adaptive WinUI 3 `ThemeResource` brushes (never hardcoded hex or `White`/`Black` foreground/background colors).
- `WindowTitleBarThemeHelper` (`src/HAWindows/Platform/WindowTitleBarThemeHelper.cs`) subscribes to `AccessibilitySettings.HighContrastChanged` and `UISettings.ColorValuesChanged` across `MainWindow`, `SettingsWindow`, and `AssistWindow`, resetting custom caption button colors to `null` whenever High Contrast is active so Windows paints contrast-guaranteed system colors.
