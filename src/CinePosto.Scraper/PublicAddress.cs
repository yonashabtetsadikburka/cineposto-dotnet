using System.Net;
using System.Net.Sockets;

namespace CinePosto.Scraper;

/// <summary>
/// Tells the addresses of the public internet from all the others. The scraper follows links, redirects and image
/// addresses that it reads on the websites: none of them may lead it into the network it runs in.
/// </summary>
internal static class PublicAddress
{
    private static readonly IPNetwork[] NotPublic =
    [
        // IPv4: this network, private, shared, loopback, link-local (also the metadata service of the clouds), protocol
        // assignments, documentation, benchmarks, multicast and reserved.
        IPNetwork.Parse("0.0.0.0/8"),
        IPNetwork.Parse("10.0.0.0/8"),
        IPNetwork.Parse("100.64.0.0/10"),
        IPNetwork.Parse("127.0.0.0/8"),
        IPNetwork.Parse("169.254.0.0/16"),
        IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.0.0.0/24"),
        IPNetwork.Parse("192.0.2.0/24"),
        IPNetwork.Parse("192.168.0.0/16"),
        IPNetwork.Parse("198.18.0.0/15"),
        IPNetwork.Parse("198.51.100.0/24"),
        IPNetwork.Parse("203.0.113.0/24"),
        IPNetwork.Parse("224.0.0.0/4"),
        IPNetwork.Parse("240.0.0.0/4"),

        // The platform services of Azure, on an address that looks public.
        IPNetwork.Parse("168.63.129.16/32"),

        // IPv6, inside the public range: Teredo and 6to4, which carry an IPv4 address, and documentation.
        IPNetwork.Parse("2001::/32"),
        IPNetwork.Parse("2001:db8::/32"),
        IPNetwork.Parse("2002::/16"),
        IPNetwork.Parse("3fff::/20"),
    ];

    // The only range of IPv6 given to the public internet: loopback, link-local, private and multicast are outside it.
    private static readonly IPNetwork PublicV6 = IPNetwork.Parse("2000::/3");

    /// <summary>True for an address of the public internet.</summary>
    public static bool IsPublic(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        IPAddress plain = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return (plain.AddressFamily == AddressFamily.InterNetwork || PublicV6.Contains(plain))
            && !NotPublic.Any(network => network.Contains(plain));
    }

    /// <summary>
    /// Connects to the host on one of the addresses that <paramref name="isAllowed"/> accepts. The address that is
    /// checked is the one that is used, so a name that changes address in between gains nothing. Throws
    /// <see cref="AddressNotAllowedException"/> when the host has no such address.
    /// </summary>
    public static async ValueTask<Stream> ConnectAsync(DnsEndPoint host, Func<IPAddress, bool> isAllowed, CancellationToken cancellationToken)
    {
        IPAddress[] addresses = IsLocalhost(host.Host)
            ? [IPAddress.Loopback, IPAddress.IPv6Loopback]
            : await Dns.GetHostAddressesAsync(host.Host, cancellationToken).ConfigureAwait(false);
        IPAddress[] allowed = [.. addresses.Where(isAllowed)];
        if (allowed.Length == 0)
        {
            throw new AddressNotAllowedException($"{host.Host} has no public address.");
        }

        for (int i = 0; ; i++)
        {
            Socket socket = new(allowed[i].AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(allowed[i], host.Port), cancellationToken).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException) when (i < allowed.Length - 1)
            {
                // The next address may answer.
                socket.Dispose();
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    }

    /// <summary>
    /// True for <c>localhost</c> and the names under it: they always mean this machine (RFC 6761), so they are never
    /// looked up. A lookup could fail for a moment and be tried again, or be answered by a resolver with another address.
    /// </summary>
    private static bool IsLocalhost(string host)
    {
        string name = host.TrimEnd('.');
        return name.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>The host is not on the public internet, so it was not contacted.</summary>
internal sealed class AddressNotAllowedException(string message) : Exception(message);
