## Summary
<!-- Briefly describe what this PR changes and why. -->

## Linked Issue
<!-- e.g. Closes #123 -->

## Changelog
- [ ] Updated `CHANGELOG.md` under `## [Unreleased]` (`Added`, `Changed`, `Deprecated`, `Removed`, `Fixed`, or `Security`), appending `<!-- internal -->` for internal-only changes (or explain below why no entry is needed)

## Testing
- [ ] `msbuild src\HAWindows\HAWindows.csproj -p:Platform=x64 -p:Configuration=Debug -restore` passes with zero warnings
- [ ] `dotnet test tests\HAWindows.Tests\HAWindows.Tests.csproj -p:Platform=x64` passes
- [ ] Verified Native AOT / MSIX impact (JSON DTOs registered in `AppJsonContext`, no reflection regressions)
