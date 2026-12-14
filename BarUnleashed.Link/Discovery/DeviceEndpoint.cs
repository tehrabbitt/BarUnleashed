// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using System.Text;

namespace BarUnleashed.Link.Discovery;

public enum TransportKind
{
    Usb,
    Lan,
    Ble,
}

/// <summary>One way to reach one bar. Token is only ever used for LAN endpoints.</summary>
public sealed record DeviceEndpoint(Uri BaseUri, TransportKind Transport)
{
    public string? Token { get; init; }
    public string? SerialNumber { get; init; }
    public string? Name { get; init; }
    public string? ApiVersion { get; init; }

    /// <summary>Factory USB MAC as 12 lowercase hex digits, from /api/status/device or the mDNS instance name.</summary>
    public string? UsbMac { get; init; }

    public DateTimeOffset LastSeen { get; init; } = DateTimeOffset.UtcNow;

    public bool IsIdentified => !string.IsNullOrEmpty(SerialNumber);

    public string Key => EndpointKey(BaseUri);

    public static string EndpointKey(Uri uri) => uri.GetLeftPart(UriPartial.Authority).ToLowerInvariant();

    public DeviceEndpoint WithIdentity(DeviceIdentity identity) => this with
    {
        SerialNumber = identity.SerialNumber,
        ApiVersion = identity.ApiVersion ?? ApiVersion,
        UsbMac = identity.UsbMac ?? UsbMac,
        Name = identity.Name ?? Name,
    };

    public override string ToString()
    {
        var sb = new StringBuilder();
        sb.Append(Transport).Append(' ').Append(BaseUri);
        if (SerialNumber is not null) sb.Append(" serial=").Append(SerialNumber);
        if (Name is not null) sb.Append(" name=").Append(Name);
        if (ApiVersion is not null) sb.Append(" api=").Append(ApiVersion);
        if (!string.IsNullOrEmpty(Token)) sb.Append(" token=***");
        return sb.ToString();
    }
}

public sealed record DeviceIdentity(string SerialNumber, string? ApiVersion, string? UsbMac = null, string? Model = null, string? Name = null);

public static class MacAddressText
{
    /// <summary>Normalize "02:00:00:00:00:01", "02-00-..." or "0200..." to 12 lowercase hex digits, or null.</summary>
    public static string? Normalize(string? mac)
    {
        if (string.IsNullOrWhiteSpace(mac)) return null;
        var hex = new string(mac.Where(Uri.IsHexDigit).ToArray()).ToLowerInvariant();
        var separators = mac.Count(c => !Uri.IsHexDigit(c) && c is not (':' or '-' or '.' or ' '));
        return hex.Length == 12 && separators == 0 ? hex : null;
    }
}

public static class UsbNetwork
{
    public static readonly IPAddress DefaultDeviceAddress = IPAddress.Parse("10.0.4.20");
    public static readonly IPAddress Subnet = IPAddress.Parse("10.0.4.0");
    public const int SubnetPrefixLength = 24;
    public const int DefaultPort = 80;

    public static bool IsUsbAddress(IPAddress address) => IsInSubnet(address, Subnet, SubnetPrefixLength);

    public static bool IsInSubnet(IPAddress address, IPAddress network, int prefixLength)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily != network.AddressFamily) return false;
        var a = address.GetAddressBytes();
        var n = network.GetAddressBytes();
        var bits = prefixLength;
        for (var i = 0; i < a.Length && bits > 0; i++, bits -= 8)
        {
            var mask = bits >= 8 ? 0xFF : (byte)(0xFF << (8 - bits));
            if ((a[i] & mask) != (n[i] & mask)) return false;
        }
        return true;
    }
}
