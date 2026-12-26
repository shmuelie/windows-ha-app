using System.Buffers.Binary;
using System.Text;
using HAWindows.Models;
using HAWindows.Services;
using Xunit;

namespace HAWindows.Tests;

public class MultiServerAndDiscoveryTests
{
    [Fact]
    public void ServerUrlResolver_SupportsMultipleSsidsAndEthernetPriority()
    {
        var data = new AppSettings
        {
            ServerUrl = "http://homeassistant.local:8123",
            RemoteUiUrl = "https://remote.ui.nabu.casa",
            CloudhookUrl = "https://hooks.nabu.casa/ch-1",
            WebhookId = "wh-1",
            HomeWifiSsid = "Home-2G, Home-5G",
            PreferLocalOnEthernet = true,
        };

        // Matching second SSID -> local URL
        Assert.Equal("http://homeassistant.local:8123",
            ServerUrlResolver.ResolveBaseUrl(data, () => new NetworkEnvironment("home-5g", false)));

        // Away Wi-Fi -> remote URL
        Assert.Equal("https://remote.ui.nabu.casa",
            ServerUrlResolver.ResolveBaseUrl(data, () => new NetworkEnvironment("CoffeeShop", false)));

        // Wired Ethernet with PreferLocalOnEthernet = true -> local URL
        Assert.Equal("http://homeassistant.local:8123",
            ServerUrlResolver.ResolveBaseUrl(data, () => new NetworkEnvironment(null, true)));

        // Wired Ethernet with PreferLocalOnEthernet = false -> remote URL
        data.PreferLocalOnEthernet = false;
        Assert.Equal("https://remote.ui.nabu.casa",
            ServerUrlResolver.ResolveBaseUrl(data, () => new NetworkEnvironment(null, true)));

        // Webhook ordering: home prefers local first; away prefers cloudhook -> remote -> local
        var homeHooks = ServerUrlResolver.GetOrderedWebhookUrls(data, () => new NetworkEnvironment("Home-2G", false));
        Assert.Equal("http://homeassistant.local:8123/api/webhook/wh-1", homeHooks[0]);

        var awayHooks = ServerUrlResolver.GetOrderedWebhookUrls(data, () => new NetworkEnvironment("AirportWiFi", false));
        Assert.Equal("https://hooks.nabu.casa/ch-1", awayHooks[0]);
        Assert.Equal("https://remote.ui.nabu.casa/api/webhook/wh-1", awayHooks[1]);
        Assert.Equal("http://homeassistant.local:8123/api/webhook/wh-1", awayHooks[2]);
    }

    [Fact]
    public async Task SettingsService_MigratesLegacyServerAndSwitchesAndRemovesServers()
    {
        using var scope = new TempSettingsScope();
        scope.Settings.Data.ServerUrl = "http://home.local:8123";
        scope.Settings.Data.AccessToken = "tok-home";
        scope.Settings.Data.RefreshToken = "ref-home";
        scope.Settings.Data.WebhookId = "wh-home";
        scope.Settings.Data.HomeWifiSsid = "HomeWifi";
        await scope.Settings.SaveAsync();

        // Reload verifies migration created 1 ServerProfile and encrypted/decrypted secrets cleanly
        var reloaded = new SettingsService(scope.FilePath);
        await reloaded.LoadAsync();
        Assert.Single(reloaded.Data.Servers);
        var homeId = reloaded.Data.Servers[0].Id;
        Assert.Equal(homeId, reloaded.Data.ActiveServerId);
        Assert.Equal("tok-home", reloaded.Data.Servers[0].AccessToken);

        // Add a second server
        reloaded.Data.ActiveServerId = null;
        reloaded.Data.ServerUrl = "https://office.example.com";
        reloaded.Data.AccessToken = "tok-office";
        reloaded.Data.RefreshToken = "ref-office";
        reloaded.Data.WebhookId = "wh-office";
        await reloaded.SaveNewServerProfileAsync("Office HA");
        Assert.Equal(2, reloaded.Data.Servers.Count);
        var officeId = reloaded.Data.ActiveServerId!;
        Assert.NotEqual(homeId, officeId);

        // Switch back to home server
        Assert.True(await reloaded.SwitchActiveServerAsync(homeId));
        Assert.Equal("http://home.local:8123", reloaded.Data.ServerUrl);
        Assert.Equal("tok-home", reloaded.Data.AccessToken);

        // Remove active server promotes remaining server
        Assert.True(await reloaded.RemoveServerAsync(homeId));
        Assert.Single(reloaded.Data.Servers);
        Assert.Equal(officeId, reloaded.Data.ActiveServerId);
        Assert.Equal("https://office.example.com", reloaded.Data.ServerUrl);
        Assert.Equal("tok-office", reloaded.Data.AccessToken);
    }

    [Fact]
    public void MdnsDiscoveryService_ParsesPtrSrvTxtAResponsePacket()
    {
        var packet = BuildSyntheticHomeAssistantMdnsResponse(
            instanceName: "MyHome._home-assistant._tcp.local",
            hostName: "homeassistant.local",
            port: 8123,
            ipv4: [192, 168, 1, 50],
            txtEntries:
            [
                "location_name=My Smart Home",
                "internal_url=http://192.168.1.50:8123",
                "external_url=https://home.example.com",
                "version=2026.12.0",
            ]);

        var servers = MdnsDiscoveryService.ParseMdnsResponse(packet);
        var server = Assert.Single(servers);
        Assert.Equal("My Smart Home", server.Name);
        Assert.Equal("http://192.168.1.50:8123", server.Url);
        Assert.Equal("2026.12.0", server.Version);
        Assert.Equal("https://home.example.com", server.ExternalUrl);
    }

    [Fact]
    public void MdnsDiscoveryService_FallsBackToSrvAndARecordWhenTxtHasNoUrls()
    {
        var packet = BuildSyntheticHomeAssistantMdnsResponse(
            instanceName: "Cabin._home-assistant._tcp.local",
            hostName: "cabin.local",
            port: 8123,
            ipv4: [10, 0, 0, 42],
            txtEntries: ["version=2026.11.1"]);

        var servers = MdnsDiscoveryService.ParseMdnsResponse(packet);
        var server = Assert.Single(servers);
        Assert.Equal("Cabin", server.Name);
        Assert.Equal("http://10.0.0.42:8123", server.Url);
    }

    private static byte[] BuildSyntheticHomeAssistantMdnsResponse(
        string instanceName,
        string hostName,
        ushort port,
        byte[] ipv4,
        string[] txtEntries)
    {
        using var ms = new MemoryStream();
        // Header: ID=0, Flags=0x8400 (response), QD=0, AN=4, NS=0, AR=0
        ms.Write([0x00, 0x00, 0x84, 0x00, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0x00]);

        static byte[] EncodeName(string domain)
        {
            using var nm = new MemoryStream();
            foreach (var label in domain.Trim('.').Split('.', StringSplitOptions.RemoveEmptyEntries))
            {
                var b = Encoding.UTF8.GetBytes(label);
                nm.WriteByte((byte)b.Length);
                nm.Write(b);
            }
            nm.WriteByte(0);
            return nm.ToArray();
        }

        static void WriteRecord(MemoryStream dst, string name, ushort type, byte[] rdata)
        {
            dst.Write(EncodeName(name));
            Span<byte> hdr = stackalloc byte[10];
            BinaryPrimitives.WriteUInt16BigEndian(hdr[0..2], type);
            BinaryPrimitives.WriteUInt16BigEndian(hdr[2..4], 1); // IN
            BinaryPrimitives.WriteUInt32BigEndian(hdr[4..8], 120); // TTL
            BinaryPrimitives.WriteUInt16BigEndian(hdr[8..10], (ushort)rdata.Length);
            dst.Write(hdr);
            dst.Write(rdata);
        }

        // 1. PTR
        WriteRecord(ms, "_home-assistant._tcp.local", 12, EncodeName(instanceName));

        // 2. SRV
        using (var srv = new MemoryStream())
        {
            Span<byte> srvHdr = stackalloc byte[6];
            BinaryPrimitives.WriteUInt16BigEndian(srvHdr[4..6], port);
            srv.Write(srvHdr);
            srv.Write(EncodeName(hostName));
            WriteRecord(ms, instanceName, 33, srv.ToArray());
        }

        // 3. TXT
        using (var txt = new MemoryStream())
        {
            foreach (var entry in txtEntries)
            {
                var b = Encoding.UTF8.GetBytes(entry);
                txt.WriteByte((byte)b.Length);
                txt.Write(b);
            }
            WriteRecord(ms, instanceName, 16, txt.ToArray());
        }

        // 4. A
        WriteRecord(ms, hostName, 1, ipv4);
        return ms.ToArray();
    }
}
