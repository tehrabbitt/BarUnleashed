// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace BarUnleashed.Automation.Server;

public static class ApiSecurity
{
    /// <summary>Constant time comparison of the presented token with the expected one (hashes first, so lengths do not leak).</summary>
    public static bool TokenMatches(string? presented, string? expected)
    {
        if (string.IsNullOrEmpty(presented) || string.IsNullOrEmpty(expected)) return false;
        var a = SHA256.HashData(Encoding.UTF8.GetBytes(presented));
        var b = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    /// <summary>Extracts the token from "Authorization: Bearer x".</summary>
    public static string? BearerToken(string? authorization)
    {
        if (authorization is null) return null;
        const string prefix = "Bearer ";
        return authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? authorization[prefix.Length..].Trim() : null;
    }

    /// <summary>32 random bytes, URL safe base64 without padding.</summary>
    public static string GenerateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static bool IsLoopback(IPAddress address) =>
        IPAddress.IsLoopback(address) || (address.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(address.MapToIPv4()));

    /// <summary>
    /// Host header check against DNS rebinding: a page on an attacker's domain that re-resolves to 127.0.0.1 still sends
    /// its own name as Host. Loopback mode accepts only loopback names; LAN mode also accepts IP literals,
    /// this machine's name and names the user listed.
    /// </summary>
    public static bool IsAllowedHost(string? hostHeader, bool lanMode, IReadOnlyCollection<string> extraHosts)
    {
        if (string.IsNullOrWhiteSpace(hostHeader)) return false;
        var host = StripPort(hostHeader.Trim());
        if (host is null) return false;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        var bare = host.StartsWith('[') && host.EndsWith(']') ? host[1..^1] : host;
        if (IPAddress.TryParse(bare, out var ip) && (host.Contains('.') || host.StartsWith('[')))
            return IsLoopback(ip) || (lanMode && ip.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6);
        if (extraHosts.Any(h => h.Equals(host, StringComparison.OrdinalIgnoreCase))) return true;
        if (!lanMode) return false;
        var machine = Environment.MachineName;
        return host.Equals(machine, StringComparison.OrdinalIgnoreCase) || host.Equals(machine + ".local", StringComparison.OrdinalIgnoreCase);
    }

    private static string? StripPort(string host)
    {
        if (host.StartsWith('['))
        {
            var close = host.IndexOf(']');
            if (close < 0) return null;
            var rest = host[(close + 1)..];
            if (rest.Length > 0 && (rest[0] != ':' || !rest[1..].All(char.IsAsciiDigit))) return null;
            return host[..(close + 1)];
        }
        var colon = host.LastIndexOf(':');
        if (colon < 0) return host;
        if (host.IndexOf(':') != colon) return null;
        return host[(colon + 1)..].All(char.IsAsciiDigit) ? host[..colon] : null;
    }
}
