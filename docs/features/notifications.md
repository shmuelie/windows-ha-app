---
title: Push Notifications
description: Send real-time Windows toast notifications, actionable buttons, images, and remote commands from Home Assistant over WebSocket.
---

# Push Notifications

HA Windows receives push notifications directly from your Home Assistant instance via the `mobile_app/push_notification_channel` WebSocket subscription—no third-party cloud push service is required. Notifications render as native Windows toast notifications via the Windows App SDK (`AppNotificationBuilder`).

If the WebSocket disconnects, HA Windows automatically reconnects every **15 seconds**.

<figure class="app-screenshot">
  <a href="../../store/screenshots/05-notifications.png">
    <img src="../../store/screenshots/05-notifications.png" alt="Real-time actionable Windows toast notifications delivered directly over Home Assistant WebSocket." width="1920" height="1080" loading="lazy">
  </a>
  <figcaption>Real-time actionable Windows toast notifications delivered directly over Home Assistant WebSocket.</figcaption>
</figure>

## Basic Notification

Use your device's `notify.mobile_app_<device_name>` service in Home Assistant:

```yaml
action: notify.mobile_app_my_pc
data:
  title: Front Door
  message: Someone rang the doorbell.
```

## Actionable Buttons & URI Actions

Include `data.actions` to add interactive toast buttons:

```yaml
action: notify.mobile_app_my_pc
data:
  title: Garage Door
  message: The garage door has been open for 15 minutes.
  data:
    actions:
      - action: CLOSE_GARAGE
        title: Close Door
      - action: URI
        title: Open Cameras
        uri: /lovelace/cameras
```

- Clicking a standard action fires the `mobile_app_notification_action` event back to Home Assistant with `event_data.action` set to your action key.
- Clicking a `URI` action navigates inside the HA Windows dashboard for relative paths (starting with `/`) or launches your default browser for `http://` and `https://` URLs.

## Images, Grouping, Tagging & Click Actions

| Field (`data.*`) | Purpose |
|------------------|---------|
| `image` | Inline toast image—supports relative HA paths (`/api/camera_proxy/...`), authenticated same-origin HA URLs, and public HTTP/HTTPS URLs |
| `tag` | Replaces an existing toast with the same tag or targets it for clearing |
| `group` | Groups related notifications in Windows Notification Center |
| `url` or `clickAction` | Navigates the dashboard (relative `/...` path) or opens an external `http(s)://` URL when the toast is clicked |

Authenticated Home Assistant images are downloaded with your Bearer token and cached temporarily in `%TEMP%\HAWindows\notifications` (automatically pruned to at most 20 files and 24 hours).

## Clearing Notifications

Send `message: clear_notification` to remove existing Windows toasts (even when push notifications are muted in Settings):

```yaml
action: notify.mobile_app_my_pc
data:
  message: clear_notification
  data:
    tag: garage-alert
    group: security
```

- Supply `tag` and `group` to remove a specific tagged toast in a group.
- Supply only `tag` or only `group` to clear by tag or by group.
- Omit both to clear all HA Windows notifications.

## Device Commands

HA Windows supports silent remote commands sent via `message`. All remote commands require **Enable Remote Commands** (`RemoteCommandsEnabled`, enabled by default) in **Settings → Notifications & Remote Commands**, and higher-risk commands are gated behind separate opt-in tiers enforced by `RemoteCommandPolicy`:

- **Standard** — Allowed when **Enable Remote Commands** is enabled.
- **Power & Session (opt-in)** — Also requires **Power & Display Off Commands** (`PowerRemoteCommandsEnabled`, disabled by default).
- **App Launch (opt-in)** — Also requires **Allowlisted App Launch Commands** (`AppLaunchRemoteCommandsEnabled`, disabled by default) and an exact alias or executable path match in the configured allowlist.
- **Dynamic Lighting (opt-in)** — Also requires **Windows Dynamic Lighting** (`DynamicLightingEnabled`, disabled by default).
- **Media Playback & TTS (opt-in)** — Also requires **Allow Remote Media Playback & TTS** (`MediaPlaybackRemoteCommandsEnabled`, disabled by default) with strict `http://`, `https://`, or Home Assistant-relative `/...` URL validation.

| Command (`message`) | Policy Tier | Payload (`data.*`) & Behavior |
|---------------------|-------------|-------------------------------|
| `command_media` | Standard | Controls Windows media sessions via GSMTC (`data.media_command` or `data.command`: `play_pause`/`toggle`, `play`, `pause`, `stop`, `next`, `previous`, `fast_forward`, `rewind`, `seek`/`position`, `shuffle`, `repeat`, `playback_rate`; optional `data.media_package_name` or `data.source_app_id` app targeting) |
| `command_volume_level` | Standard | Sets default audio output volume (`data.command` or `data.volume_level`: `0`–`100` percentage or `0.0`–`1.0` fraction) |
| `command_audio_mute` | Standard | Mutes, unmutes, or toggles default audio output (`data.command`: `true`/`on`/`mute`/`1`, `false`/`off`/`unmute`/`0`, or `toggle`/omitted to toggle) |
| `command_brightness` | Standard | Sets primary display brightness `0`–`100%` (`data.brightness`, `data.brightness_level`, or `data.command`; alias: `command_screen_brightness_level`) |
| `command_webview` | Standard | Brings the window to the front and navigates to a relative HA dashboard path (`/...`) or launches an external `http(s)://` URL (`data.command`) |
| `command_screen_on` | Standard | Signals Windows to wake and keep the display and system active (`SetThreadExecutionState`) |
| `command_keep_screen_on` | Standard | Continuously keeps the display and system awake (`data.command`: `on`/`true` to enable, `off`/`false` to release) |
| `request_location_update` | Standard | Triggers an immediate one-shot Windows Geolocation update (`update_location` webhook) |
| `command_update_sensors` | Standard | Immediately refreshes and pushes all enabled sensor states |
| `command_app_lock` | Standard | Locks the Windows workstation (`LockWorkStation`) |
| `command_display_off` | Power & Session (opt-in) | Turns displays off (`SC_MONITORPOWER`) |
| `command_sleep` / `command_hibernate` | Power & Session (opt-in) | Suspends or hibernates Windows |
| `command_shutdown` / `command_restart` | Power & Session (opt-in) | Initiates shutdown or restart with optional `data.command` delay in seconds (`0`–`300`, default `10`) |
| `command_launch_app` | App Launch (opt-in) | Launches an executable strictly matching the configured allowlist (`data.command`: alias or exact path) |
| `command_dynamic_lighting` | Dynamic Lighting (opt-in) | Controls Windows 11 Dynamic Lighting (HID LampArray) peripherals (`data.color`, `data.effect`: `solid`/`flash`/`off`/`restore`, `data.brightness`, `data.duration_ms`) |
| `command_play_media` | Media Playback & TTS (opt-in) | Plays public `http(s)://` or authenticated Home Assistant (`/local/...`, `/api/tts_proxy/...`) audio directly on the Windows device even when minimized to tray (`data.media_url` / `data.url` / `data.command`, optional `volume`, `loop`, `title`, or control verbs `stop` / `pause` / `resume`) |
| `TTS` | Media Playback & TTS (opt-in) | Speaks a text announcement locally using Windows Speech Synthesis (`data.tts_text`, optional `volume`, `voice`, or `tts_url` for HA-hosted TTS audio) |

### Remote Command Examples

Control media playback (`play_pause`, `play`, `pause`, `stop`, `next`, `previous`):

```yaml
action: notify.mobile_app_my_pc
data:
  message: command_media
  data:
    media_command: play_pause
```

Set the Windows system volume to 35%:

```yaml
action: notify.mobile_app_my_pc
data:
  message: command_volume_level
  data:
    command: 35
```

Trigger an immediate sensor refresh:

```yaml
action: notify.mobile_app_my_pc
data:
  message: command_update_sensors
```

### Controlling Specific Media Apps (`command_media`)

Target a specific media app with `media_package_name` (or `source_app_id`, matching full AUMID, executable name, or app suffix) or omit it to control the active Windows media session:

```yaml
action: notify.mobile_app_my_pc
data:
  message: command_media
  data:
    media_command: seek
    media_package_name: Spotify
    position_seconds: 90
```

Supported extended fields in `data.*`:

- `media_package_name` / `source_app_id`: Optional app selector (for example, `Spotify`, `Spotify.exe`, `MSEdge`, or a full AUMID from `sensor.<device>_media_session`'s `available_sessions` attribute).
- `position` / `position_seconds` / `position_ms`: Target playback position for `seek` (seconds, or milliseconds with `position_ms`).
- `shuffle`: `true`, `false`, or `toggle`.
- `repeat` / `repeat_mode`: `none`, `track`, or `list`.
- `playback_rate` / `rate`: Playback speed multiplier (for example, `1.5`).

### Remote Media Playback & TTS Announcements

Enable **Allow Remote Media Playback & TTS** in **Settings → Notifications** to opt in. Only `http://`, `https://`, and Home Assistant-relative `/...` paths are accepted—local `file://` URIs and path traversal are rejected by `RemoteCommandPolicy`, and every allowed or blocked request is logged in **Notification History**.

Play an authenticated Home Assistant chime at 70% volume:

```yaml
action: notify.mobile_app_my_pc
data:
  message: command_play_media
  data:
    media_url: /local/sounds/doorbell.mp3
    volume: 70
    title: Front Door Chime
```

Speak a local Windows TTS announcement:

```yaml
action: notify.mobile_app_my_pc
data:
  message: TTS
  data:
    tts_text: The front door has been left open.
    volume: 80
```

Stop active playback:

```yaml
action: notify.mobile_app_my_pc
data:
  message: command_play_media
  data:
    command: stop
```

> [!NOTE]
> Because Home Assistant's built-in `mobile_app` integration does not create `media_player` entities natively, exposing HA Windows as a native `media_player` target (via an opt-in, disabled-by-default DLNA Digital Media Renderer) is documented in the [Media Player Target ADR](../development/media-player-target-adr.md).
