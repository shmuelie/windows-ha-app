# Microsoft Store Listing Source of Truth

This directory holds all source-controlled Partner Center metadata, artwork, screenshots, trailers, privacy policy text, and plain-text release notes for **Home Assistant App for Windows** (`9N36V4TCWQ7S` / `56889Shmuelie.HomeAssistantAppforWindows`).

## Inventory

| Path | Purpose |
|------|---------|
| `listing.json` | Canonical multi-locale Partner Center metadata (`product`, `properties`, `notesForCertification`, `listings.en-US`). |
| `listing.schema.json` | Closed Draft 2020-12 JSON Schema enforcing Partner Center field structure and exact API `imageType` enums. |
| `privacy-policy.txt` | Plain-text mirror kept in parity with `PRIVACY.md` (included by `docs/privacy.md`). |
| `release-notes/vX.Y.Z.txt` | Plain-text release notes (<= 1,500 chars) shared verbatim between Partner Center "What's new" and GitHub Releases. |
| `assets/` | 7 Partner Center artwork PNGs with canonical dimension-suffixed kebab-case filenames. |
| `screenshots/` | Clean, authentic `1920x1080` WinUI 3 desktop screenshots (up to Partner Center's 10-image maximum). |
| `trailers/` | Partner Center compliant H.264/AAC-LC Fast Start `.mp4` trailers, distinct `1920x1080` `.png` thumbnails, and WebVTT `.vtt` captions. |

## Scripts

```powershell
# Regenerate MSIX icons + all 7 Store artwork PNGs from assets/icon.svg & assets/icon-wide.svg
.\scripts\New-StoreAssets.ps1 -Scope All

# Regenerate clean 1920x1080 WinUI 3 screenshots
.\scripts\New-StoreScreenshots.ps1

# Re-encode Partner Center compliant MP4 trailer, thumbnail, and WebVTT captions (requires ffmpeg)
.\scripts\New-StoreTrailers.ps1

# Draft store/release-notes/vX.Y.Z.txt from CHANGELOG.md
.\scripts\New-StoreReleaseNotes.ps1 -Version 1.0.0

# Run offline validation and self-tests (works on both PowerShell 7 and Windows PowerShell 5.1)
.\scripts\Test-StoreListing.ps1
.\scripts\Test-StoreListing.ps1 -SelfTest
.\scripts\New-StoreReleaseNotes.ps1 -SelfTest

# Build a full or delta Store submission bundle (*_store-listing.zip)
.\scripts\Build-StoreSubmissionBundle.ps1 -Version 1.0.0 -OutputDir artifacts -Full -NoSaveState
.\scripts\Build-StoreSubmissionBundle.ps1 -SelfTest

# Run Partner Center Submission API client offline tests
node --test scripts\Ci\Submit-MicrosoftStore.test.mjs
```

## Notes

- **Release notes convention**: `listing.json` intentionally omits a hardcoded `releaseNotesPath`. Tooling resolves `store/release-notes/v<Version>.txt` automatically (with `-ReleaseNotesPath` available for overrides).
- **`PhoneProductId`**: `product.phonePublisherId` matches `Identity Publisher` (`B6D01DFD-4799-4299-9BB8-DC2EB384E18C`). Once the Partner Center `PhoneProductId` GUID for `9N36V4TCWQ7S` is added to `src/HAWindows/Package.appxmanifest` (`<mp:PhoneIdentity>`) and `store/listing.json` (`product.phoneProductId`), `Test-StoreListing.ps1` and `Verify-Msix.ps1` automatically enforce full non-zero GUID parity.
