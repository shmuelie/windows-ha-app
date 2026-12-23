# Security Policy

## Reporting a Vulnerability

Please **do not** open a public GitHub issue for suspected security vulnerabilities.

Instead, report vulnerabilities privately using [GitHub Security Advisories](https://github.com/shmuelie/windows-ha-app/security/advisories/new) on `shmuelie/windows-ha-app`. Include:

- A clear description of the issue and potential impact
- Steps to reproduce or a proof-of-concept
- Affected version(s) and Windows architecture (`x64` / `arm64`)

You can expect an initial acknowledgment within 5 business days and coordinated disclosure once a fix is ready.

## Security Architecture & Trust Boundaries

### Credential Storage
- OAuth2 `AccessToken`, `RefreshToken`, `WebhookId`, and `WebhookSecret` are encrypted at rest with Windows DPAPI (`CryptProtectData`, `CurrentUser` scope, `CRYPTPROTECT_UI_FORBIDDEN`) via `SecretProtector` before writing to `%LocalAppData%\HAWindows\settings.json`.
- When installed as an MSIX package, `%LocalAppData%\HAWindows` is isolated inside the package's per-user virtualized `LocalCache\Local\HAWindows` container and removed on uninstall.
- Any process running as the same Windows user account has DPAPI `CurrentUser` decryption capability; protecting the Windows user session is outside the app's boundary.

### Authentication & WebView2 Bridge
- OAuth2 sign-in (`SetupPage`) generates a 256-bit cryptographically random `state` nonce verified with constant-time comparison (`CryptographicOperations.FixedTimeEquals`) on callback interception.
- The `window.externalApp` / `externalBus` JavaScript bridge in `DashboardPage` is strictly restricted to origins matching the user's configured `ServerUrl` and `RemoteUiUrl` (scheme, host, and port), verified both in the injected script and in C# (`IsTrustedHaOrigin`) before and after async token refreshes.
- Callback identifiers are validated against a strict JS identifier regex before invoking `ExecuteScriptAsync`.
- External links (`NewWindowRequested`) outside trusted Home Assistant origins are opened in the system default browser (`http`/`https` only) instead of inside the authenticated WebView2 context.

### Network Transport
- Connecting over **HTTPS** (e.g., via reverse proxy with TLS or Home Assistant Cloud / Nabu Casa) is strongly recommended.
- Plain `http://` URLs are permitted to support common local-network Home Assistant installations (such as `http://homeassistant.local:8123`), but traffic on untrusted networks is unencrypted unless HTTPS is configured.
- The app uses standard .NET `HttpClient` and `ClientWebSocket` TLS certificate validation and never bypasses certificate checks.

### Notification Commands
- Authenticated push messages from your Home Assistant instance can trigger specific built-in local commands (`command_screen_on`, `command_update_sensors`, `command_app_lock`). Ensure your Home Assistant instance and webhook access are properly secured.
