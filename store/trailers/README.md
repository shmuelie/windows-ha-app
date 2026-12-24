# Microsoft Store Product Trailers

Product trailers in this directory conform to the Partner Center Submission API media specification and are generated reproducibly by `scripts/New-StoreTrailers.ps1`.

## Inventory

| Trailer | Thumbnail | Captions | Description |
|---------|-----------|----------|-------------|
| `01-ha-windows-overview.mp4` | `01-ha-windows-overview-thumbnail.png` | `01-ha-windows-overview.en-US.vtt` | ~28-second walkthrough covering embedded dark/light dashboards, 24 Windows sensors, privacy filtering, WebSocket toast notifications, system tray mode, settings, and OAuth2 setup. |

## Partner Center Encoding Profile

- **Prerequisite**: `store/assets/super-hero-1920x1080.png` (`PromotionalArt16x9`) is present in `store/listing.json`.
- **Video**: `1920x1080` progressive H.264 (`avc1`) High Profile Level 4.1, `yuv420p`, 30 fps, closed GOP 15, 2 consecutive B-frames without B-pyramid, CABAC.
- **Audio**: AAC-LC stereo, 48 kHz, 384 kbps (silent stereo track).
- **Container**: `.mp4` with Fast Start (`moov` strictly before `mdat`) and no edit lists (`-use_editlist 0`).
- **Companions**: Distinct `1920x1080` PNG thumbnail and `WEBVTT` closed captions.

## Regenerating

```powershell
.\scripts\New-StoreTrailers.ps1
.\scripts\Test-StoreListing.ps1
```
