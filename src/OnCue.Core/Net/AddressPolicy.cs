using System.Net;
using System.Net.Sockets;

namespace OnCue.Core.Net;

/// <summary>
/// SSRF guard for the web proxy: only public unicast addresses may be fetched. Blocks loopback, private
/// (RFC 1918), CGNAT, link-local (incl. cloud metadata 169.254.169.254), multicast, reserved, documentation
/// and benchmarking ranges, IPv6 ULA / link-local / multicast, and IPv4 addresses embedded in IPv6.
/// </summary>
public static class AddressPolicy
{
    private static readonly (byte[] Prefix, int Bits)[] BlockedV4 =
    [
        ([0, 0, 0, 0], 8),          // "this" network
        ([10, 0, 0, 0], 8),         // private
        ([100, 64, 0, 0], 10),      // CGNAT
        ([127, 0, 0, 0], 8),        // loopback
        ([169, 254, 0, 0], 16),     // link-local, cloud metadata
        ([172, 16, 0, 0], 12),      // private
        ([192, 0, 0, 0], 24),       // IETF protocol assignments
        ([192, 0, 2, 0], 24),       // documentation
        ([192, 88, 99, 0], 24),     // 6to4 relay anycast
        ([192, 168, 0, 0], 16),     // private
        ([198, 18, 0, 0], 15),      // benchmarking
        ([198, 51, 100, 0], 24),    // documentation
        ([203, 0, 113, 0], 24),     // documentation
        ([224, 0, 0, 0], 4),        // multicast
        ([240, 0, 0, 0], 4),        // reserved + broadcast
    ];

    public static bool IsPublic(IPAddress address)
    {
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv4MappedToIPv6)
            {
                return IsPublic(address.MapToIPv4());
            }

            if (IPAddress.IPv6Loopback.Equals(address) || IPAddress.IPv6None.Equals(address) || IPAddress.IPv6Any.Equals(address) ||
                address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast || address.IsIPv6UniqueLocal)
            {
                return false;
            }

            var bytes = address.GetAddressBytes();
            // NAT64 (64:ff9b::/96) and IPv4-compatible (::/96): check the embedded IPv4 address.
            if ((bytes[0] == 0x00 && bytes[1] == 0x64 && bytes[2] == 0xff && bytes[3] == 0x9b && bytes[4..12].All(b => b == 0)) ||
                bytes[..12].All(b => b == 0))
            {
                return IsPublic(new IPAddress(bytes[12..]));
            }

            // 2001:db8::/32 documentation, 2002::/16 6to4 (embeds v4), 100::/64 discard.
            if ((bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x0d && bytes[3] == 0xb8) ||
                (bytes[0] == 0x20 && bytes[1] == 0x02) ||
                (bytes[0] == 0x01 && bytes[1] == 0x00 && bytes[2..8].All(b => b == 0)))
            {
                return false;
            }

            return true;
        }

        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        var v4 = address.GetAddressBytes();
        foreach (var (prefix, bits) in BlockedV4)
        {
            if (Matches(v4, prefix, bits))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Matches(byte[] address, byte[] prefix, int bits)
    {
        for (var i = 0; i < 4 && bits > 0; i++, bits -= 8)
        {
            var mask = bits >= 8 ? (byte)0xFF : (byte)(0xFF << (8 - bits));
            if ((address[i] & mask) != (prefix[i] & mask))
            {
                return false;
            }
        }

        return true;
    }
}
