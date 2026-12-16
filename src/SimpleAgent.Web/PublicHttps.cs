using System.Net;
using System.Net.Sockets;

namespace SimpleAgent.Tools;

/// <summary>Connects directly to a validated public IP while preserving HTTPS hostname verification.</summary>
internal static class PublicHttps
{
    internal static void Validate(Uri url)
    {
        if (!url.IsAbsoluteUri || url.Scheme != Uri.UriSchemeHttps || url.UserInfo.Length != 0 ||
            url.IsLoopback
                || url.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6))
        {
            throw new InvalidDataException("A public HTTPS URL without credentials is required.");
        }

        string host = url.IdnHost.Trim('[', ']').TrimEnd('.');
        if (IPAddress.TryParse(host, out var address) ? !IsPublic(address) :
            !host.Contains(DNS_LABEL_SEPARATOR) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The document host must have a public address.");
        }
    }

    internal static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return address.AddressFamily == AddressFamily.InterNetwork
            ? !_excludedIpv4.Any(network => network.Contains(address))
            : address.AddressFamily == AddressFamily.InterNetworkV6 && address.ScopeId == 0 &&
              _globalIpv6.Contains(address) && !_excludedIpv6.Any(network => network.Contains(address));
    }

    internal static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var endpoint = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, token);
        if (addresses.Length == 0 || addresses.Any(address => !IsPublic(address)))
        {
            throw new InvalidDataException("The document host must resolve exclusively to public addresses.");
        }

        // Connect to the checked addresses directly so DNS cannot change the destination between checks.
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(addresses, endpoint.Port, token);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private const char DNS_LABEL_SEPARATOR = '.';
    private static readonly IPNetwork _globalIpv6 = IPNetwork.Parse("2000::/3");
    private static readonly IPNetwork[] _excludedIpv6 = Array.ConvertAll(new[]
    {
        "2001::/23", "2001:db8::/32", "2002::/16", "3fff::/20"
    }, IPNetwork.Parse);
    private static readonly IPNetwork[] _excludedIpv4 = Array.ConvertAll(new[]
    {
        "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12",
        "192.0.0.0/24", "192.0.2.0/24", "192.88.99.0/24", "192.168.0.0/16", "198.18.0.0/15",
        "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/4", "240.0.0.0/4"
    }, IPNetwork.Parse);
}
