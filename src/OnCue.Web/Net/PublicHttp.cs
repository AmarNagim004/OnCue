using System.Net;
using System.Net.Sockets;
using OnCue.Core.Net;

namespace OnCue.Web.Net;

/// <summary>Resolves host names (a seam for the tests, which must not need DNS).</summary>
public interface IHostAddresses
{
    Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken);
}

public sealed class DnsHostAddresses : IHostAddresses
{
    public async Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken) =>
        IPAddress.TryParse(host, out var literal) ? [literal] : await Dns.GetHostAddressesAsync(host, cancellationToken);
}

/// <summary>A host resolved (also) to an address that isn't on the public internet.</summary>
public sealed class BlockedAddressException : Exception;

/// <summary>
/// Outgoing HTTP that can only reach the public internet (SSRF): every address a host resolves to must be public
/// (<see cref="AddressPolicy"/>), and the socket connects to the addresses that were checked, so DNS can't answer
/// differently in between (no rebinding window). Redirects are left to the caller, which checks each one again.
/// Used by the ICS proxy and the sound import (M27).
/// </summary>
public static class PublicHttp
{
    public static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectCallback = ConnectToPublicAddressAsync,
    };

    /// <summary>True when <paramref name="host"/> resolves, and only to public addresses.</summary>
    public static async Task<bool> IsPublicAsync(IHostAddresses resolver, string host, CancellationToken cancellationToken)
    {
        var addresses = await resolver.ResolveAsync(host, cancellationToken);
        return addresses.Length > 0 && addresses.All(AddressPolicy.IsPublic);
    }

    /// <summary>Resolves the host, refuses non-public addresses, and connects to the address it checked.</summary>
    private static async ValueTask<Stream> ConnectToPublicAddressAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var endpoint = context.DnsEndPoint;
        IPAddress[] addresses = IPAddress.TryParse(endpoint.Host, out var literal)
            ? [literal]
            : await Dns.GetHostAddressesAsync(endpoint.Host, cancellationToken);

        if (addresses.Length == 0 || addresses.Any(a => !AddressPolicy.IsPublic(a)))
        {
            throw new BlockedAddressException();
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, endpoint.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
