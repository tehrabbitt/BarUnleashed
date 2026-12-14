// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;

namespace BarUnleashed.Link.Discovery;

public sealed record EndpointValidationResult(bool IsValid, Uri? BaseUri, TransportKind Transport, string? Error)
{
    public static EndpointValidationResult Fail(string error) => new(false, null, TransportKind.Lan, error);
}

/// <summary>Parses what a user types as a manual address: "192.168.1.40", "busybar.local", "http://host:8080", "[fe80::1]".</summary>
public static class EndpointValidator
{
    public static EndpointValidationResult Parse(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return EndpointValidationResult.Fail("Enter an IP address or host name.");
        var text = input.Trim();

        if (text.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out var abs)) return EndpointValidationResult.Fail("The address is not a valid URL.");
            if (abs.Scheme == Uri.UriSchemeHttps) return EndpointValidationResult.Fail("The BUSY Bar only serves plain HTTP. Use http:// or just the address.");
            if (abs.Scheme != Uri.UriSchemeHttp) return EndpointValidationResult.Fail("Only http:// addresses are supported.");
            if (abs.AbsolutePath is not ("/" or "") || !string.IsNullOrEmpty(abs.Query) || !string.IsNullOrEmpty(abs.UserInfo))
                return EndpointValidationResult.Fail("Enter only the address, without a path or query.");
            return Build(abs.IdnHost, abs.Host, abs.Port);
        }

        if (text.Contains('/') || text.Contains('?') || text.Contains('@') || text.Any(char.IsWhiteSpace))
            return EndpointValidationResult.Fail("Enter only the address, without a path, query or spaces.");

        if (IPAddress.TryParse(text.Trim('[', ']'), out var bareIp) && (text.Count(c => c == ':') > 1 || bareIp.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork))
            return FromIp(bareIp, 80);

        if (!Uri.TryCreate("http://" + text, UriKind.Absolute, out var u))
            return EndpointValidationResult.Fail("The address is not valid.");
        return Build(u.IdnHost, u.Host, u.Port);
    }

    private static EndpointValidationResult Build(string idnHost, string host, int port)
    {
        if (port is <= 0 or > 65535) return EndpointValidationResult.Fail("The port is out of range.");
        var bare = host.Trim('[', ']');
        if (IPAddress.TryParse(bare, out var ip)) return FromIp(ip, port);
        if (Uri.CheckHostName(idnHost) != UriHostNameType.Dns) return EndpointValidationResult.Fail("The host name is not valid.");
        var uri = new UriBuilder("http", idnHost, port).Uri;
        return new EndpointValidationResult(true, uri, TransportKind.Lan, null);
    }

    private static EndpointValidationResult FromIp(IPAddress ip, int port)
    {
        if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.Broadcast))
            return EndpointValidationResult.Fail("That address cannot be a device.");
        if (ip.IsIPv6Multicast || (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && ip.GetAddressBytes()[0] >= 224))
            return EndpointValidationResult.Fail("That address cannot be a device.");
        var host = ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? $"[{ip}]" : ip.ToString();
        var uri = new UriBuilder("http", host, port).Uri;
        return new EndpointValidationResult(true, uri, UsbNetwork.IsUsbAddress(ip) ? TransportKind.Usb : TransportKind.Lan, null);
    }
}
