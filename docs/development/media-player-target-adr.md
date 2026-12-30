---
title: ADR — Exposing Windows Devices as Home Assistant media_player Targets
description: Architecture decision record evaluating protocols for exposing HA Windows as a Home Assistant media_player entity and selecting an opt-in DLNA Digital Media Renderer (DMR).
---

# ADR: Exposing Windows Devices as Home Assistant `media_player` Targets

- **Status**: Accepted for design; remote playback commands shipped in [#144](https://github.com/shmuelie/windows-ha-app/issues/144); opt-in DLNA DMR server tracked in [#154](https://github.com/shmuelie/windows-ha-app/issues/154)

## Context

Home Assistant's built-in `mobile_app` integration supports device registration, `sensor` / `binary_sensor` entities, `device_tracker` location updates, events, and `notify.mobile_app_<device>` push messages, but **does not natively support creating a `media_player` entity** over mobile app webhooks.

With `IMediaPlaybackService` in `HAWindows.Core` (`Windows.Media.Playback.MediaPlayer` + `Windows.Media.SpeechSynthesis.SpeechSynthesizer`), HA Windows can already play authenticated Home Assistant audio URLs, public HTTP/HTTPS streams, and local Windows TTS announcements via `command_play_media` and `TTS` remote commands even while minimized to the system tray.

However, users also want to target a Windows PC directly from:

- Home Assistant's **Media Browser**,
- `media_player.play_media` service calls, and
- Home Assistant **Assist announcements**

without installing a separate third-party daemon or a custom Home Assistant HACS integration.

## Options Evaluated

### Option A: Opt-In Local DLNA Digital Media Renderer (DMR) (Recommended)

Embed a lightweight, **disabled-by-default** UPnP/SSDP DLNA Digital Media Renderer inside `HAWindows.Core` backed by the same `IMediaPlaybackService`:

- Announces the device over SSDP (`urn:schemas-upnp-org:device:MediaRenderer:1`) on the local network.
- Serves minimal XML device/service descriptions and SOAP endpoints for `AVTransport:1` (`SetAVTransportURI`, `Play`, `Pause`, `Stop`, `GetTransportInfo`, `GetPositionInfo`) and `RenderingControl:1` (`GetVolume`, `SetVolume`, `GetMute`, `SetMute`).
- Home Assistant's **built-in `dlna_dmr` integration** discovers the PC automatically on the LAN and registers a native `media_player` entity with zero custom components required.

| Dimension | Assessment |
|---|---|
| **Home Assistant compatibility** | Native — works out of the box with Home Assistant Core's `dlna_dmr` integration and automatic SSDP discovery. |
| **Native AOT & AppContainer safety** | High — pure managed UDP multicast + `HttpListener` / socket HTTP server with static XML/SOAP formatting (no reflection or WCF). Works in desktop MSIX (`privateNetworkClientServer` is already declared). |
| **Security posture** | **Opt-in (disabled by default)**. Reuses `RemoteCommandPolicy.TryValidateMediaUrl` (`http`/`https` only, blocking `file://` and local paths) and clamps volume to `0.0`–`1.0`. |
| **Network & firewall UX** | Requires LAN reachability and a Windows Firewall allow rule for the listener port and UDP `1900` SSDP when enabled; must be clearly documented in Settings and docs. |

### Option B: Custom Home Assistant Integration or MQTT `media_player`

Require users to install a custom HACS integration or configure an MQTT broker with a custom `media_player` schema.

| Dimension | Assessment |
|---|---|
| **Setup friction** | High — breaks HA Windows' zero-custom-component onboarding model. |
| **Maintenance cost** | High — requires maintaining a separate Python Home Assistant integration alongside the Windows app. |

### Option C: Play Audio Only Inside WebView2

Attempt to play audio or announcements via JavaScript inside `DashboardPage`'s WebView2 instance.

| Dimension | Assessment |
|---|---|
| **Reliability** | Low — fails when the window is closed or WebView2 is unloaded in tray mode, and is blocked by Chromium autoplay policies. |

## Decision

1. **Immediate capability (`#144`)**: Ship `IMediaPlaybackService` (`MediaPlayer` + `SpeechSynthesizer`), opt-in `command_play_media` and `TTS` remote commands gated by `RemoteCommandPolicy` (`MediaPlaybackRemoteCommandsEnabled`, default `false`), strict `http`/`https`/HA-relative URL validation, and full `NotificationHistoryService` recording.
2. **Native `media_player` target (`#154`)**: Implement **Option A (Opt-in DLNA DMR)** as a follow-up backed by `IMediaPlaybackService`, adhering to these guardrails:
   - **Disabled by default** (`DlnaMediaRendererEnabled = false`) with an explicit opt-in toggle in Companion App Settings.
   - **Strict URL validation**: Reject any non-`http`/`https` URI received via `SetAVTransportURI`.
   - **Clean lifecycle**: Start only when opted in and tear down sockets/listeners deterministically inside `AppSessionCoordinator.ShutdownAsync()`.
   - **Clear documentation**: Document LAN-only scope and Windows Firewall considerations before users enable the toggle.
