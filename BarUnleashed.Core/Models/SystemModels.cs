// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json.Serialization;

namespace BarUnleashed.Core.Models;

public sealed record SuccessResponse
{
    public string? Result { get; set; }
    public string? Message { get; set; }
}

public sealed record ErrorResponse
{
    public string? Error { get; set; }
    public string? ErrorCode { get; set; }
}

public sealed record VersionInfo
{
    public string ApiSemver { get; set; } = "";
}

public sealed record TransportInfo
{
    public TransportType Type { get; set; }
}

public sealed record DeviceStatus
{
    public StatusDevice? Device { get; set; }
    public StatusFirmware? Firmware { get; set; }
    public StatusSystem? System { get; set; }
    public StatusPower? Power { get; set; }
}

public sealed record StatusDevice
{
    public string SerialNumber { get; set; } = "";
    public string? UsbMac { get; set; }
    public string? WifiMac { get; set; }
    public string? BleMac { get; set; }
    public bool? OtpValid { get; set; }
    public string? OtpModel { get; set; }
    public string? OtpTimestamp { get; set; }
    public FirmwareSecurity FirmwareSecurity { get; set; }
}

public sealed record StatusFirmware
{
    public string? Version { get; set; }
    public int? Target { get; set; }
    public string? Branch { get; set; }
    public string? BuildDate { get; set; }
    public string? CommitHash { get; set; }
    public string? IntercomVersion { get; set; }
    public string? NwpVersion { get; set; }
    public string? MatterVersion { get; set; }

    /// <summary>Firmware file target name used by the update directory, for example "f21".</summary>
    [JsonIgnore]
    public string? TargetName => Target is { } t ? "f" + t : null;
}

public sealed record StatusSystem
{
    public string? ApiSemver { get; set; }
    public string? Uptime { get; set; }
    public long? BootTime { get; set; }
    public bool? AutoUpdateEnabled { get; set; }

    [JsonIgnore]
    public DateTimeOffset? BootTimeUtc => BootTime is { } s ? DateTimeOffset.FromUnixTimeSeconds(s) : null;
}

public sealed record StatusPower
{
    public PowerState State { get; set; }
    public int? BatteryCharge { get; set; }
    public int? BatteryVoltage { get; set; }
    public int? BatteryCurrent { get; set; }
    public int? UsbVoltage { get; set; }
}

public sealed record LogDumpResult
{
    public string? Result { get; set; }
    public string? Path { get; set; }
}

public sealed record HttpAccessInfo
{
    public AccessMode Mode { get; set; }
    public bool KeyValid { get; set; }
}

public sealed record AccessToken
{
    public string ShortId { get; set; } = "";
    public string? DisplayId { get; set; }
    public string? Name { get; set; }
    /// <summary>Unix milliseconds. The device sends a decimal string; both forms are accepted.</summary>
    public long? CreatedAt { get; set; }
    public long? LastUsedAt { get; set; }
    /// <summary>Full token value. Present only in the reply to the create call.</summary>
    public string? Token { get; set; }
}

public sealed record AccessTokenList
{
    public List<AccessToken> Tokens { get; set; } = [];
}

public sealed record AccessTokenCreateRequest
{
    public required string Name { get; set; }
}

public sealed record NameInfo
{
    public string Name { get; set; } = "";
}

public sealed record TimestampInfo
{
    public string Timestamp { get; set; } = "";
}

public sealed record TimezoneInfo
{
    public string Name { get; set; } = "";
    public string? Offset { get; set; }
    public string? Abbr { get; set; }
}

public sealed record TimezoneList
{
    public List<TimezoneInfo> List { get; set; } = [];
}

public sealed record DisplayBrightnessInfo
{
    public string? Value { get; set; }
}

/// <summary>Brightness is either automatic or a fixed level 0..100.</summary>
public readonly record struct Brightness
{
    public bool IsAuto { get; }
    public int Level { get; }

    private Brightness(bool auto, int level) { IsAuto = auto; Level = level; }

    public static Brightness Auto => new(true, 0);

    public static Brightness Fixed(int level) =>
        level is >= 0 and <= 100 ? new(false, level) : throw new ArgumentOutOfRangeException(nameof(level), "Brightness must be 0..100.");

    public static Brightness Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase))
            return Auto;
        return int.TryParse(value.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n)
            ? new(false, Math.Clamp(n, 0, 100))
            : Auto;
    }

    public string ToWire() => IsAuto ? "auto" : Level.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public override string ToString() => ToWire();
}

public sealed record AudioVolumeInfo
{
    public int Volume { get; set; }
}

public sealed record PlayAudioRequest
{
    public required string ApplicationName { get; set; }
    public string? Path { get; set; }
    public string? StockPath { get; set; }
}
