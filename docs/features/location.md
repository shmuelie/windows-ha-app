---
title: Location Tracking
description: Configure optional Windows Geolocation GPS tracking and Home Wi-Fi SSID switching in HA Windows.
---

# Location Tracking

Location tracking is **disabled by default**. When enabled, HA Windows uses the Windows Geolocation API (`Windows.Devices.Geolocation.Geolocator`) to send periodic coordinates to Home Assistant via the `update_location` webhook, creating a `device_tracker` entity suitable for zone-based automations.

## Enabling Location Tracking

1. Open **Windows Settings → Privacy & security → Location** and ensure **Location services** and **Let apps access your location** are enabled.
2. Open HA Windows and navigate to **Settings → Location**.
3. Toggle **Enable Location Tracking** on.
4. Use **Send Location Now** to verify an immediate location update appears in Home Assistant.

<figure class="app-screenshot">
  <a href="../../store/screenshots/08-settings-location-notifications.png">
    <img src="../../store/screenshots/08-settings-location-notifications.png" alt="Configure sensor update intervals, opt-in GPS tracking with Home Wi-Fi detection, push notifications, and About links." width="1920" height="1080" loading="lazy">
  </a>
  <figcaption>Configure sensor update intervals, opt-in GPS tracking with Home Wi-Fi detection, push notifications, and About links.</figcaption>
</figure>

## Data Reported

Each `update_location` webhook payload includes:

- Latitude and longitude (`gps`)
- Horizontal accuracy in meters (`gps_accuracy`)
- Altitude, speed, and course/heading when provided by the Windows location provider

## Home Wi-Fi SSID

In **Settings → Location**, you can optionally configure **Home WiFi SSID** to identify your home wireless network for local vs. remote URL switching when combined with Home Assistant Cloud or a remote UI URL.

## Privacy

Location coordinates are sent exclusively to your configured Home Assistant server and are never shared with the developer or any third party. See the [Privacy Policy](../privacy.md) for full details.
