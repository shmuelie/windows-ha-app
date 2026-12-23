## Summary
<!-- Briefly describe what this PR changes and why. -->

## Linked Issue
<!-- e.g. Closes #123 -->

## Testing
- [ ] `msbuild src\HAWindows\HAWindows.csproj -p:Platform=x64 -p:Configuration=Debug -restore` passes with zero warnings
- [ ] `dotnet test tests\HAWindows.Tests\HAWindows.Tests.csproj -p:Platform=x64` passes
- [ ] Verified Native AOT / MSIX impact (JSON DTOs registered in `AppJsonContext`, no reflection regressions)
