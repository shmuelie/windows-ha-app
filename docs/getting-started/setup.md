---
title: Connecting to Home Assistant
description: Authenticate HA Windows with your Home Assistant server using OAuth2 and register your Windows PC as a mobile_app device.
---

# Connecting to Home Assistant

On first launch, HA Windows opens the setup wizard to connect and register your PC with Home Assistant.

<figure class="app-screenshot">
  <a href="../../store/screenshots/09-setup-connect.png">
    <img src="../../store/screenshots/09-setup-connect.png" alt="Guided Setup page for connecting to a local or remote Home Assistant server using OAuth2." width="1920" height="1080" loading="lazy">
  </a>
  <figcaption>Guided Setup page for connecting to a local or remote Home Assistant server using OAuth2.</figcaption>
</figure>

## Step-by-Step Setup

1. **Enter your Server URL**
   - Provide the full URL of your Home Assistant server (for example, `http://homeassistant.local:8123` or `https://ha.example.com`).
   - HA Windows validates reachability via `GET /auth/providers` before starting sign-in.
2. **Sign In with OAuth2**
   - An embedded WebView2 window opens your server's `/auth/authorize` screen using client ID `https://github.com/shmuelie/windows-ha-app`.
   - Sign in with your Home Assistant account (including multi-factor authentication if enabled).
   - HA Windows intercepts the OAuth2 redirect and exchanges the authorization code at `POST /auth/token` for access and refresh tokens.
3. **Automatic Device Registration**
   - HA Windows calls `POST /api/mobile_app/registrations` with your PC's device ID, computer name, Windows OS version, and hardware manufacturer/model.
   - Home Assistant returns a `webhook_id` (and optional `cloudhook_url` and `remote_ui_url`).
4. **Start Using Your Dashboard & Sensors**
   - The app navigates to your Home Assistant dashboard, registers enabled sensors via `register_sensor`, starts periodic sensor updates (default every 60 seconds), and connects the WebSocket push notification channel.

## Credential Security

OAuth2 tokens (`AccessToken`, `RefreshToken`) and webhook credentials (`WebhookId`, `WebhookSecret`) are encrypted at rest using Windows DPAPI (`CurrentUser` scope) and stored locally in `%LocalAppData%\HAWindows\settings.json`. Token refresh automatically uses a 30-second expiry safety buffer.

## Automatic Webhook URL Fallback

Whenever HA Windows sends sensor updates, location data, or service calls, `WebhookService` tries endpoints in priority order:

1. Cached last-successful URL
2. `cloudhook_url` (Home Assistant Cloud / Nabu Casa, when configured)
3. `remote_ui_url` (when configured)
4. Local `ServerUrl`

If Home Assistant returns **HTTP 410 Gone** (for example, if you deleted the device from Home Assistant's Mobile App integration), HA Windows clears the stale registration and automatically re-registers or returns to setup.

## Disconnecting

To unlink your PC, open **Settings → Connection → Disconnect and Reset**. HA Windows revokes your refresh token at `/auth/revoke`, stops background services, and clears locally stored server URLs, tokens, and webhook identifiers.
