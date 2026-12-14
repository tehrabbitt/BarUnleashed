// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using BarUnleashed.Core.Json;

namespace BarUnleashed.Core.Firmware;

/// <summary>
/// Model of the vendor's public firmware directory (directory.json). This library never downloads it;
/// the application decides whether to fetch it and passes the JSON text to <see cref="Parse"/>.
/// </summary>
public sealed record FirmwareDirectory
{
    public const string DefaultUrl = "https://update.busy.app/busybar-firmware/directory.json";
    public const string ReleaseChannel = "release";
    public const string SignedBundleType = "update_signed_tgz";

    public List<FirmwareChannel> Channels { get; set; } = [];

    public static FirmwareDirectory Parse(string json) =>
        JsonSerializer.Deserialize(json, BusyBarJsonContext.Default.FirmwareDirectory) ?? new FirmwareDirectory();

    /// <summary>
    /// Vendor selection rule: channel by id, newest version by timestamp, file whose target is "f" + firmware target
    /// and whose type is update_signed_tgz.
    /// </summary>
    public FirmwareSelection? SelectLatest(int firmwareTarget, string channelId = ReleaseChannel, string fileType = SignedBundleType)
    {
        var channel = Channels.FirstOrDefault(c => string.Equals(c.Id, channelId, StringComparison.OrdinalIgnoreCase));
        if (channel is null) return null;
        var target = "f" + firmwareTarget.ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var v in channel.Versions.OrderByDescending(v => v.Timestamp))
        {
            var file = v.Files.FirstOrDefault(f =>
                string.Equals(f.Target, target, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(f.Type, fileType, StringComparison.OrdinalIgnoreCase));
            if (file is not null) return new FirmwareSelection(channel, v, file);
        }
        return null;
    }
}

public sealed record FirmwareChannel
{
    public string Id { get; set; } = "";
    public string? Title { get; set; }
    public string? Description { get; set; }
    public List<FirmwareVersionEntry> Versions { get; set; } = [];
}

public sealed record FirmwareVersionEntry
{
    public string Version { get; set; } = "";
    public string? Changelog { get; set; }
    public long Timestamp { get; set; }
    public List<FirmwareFileEntry> Files { get; set; } = [];
}

public sealed record FirmwareFileEntry
{
    public string Url { get; set; } = "";
    public string? Target { get; set; }
    public string? Type { get; set; }
    public string? Sha256 { get; set; }
}

public sealed record FirmwareSelection(FirmwareChannel Channel, FirmwareVersionEntry Version, FirmwareFileEntry File);
