using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace HAWindows.Services;

public sealed record DiscoveredHomeAssistantServer(
    string Name,
    string Url,
    string? Version = null,
    string? InternalUrl = null,
    string? ExternalUrl = null);

/// <summary>
/// Native AOT-compatible mDNS/DNS-SD discovery for Home Assistant instances advertising _home-assistant._tcp.local.
/// </summary>
public sealed class MdnsDiscoveryService
{
    public const string ServiceType = "_home-assistant._tcp.local";
    private static readonly IPAddress MdnsMulticastAddress = IPAddress.Parse("224.0.0.251");
    private const int MdnsPort = 5353;

    private readonly AppLogger _logger;

    public MdnsDiscoveryService(AppLogger? logger = null)
    {
        _logger = logger ?? AppLogger.Shared;
    }

    public async Task<IReadOnlyList<DiscoveredHomeAssistantServer>> DiscoverAsync(
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(3);
        var discovered = new Dictionary<string, DiscoveredHomeAssistantServer>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var udp = new UdpClient();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
            udp.JoinMulticastGroup(MdnsMulticastAddress);

            var queryPacket = BuildPtrQueryPacket(ServiceType);
            await udp.SendAsync(queryPacket, new IPEndPoint(MdnsMulticastAddress, MdnsPort), ct);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(effectiveTimeout);

            while (!timeoutCts.Token.IsCancellationRequested)
            {
                try
                {
                    var result = await udp.ReceiveAsync(timeoutCts.Token);
                    foreach (var server in ParseMdnsResponse(result.Buffer))
                    {
                        discovered[server.Url] = server;
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (SocketException)
                {
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Warning("Discovery", $"mDNS discovery unavailable: {ex.Message}");
        }

        return discovered.Values.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static byte[] BuildPtrQueryPacket(string serviceName)
    {
        using var ms = new MemoryStream();
        // DNS header: ID=0, Flags=0, QDCOUNT=1, ANCOUNT=0, NSCOUNT=0, ARCOUNT=0
        ms.Write([0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]);
        foreach (var label in serviceName.Trim('.').Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var bytes = Encoding.UTF8.GetBytes(label);
            ms.WriteByte((byte)bytes.Length);
            ms.Write(bytes);
        }
        ms.WriteByte(0x00);
        // QTYPE = PTR (12), QCLASS = IN (1) with unicast-response bit (0x8001)
        ms.Write([0x00, 0x0C, 0x80, 0x01]);
        return ms.ToArray();
    }

    public static IReadOnlyList<DiscoveredHomeAssistantServer> ParseMdnsResponse(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 12)
            return [];

        var qdCount = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(4, 2));
        var anCount = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(6, 2));
        var nsCount = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(8, 2));
        var arCount = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(10, 2));

        int offset = 12;
        for (int q = 0; q < qdCount; q++)
        {
            if (!TryReadDomainName(packet, ref offset, out _)) return [];
            if (offset + 4 > packet.Length) return [];
            offset += 4;
        }

        var ptrTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var srvRecords = new Dictionary<string, (string Target, ushort Port)>(StringComparer.OrdinalIgnoreCase);
        var txtRecords = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var aRecords = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        int totalRecords = anCount + nsCount + arCount;
        for (int r = 0; r < totalRecords && offset < packet.Length; r++)
        {
            if (!TryReadDomainName(packet, ref offset, out var name)) break;
            if (offset + 10 > packet.Length) break;

            var type = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset, 2));
            var rdLength = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(offset + 8, 2));
            offset += 10;

            if (offset + rdLength > packet.Length) break;
            int rdataStart = offset;
            int rdataEnd = offset + rdLength;

            switch (type)
            {
                case 12: // PTR
                {
                    int ptrOffset = rdataStart;
                    if (TryReadDomainName(packet, ref ptrOffset, out var target) &&
                        name.Contains("_home-assistant._tcp", StringComparison.OrdinalIgnoreCase))
                    {
                        ptrTargets.Add(target);
                    }
                    break;
                }
                case 33: // SRV
                {
                    if (rdLength >= 6)
                    {
                        var port = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(rdataStart + 4, 2));
                        int targetOffset = rdataStart + 6;
                        if (TryReadDomainName(packet, ref targetOffset, out var target))
                        {
                            srvRecords[name] = (target, port);
                        }
                    }
                    break;
                }
                case 16: // TXT
                {
                    var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    int p = rdataStart;
                    while (p < rdataEnd)
                    {
                        int len = packet[p++];
                        if (len == 0 || p + len > rdataEnd) break;
                        var entry = Encoding.UTF8.GetString(packet.Slice(p, len));
                        p += len;
                        int eq = entry.IndexOf('=');
                        if (eq > 0)
                        {
                            dict[entry[..eq]] = entry[(eq + 1)..];
                        }
                    }
                    txtRecords[name] = dict;
                    break;
                }
                case 1: // A
                {
                    if (rdLength == 4)
                    {
                        var ip = new IPAddress(packet.Slice(rdataStart, 4)).ToString();
                        aRecords[name] = ip;
                    }
                    break;
                }
            }

            offset = rdataEnd;
        }

        var instanceNames = new HashSet<string>(ptrTargets, StringComparer.OrdinalIgnoreCase);
        foreach (var key in srvRecords.Keys)
        {
            if (key.Contains("_home-assistant._tcp", StringComparison.OrdinalIgnoreCase))
                instanceNames.Add(key);
        }
        foreach (var key in txtRecords.Keys)
        {
            if (key.Contains("_home-assistant._tcp", StringComparison.OrdinalIgnoreCase))
                instanceNames.Add(key);
        }

        var results = new List<DiscoveredHomeAssistantServer>();
        foreach (var instance in instanceNames)
        {
            txtRecords.TryGetValue(instance, out var txt);
            srvRecords.TryGetValue(instance, out var srv);

            var internalUrl = GetValidHttpUrl(txt?.GetValueOrDefault("internal_url"));
            var externalUrl = GetValidHttpUrl(txt?.GetValueOrDefault("external_url"));
            var baseUrl = GetValidHttpUrl(txt?.GetValueOrDefault("base_url"));
            var version = txt?.GetValueOrDefault("version");

            string? resolvedUrl = internalUrl ?? baseUrl;
            if (string.IsNullOrEmpty(resolvedUrl) && !string.IsNullOrEmpty(srv.Target))
            {
                var host = aRecords.TryGetValue(srv.Target, out var ip) ? ip : srv.Target.TrimEnd('.');
                var port = srv.Port > 0 ? srv.Port : (ushort)8123;
                resolvedUrl = $"http://{host}:{port}";
            }
            resolvedUrl ??= externalUrl;

            if (string.IsNullOrEmpty(resolvedUrl))
                continue;

            var name = txt?.GetValueOrDefault("location_name");
            if (string.IsNullOrWhiteSpace(name))
            {
                var dotIdx = instance.IndexOf("._home-assistant", StringComparison.OrdinalIgnoreCase);
                name = dotIdx > 0 ? instance[..dotIdx] : "Home Assistant";
            }

            results.Add(new DiscoveredHomeAssistantServer(
                Name: name.Trim(),
                Url: resolvedUrl.TrimEnd('/'),
                Version: string.IsNullOrWhiteSpace(version) ? null : version.Trim(),
                InternalUrl: internalUrl?.TrimEnd('/'),
                ExternalUrl: externalUrl?.TrimEnd('/')));
        }

        return results;
    }

    private static string? GetValidHttpUrl(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return null;
        if (Uri.TryCreate(candidate.Trim(), UriKind.Absolute, out var uri) &&
            uri.Scheme is "http" or "https" &&
            !string.IsNullOrWhiteSpace(uri.Host))
        {
            return uri.GetLeftPart(UriPartial.Authority).TrimEnd('/') + uri.AbsolutePath.TrimEnd('/');
        }
        return null;
    }

    private static bool TryReadDomainName(ReadOnlySpan<byte> packet, ref int offset, out string name)
    {
        name = string.Empty;
        var labels = new List<string>();
        int current = offset;
        int jumpedFrom = -1;
        int hops = 0;

        while (current < packet.Length && hops < 32)
        {
            byte len = packet[current];
            if (len == 0)
            {
                current++;
                break;
            }

            if ((len & 0xC0) == 0xC0)
            {
                if (current + 1 >= packet.Length) return false;
                int pointer = ((len & 0x3F) << 8) | packet[current + 1];
                if (pointer >= packet.Length) return false;
                if (jumpedFrom < 0)
                    jumpedFrom = current + 2;
                current = pointer;
                hops++;
                continue;
            }

            current++;
            if (current + len > packet.Length) return false;
            labels.Add(Encoding.UTF8.GetString(packet.Slice(current, len)));
            current += len;
        }

        offset = jumpedFrom >= 0 ? jumpedFrom : current;
        name = string.Join('.', labels);
        return true;
    }
}
