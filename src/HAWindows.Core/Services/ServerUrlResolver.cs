using HAWindows.Models;
using Windows.Networking.Connectivity;

namespace HAWindows.Services;

public readonly record struct NetworkEnvironment(string? WifiSsid, bool IsEthernet);

/// <summary>
/// Unified local/remote URL resolver shared across Dashboard, REST API, Webhook, Token, and WebSocket services.
/// Supports multiple Home Wi-Fi SSIDs and optional Ethernet local-network preference.
/// </summary>
public static class ServerUrlResolver
{
    public static NetworkEnvironment GetCurrentNetworkEnvironment()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile == null)
                return default;

            if (profile.IsWlanConnectionProfile)
            {
                var ssid = profile.WlanConnectionProfileDetails?.GetConnectedSsid();
                return new NetworkEnvironment(string.IsNullOrWhiteSpace(ssid) ? null : ssid.Trim(), false);
            }

            // IANA interface type 6 = Ethernet (CSMA/CD)
            var isEthernet = profile.NetworkAdapter?.IanaInterfaceType == 6;
            return new NetworkEnvironment(null, isEthernet);
        }
        catch
        {
            return default;
        }
    }

    public static IReadOnlyList<string> ParseSsids(string? singleOrCsv, IEnumerable<string>? additional = null)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();

        void AddTokens(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            foreach (var part in raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = part.Trim();
                if (trimmed.Length > 0 && seen.Add(trimmed))
                    list.Add(trimmed);
            }
        }

        AddTokens(singleOrCsv);
        if (additional != null)
        {
            foreach (var item in additional)
                AddTokens(item);
        }

        return list;
    }

    public static bool IsOnHomeNetwork(AppSettings data, Func<NetworkEnvironment>? probe = null)
    {
        var configuredSsids = ParseSsids(data.HomeWifiSsid, data.HomeWifiSsids);
        if (configuredSsids.Count == 0)
            return true;

        var env = (probe ?? GetCurrentNetworkEnvironment)();
        if (data.PreferLocalOnEthernet && env.IsEthernet)
            return true;

        if (!string.IsNullOrWhiteSpace(env.WifiSsid))
        {
            foreach (var ssid in configuredSsids)
            {
                if (string.Equals(env.WifiSsid, ssid, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        return false;
    }

    public static string? ResolveBaseUrl(AppSettings data, Func<NetworkEnvironment>? probe = null)
    {
        var configuredSsids = ParseSsids(data.HomeWifiSsid, data.HomeWifiSsids);
        if (configuredSsids.Count > 0 &&
            !IsOnHomeNetwork(data, probe) &&
            !string.IsNullOrWhiteSpace(data.RemoteUiUrl))
        {
            return data.RemoteUiUrl.TrimEnd('/');
        }

        if (!string.IsNullOrWhiteSpace(data.ServerUrl))
            return data.ServerUrl.TrimEnd('/');

        return string.IsNullOrWhiteSpace(data.RemoteUiUrl) ? null : data.RemoteUiUrl.TrimEnd('/');
    }

    public static List<string> GetOrderedWebhookUrls(AppSettings data, Func<NetworkEnvironment>? probe = null)
    {
        var urls = new List<string>();
        var webhookId = data.WebhookId;
        if (string.IsNullOrWhiteSpace(webhookId))
            return urls;

        var localUrl = !string.IsNullOrWhiteSpace(data.ServerUrl)
            ? $"{data.ServerUrl.TrimEnd('/')}/api/webhook/{webhookId}"
            : null;
        var cloudUrl = !string.IsNullOrWhiteSpace(data.CloudhookUrl)
            ? data.CloudhookUrl.Trim()
            : null;
        var remoteUrl = !string.IsNullOrWhiteSpace(data.RemoteUiUrl)
            ? $"{data.RemoteUiUrl.TrimEnd('/')}/api/webhook/{webhookId}"
            : null;

        var configuredSsids = ParseSsids(data.HomeWifiSsid, data.HomeWifiSsids);
        var preferLocal = configuredSsids.Count > 0 && IsOnHomeNetwork(data, probe);

        if (preferLocal)
        {
            AddIfPresent(urls, localUrl);
            AddIfPresent(urls, cloudUrl);
            AddIfPresent(urls, remoteUrl);
        }
        else
        {
            AddIfPresent(urls, cloudUrl);
            AddIfPresent(urls, remoteUrl);
            AddIfPresent(urls, localUrl);
        }

        return urls;
    }

    private static void AddIfPresent(List<string> list, string? url)
    {
        if (!string.IsNullOrWhiteSpace(url) && !list.Contains(url, StringComparer.OrdinalIgnoreCase))
            list.Add(url);
    }
}
