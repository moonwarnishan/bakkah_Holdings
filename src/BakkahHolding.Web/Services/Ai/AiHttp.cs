using System.Net;
using System.Net.Sockets;

namespace BakkahHolding.Web.Services.Ai;

/// <summary>
/// Shared HTTP plumbing for the AI provider clients: the primary handler that blocks private / loopback targets at connect time
/// (SSRF defence that also covers DNS names and rebinding), no redirects, no proxy, and a capped response reader.
/// Tests replace the handler with their own (<c>ConfigurePrimaryHttpMessageHandler</c>) or hand a fake-handler HttpClient
/// straight to a provider constructor.
/// </summary>
public static class AiHttp
{
    public const int MaxResponseBytes = 1_048_576;

    /// <summary>Primary handler for every AI HttpClient. Redirects are never followed (a redirect could leak the key header).</summary>
    public static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectCallback = ConnectPublicOnlyAsync
    };

    private static async ValueTask<Stream> ConnectPublicOnlyAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var host = context.DnsEndPoint.Host;
        IPAddress[] addresses = IPAddress.TryParse(host, out var literal)
            ? new[] { literal }
            : await Dns.GetHostAddressesAsync(host, ct);

        Exception? last = null;
        foreach (var address in addresses)
        {
            if (!IsPublicAddress(address)) { last = new HttpRequestException("blocked address"); continue; }
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex)
            {
                socket.Dispose();
                last = ex;
            }
        }
        throw new HttpRequestException("connect failed", last);
    }

    /// <summary>True only for globally routable unicast addresses.</summary>
    public static bool IsPublicAddress(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return false;
        var b = ip.GetAddressBytes();
        if (b.Length == 16)
        {
            // IPv6 forms that embed an IPv4 address are judged by that IPv4 address (NAT64, 6to4, IPv4-compatible, ISATAP).
            var embedded = EmbeddedIPv4(b);
            if (embedded != null) return IsPublicAddress(embedded);
        }
        if (b.Length == 4)
        {
            if (b[0] == 0 || b[0] == 10 || b[0] == 127) return false;
            if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return false;     // CGNAT
            if (b[0] == 169 && b[1] == 254) return false;                    // link local / metadata
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return false;
            if (b[0] == 192 && b[1] == 168) return false;
            if (b[0] == 192 && b[1] == 0 && b[2] == 0) return false;
            if (b[0] == 192 && b[1] == 0 && b[2] == 2) return false;         // TEST-NET-1
            if (b[0] == 192 && b[1] == 88 && b[2] == 99) return false;       // 6to4 relay anycast
            if (b[0] == 198 && (b[1] == 18 || b[1] == 19)) return false;     // benchmarking
            if (b[0] == 198 && b[1] == 51 && b[2] == 100) return false;      // TEST-NET-2
            if (b[0] == 203 && b[1] == 0 && b[2] == 113) return false;       // TEST-NET-3
            if (b[0] >= 224) return false;                                   // multicast + reserved
            return true;
        }
        if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal || ip.IsIPv6Multicast || ip.IsIPv6Teredo) return false;
        if (ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.IPv6None)) return false;
        // Deny by default: only global unicast 2000::/3 is accepted (this also drops ::/8, fc00::/7, fe80::/10, ff00::/8 ...),
        // minus documentation space 2001:db8::/32.
        if ((b[0] & 0xE0) != 0x20) return false;
        if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8) return false;
        return true;
    }

    private static IPAddress? EmbeddedIPv4(byte[] b)
    {
        static bool ZeroRange(byte[] x, int from, int to) { for (var i = from; i < to; i++) if (x[i] != 0) return false; return true; }
        // ::a.b.c.d (IPv4-compatible)
        if (ZeroRange(b, 0, 12) && !(b[12] == 0 && b[13] == 0 && b[14] == 0 && b[15] <= 1)) return new IPAddress(new[] { b[12], b[13], b[14], b[15] });
        // 64:ff9b::/96 (NAT64)
        if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B && ZeroRange(b, 4, 12)) return new IPAddress(new[] { b[12], b[13], b[14], b[15] });
        // 2002::/16 (6to4): the IPv4 address follows the prefix
        if (b[0] == 0x20 && b[1] == 0x02) return new IPAddress(new[] { b[2], b[3], b[4], b[5] });
        // ISATAP ::0:5efe:a.b.c.d / ::200:5efe:a.b.c.d
        if (b[8] is 0x00 or 0x02 && b[9] == 0x00 && b[10] == 0x5E && b[11] == 0xFE) return new IPAddress(new[] { b[12], b[13], b[14], b[15] });
        return null;
    }

    /// <summary>Reads at most <see cref="MaxResponseBytes"/>; null when the body is larger.</summary>
    public static async Task<string?> ReadCappedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength is long len && len > MaxResponseBytes) return null;
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxResponseBytes) return null;
            buffer.Write(chunk, 0, read);
        }
        return System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}
