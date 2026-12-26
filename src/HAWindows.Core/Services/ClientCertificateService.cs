using System.Net.Http;
using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Cryptography.X509Certificates;

namespace HAWindows.Services;

public sealed record ClientCertificateSummary(
    string Thumbprint,
    string Subject,
    string Issuer,
    DateTimeOffset NotAfter)
{
    public string DisplayName => string.IsNullOrEmpty(Thumbprint)
        ? Subject
        : $"{Subject} (expires {NotAfter.ToLocalTime():d})";
}

/// <summary>
/// Manages per-server mTLS client certificates from the Windows CurrentUser Personal store
/// while preserving strict Windows OS TLS root certificate validation.
/// </summary>
public static class ClientCertificateService
{
    public static string? NormalizeThumbprint(string? thumbprint)
    {
        if (string.IsNullOrWhiteSpace(thumbprint))
            return null;

        var chars = thumbprint.Where(char.IsLetterOrDigit).ToArray();
        return chars.Length > 0 ? new string(chars).ToUpperInvariant() : null;
    }

    public static IReadOnlyList<ClientCertificateSummary> ListAvailableClientCertificates()
    {
        var results = new List<ClientCertificateSummary>();
        try
        {
            using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
            store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            var now = DateTime.Now;
            foreach (var cert in store.Certificates)
            {
                if (!cert.HasPrivateKey || cert.NotAfter < now)
                    continue;

                var thumb = NormalizeThumbprint(cert.Thumbprint);
                if (string.IsNullOrEmpty(thumb))
                    continue;

                var name = cert.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
                if (string.IsNullOrWhiteSpace(name))
                    name = cert.Subject;

                var issuer = cert.GetNameInfo(X509NameType.SimpleName, forIssuer: true);
                results.Add(new ClientCertificateSummary(
                    thumb,
                    name,
                    string.IsNullOrWhiteSpace(issuer) ? cert.Issuer : issuer,
                    new DateTimeOffset(cert.NotAfter)));
            }
        }
        catch { }

        return results
            .OrderBy(c => c.Subject, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static X509Certificate2? FindByThumbprint(string? thumbprint)
    {
        var normalized = NormalizeThumbprint(thumbprint);
        if (string.IsNullOrEmpty(normalized))
            return null;

        try
        {
            using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
            store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            var matches = store.Certificates.Find(X509FindType.FindByThumbprint, normalized, validOnly: false);
            foreach (var cert in matches)
            {
                if (cert.HasPrivateKey)
                    return cert;
            }
        }
        catch { }
        return null;
    }

    /// <summary>
    /// Creates an HttpMessageHandler that dynamically supplies the active server's configured mTLS client
    /// certificate while keeping strict Windows OS server certificate validation.
    /// </summary>
    public static SocketsHttpHandler CreateHttpMessageHandler(SettingsService settings)
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };

        handler.SslOptions = new SslClientAuthenticationOptions
        {
            LocalCertificateSelectionCallback = (_, _, _, _, _) =>
            {
                var thumb = settings.Data.ClientCertificateThumbprint;
                return FindByThumbprint(thumb)!;
            },
        };

        return handler;
    }

    /// <summary>
    /// Attaches the active server's configured mTLS client certificate (if any) to a ClientWebSocket.
    /// </summary>
    public static void ConfigureWebSocket(ClientWebSocket ws, SettingsService settings)
    {
        var cert = FindByThumbprint(settings.Data.ClientCertificateThumbprint);
        if (cert != null)
        {
            ws.Options.ClientCertificates.Add(cert);
        }
    }

    public static string BuildTrustedRootGuidance(string? host, string? errorStatus = null)
    {
        var hostText = string.IsNullOrWhiteSpace(host) ? "your Home Assistant server" : host;
        var errorLine = string.IsNullOrWhiteSpace(errorStatus)
            ? ""
            : $"TLS error: {errorStatus}\n\n";

        return $"{errorLine}HA Windows enforces strict Windows TLS verification and does not bypass untrusted certificates.\n\n" +
               $"If {hostText} uses a self-signed certificate or private CA:\n" +
               "1. Export your private root CA certificate (.crt or .cer).\n" +
               "2. Install it into Windows Trusted Root Certification Authorities (Current User → Trusted Root Certification Authorities in certmgr.msc, or run: Import-Certificate -FilePath ca.cer -CertStoreLocation Cert:\\CurrentUser\\Root).\n" +
               "3. Reload the dashboard.";
    }
}
