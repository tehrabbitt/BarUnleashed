// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Core.Models;

public sealed record WifiStatus
{
    public WifiState State { get; set; }
    public string? Ssid { get; set; }
    public string? Bssid { get; set; }
    public int? Channel { get; set; }
    public int? Rssi { get; set; }
    public WifiSecurity? Security { get; set; }
    public WifiIpConfigStatus? IpConfig { get; set; }
}

public sealed record WifiIpConfigStatus
{
    public IpMethod? IpMethod { get; set; }
    public IpType? IpType { get; set; }
    public string? Address { get; set; }
}

public sealed record WifiNetworkList
{
    public int Count { get; set; }
    public List<WifiNetwork> Networks { get; set; } = [];
}

public sealed record WifiNetwork
{
    public string Ssid { get; set; } = "";
    public WifiSecurity Security { get; set; }
    public int Rssi { get; set; }
}

/// <summary>Body of POST /api/wifi/connect. All four top level fields are always sent.</summary>
public sealed record WifiConnectRequest
{
    public required string Ssid { get; set; }
    /// <summary>Must be present even for open networks (empty string).</summary>
    public string Password { get; set; } = "";
    public required WifiSecurity Security { get; set; }
    public WifiIpConfig IpConfig { get; set; } = WifiIpConfig.Dhcp;
}

public sealed record WifiIpConfig
{
    public static WifiIpConfig Dhcp => new() { IpMethod = Models.IpMethod.Dhcp };

    public static WifiIpConfig Static(string address, string mask, string gateway) =>
        new() { IpMethod = Models.IpMethod.Static, Address = address, Mask = mask, Gateway = gateway };

    public IpMethod IpMethod { get; set; } = IpMethod.Dhcp;
    public string? Address { get; set; }
    public string? Mask { get; set; }
    public string? Gateway { get; set; }
}

public sealed record BleStatus
{
    public BleState Status { get; set; }
    public string? Address { get; set; }
}

public sealed record SmartHomePairingInfo
{
    public int FabricCount { get; set; }
    public SmartHomePairingStatus? LatestPairingStatus { get; set; }
}

public sealed record SmartHomePairingStatus
{
    public SmartHomePairingState Value { get; set; }
    /// <summary>Unix seconds.</summary>
    public long? Timestamp { get; set; }
}

public sealed record SmartHomePairingPayload
{
    /// <summary>Unix milliseconds (sent as a string by the device).</summary>
    public long? AvailableUntil { get; set; }
    public string QrCode { get; set; } = "";
    public string ManualCode { get; set; } = "";
}

public sealed record SmartHomeSwitchState
{
    public bool? State { get; set; }
    public SwitchStartup? Startup { get; set; }
}

public sealed record AccountInfo
{
    public bool Linked { get; set; }
    public string? Id { get; set; }
    public string? Email { get; set; }
    public string? UserId { get; set; }
}

public sealed record AccountStatus
{
    public AccountConnectionStatus Status { get; set; }
}

public sealed record AccountLinkCode
{
    public string Code { get; set; } = "";
    /// <summary>Unix seconds.</summary>
    public long? ExpiresAt { get; set; }
}

public sealed record AccountBackend
{
    public string ServerUrl { get; set; } = "";
    public ClientCertType ClientCertType { get; set; }
    public bool IgnoreServerCert { get; set; }
}
