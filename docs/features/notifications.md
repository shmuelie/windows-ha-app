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

HA Windows supports silent remote commands sent via `message`:

| Command | Behavior |
|---------|----------|
| `command_screen_on` | Signals Windows to keep the display and system awake (`SetThreadExecutionState`) |
| `command_audio_mute` | Mutes, unmutes, or toggles default audio output (`data.command`: `true`/`false`/`toggle`) |
| `command_brightness` | Sets primary display brightness (`0`–`100%`) via `data.brightness` or `data.command` (alias: `command_screen_brightness_level`) |
| `command_app_lock` | Locks the Windows workstation (`LockWorkStation`) |
| `command_update_sensors` | Immediately refreshes and pushes all enabled sensor states |
| `command_display_off` | Turns displays off (`SC_MONITORPOWER`; **opt-in** under *Power & Display Off Commands*) |
| `command_sleep` / `command_hibernate` | Suspends or hibernates Windows (**opt-in** under *Power & Display Off Commands*) |
| `command_shutdown` / `command_restart` | Initiates shutdown or restart with optional `data.command` delay in seconds (`0`–`300`, default `10`; **opt-in**) |
| `command_launch_app` | Launches an executable strictly matching the user's configured allowlist (`data.command`: alias or exact path; **opt-in**) |
| `command_dynamic_lighting` | Controls Windows 11 Dynamic Lighting (HID LampArray) peripherals (`data.color`, `data.effect`: `solid`/`flash`/`off`/`restore`, `data.brightness`, `data.duration_ms`; **opt-in**) |

```yaml
action: notify.mobile_app_my_pc
data:
  message: command_update_sensors
```
