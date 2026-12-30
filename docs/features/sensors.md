---
title: Windows Device Sensors
description: Reference for all 24 Windows device, system, and privacy sensors reported by HA Windows to Home Assistant.
---

# Windows Device Sensors

HA Windows reports **24 diagnostic sensors** to Home Assistant through the `mobile_app` webhook API (`register_sensor` and `update_sensor_states`). Each sensor can be individually enabled or disabled on the **Sensors** page, and all enabled sensors update in a single batch on a configurable timer (default **60 seconds**, minimum **15 seconds**).

> [!TIP]
> If you disable a sensor entity inside Home Assistant, HA Windows detects `is_disabled: true` in the webhook response and syncs that disabled state locally. If a sensor is removed in Home Assistant (`not_registered`), HA Windows automatically re-registers it on the next update.

<div class="screenshot-grid">
  <figure class="app-screenshot">
    <a href="../../store/screenshots/03-sensors.png">
      <img src="../../store/screenshots/03-sensors.png" alt="Live readings and individual toggles for 24 Windows device, hardware, network, and audio sensors." width="1920" height="1080" loading="lazy">
    </a>
    <figcaption>Live readings and individual toggles for Windows device, hardware, network, and audio sensors.</figcaption>
  </figure>
  <figure class="app-screenshot">
    <a href="../../store/screenshots/04-sensors-privacy-filter.png">
      <img src="../../store/screenshots/04-sensors-privacy-filter.png" alt="Instant sensor search filtering for privacy and activity sensors including microphone and camera in-use status." width="1920" height="1080" loading="lazy">
    </a>
    <figcaption>Instant sensor search filtering for privacy and activity sensors including microphone and camera in-use status.</figcaption>
  </figure>
</div>

## Complete Sensor Reference

| Name | Unique ID | Type | Device Class | State Class | Unit | Icon |
|------|-----------|------|--------------|-------------|------|------|
| Battery Level | `battery_level` | `sensor` | `battery` | `measurement` | `%` | `mdi:battery` |
| Battery State | `battery_state` | `sensor` | — | — | — | `mdi:battery-charging` |
| Network Type | `network_type` | `sensor` | — | — | — | `mdi:network` |
| WiFi SSID | `wifi_ssid` | `sensor` | — | — | — | `mdi:wifi` |
| WiFi Signal Strength | `wifi_signal` | `sensor` | — | `measurement` | `%` | `mdi:wifi-strength-3` |
| Memory Usage | `memory_usage` | `sensor` | — | `measurement` | `%` | `mdi:memory` |
| Memory Available | `memory_available` | `sensor` | `data_size` | `measurement` | `GB` | `mdi:memory` |
| CPU Usage | `cpu_usage` | `sensor` | — | `measurement` | `%` | `mdi:cpu-64-bit` |
| Storage Free | `storage_free` | `sensor` | `data_size` | `measurement` | `GB` | `mdi:harddisk` |
| Storage Used | `storage_used_percent` | `sensor` | — | `measurement` | `%` | `mdi:harddisk` |
| Display Count | `display_count` | `sensor` | — | `measurement` | — | `mdi:monitor` |
| Primary Display Resolution | `primary_display_resolution` | `sensor` | — | — | — | `mdi:monitor-screenshot` |
| Display Brightness | `display_brightness` | `sensor` | — | `measurement` | `%` | `mdi:brightness-percent` |
| Night Light | `night_light` | `binary_sensor` | — | — | — | `mdi:weather-night` |
| Display HDR | `display_hdr` | `binary_sensor` | — | — | — | `mdi:hdr` |
| Dynamic Lighting Devices | `dynamic_lighting_devices` | `sensor` | — | `measurement` | — | `mdi:led-strip-variant` |
| Bluetooth | `bluetooth_state` | `binary_sensor` | `connectivity` | — | — | `mdi:bluetooth` |
| Audio Output | `audio_output` | `sensor` | — | — | — | `mdi:speaker` |
| Audio Volume | `audio_volume` | `sensor` | — | `measurement` | `%` | `mdi:volume-high` |
| Media Session | `media_session` | `sensor` | — | — | — | `mdi:play-circle` |
| Active Window | `active_window` | `sensor` | — | — | — | `mdi:application` |
| Screen State | `screen_state` | `sensor` | — | — | — | `mdi:monitor` |
| Human Presence | `human_presence` | `binary_sensor` | `occupancy` | — | — | `mdi:account-eye` |
| Ambient Light | `ambient_light` | `sensor` | `illuminance` | `measurement` | `lx` | `mdi:brightness-6` |
| Power Source | `power_source` | `sensor` | — | — | — | `mdi:power-plug` |
| Power Plan | `power_plan` | `sensor` | — | — | — | `mdi:lightning-bolt-circle` |
| Energy Saver | `energy_saver` | `binary_sensor` | — | — | — | `mdi:leaf` |
| Pending Reboot | `pending_reboot` | `binary_sensor` | `update` | — | — | `mdi:restart-alert` |
| System Uptime | `uptime` | `sensor` | `duration` | `total_increasing` | `h` | `mdi:timer-outline` |
| Process Count | `process_count` | `sensor` | — | `measurement` | — | `mdi:application-cog` |
| Current User | `current_user` | `sensor` | — | — | — | `mdi:account` |
| Microphone In Use | `microphone_in_use` | `binary_sensor` | — | — | — | `mdi:microphone` |
| Camera In Use | `camera_in_use` | `binary_sensor` | — | — | — | `mdi:camera` |
| System Theme | `system_theme` | `sensor` | — | — | — | `mdi:theme-light-dark` |

All 24 sensors are registered with `entity_category: diagnostic`.

## Sensor Groups & Attributes

- **Battery (`battery_level`, `battery_state`)**: Uses `Windows.Devices.Power.Battery` and `Windows.System.Power.PowerManager` to report percentage, charging state, charge rate, and energy saver status.
- **Network (`network_type`, `wifi_ssid`, `wifi_signal`)**: Uses `Windows.Networking.Connectivity.NetworkInformation` to report connection type, SSID, signal strength, and IP address.
- **Compute & Storage (`cpu_usage`, `memory_usage`, `memory_available`, `storage_free`, `storage_used_percent`)**: Reports CPU load and processor metadata (PerformanceCounter + Windows Registry), physical RAM breakdown (`GlobalMemoryStatusEx`), and fixed-drive capacity (`DriveInfo`).
- **Peripherals (`display_count`, `primary_display_resolution`, `bluetooth_state`, `audio_output`, `audio_volume`, `media_session`)**: Reports monitor count, resolution, and refresh rate; Bluetooth radio state; default audio output device name; endpoint volume via COM `IAudioEndpointVolume`; and Windows GSMTC media session state (`playing`/`paused`/`stopped`/`idle`) with rich attributes (`title`, `artist`, `album`, `source_app_id`, `playback_type`, `shuffle`, `repeat_mode`, `playback_rate`, `position_seconds`, `duration_seconds`, `sessions_count`, `available_sessions`, and `supported_controls`).
- **Activity & Privacy (`active_window`, `screen_state`, `microphone_in_use`, `camera_in_use`)**: Reports foreground app name and window title, unlocked/locked desktop state, and Windows `ConsentStore` microphone/camera usage state. HA Windows never records audio, camera frames, or screenshots.
- **System & Theme (`power_source`, `uptime`, `process_count`, `current_user`, `system_theme`)**: Reports AC/battery source, uptime hours and last boot time, running process count, current Windows user, and Windows light/dark/transparency settings.

## On-Demand Refresh

- Click **Update All Now** on the **Sensors** page, or
- Trigger a remote refresh from Home Assistant by sending the [`command_update_sensors`](notifications.md#device-commands) push notification command.
