// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json.Nodes;

namespace BarUnleashed.Core.Models;

public sealed record StorageList
{
    public List<StorageEntry> List { get; set; } = [];
}

public sealed record StorageEntry
{
    public StorageEntryType Type { get; set; }
    public string Name { get; set; } = "";
    public long? Size { get; set; }
}

public sealed record StorageStatus
{
    public long UsedBytes { get; set; }
    public long FreeBytes { get; set; }
    public long TotalBytes { get; set; }
}

public sealed record UpdateStatus
{
    public UpdateInstallState? Install { get; set; }
    public UpdateCheckState? Check { get; set; }
}

public sealed record UpdateInstallState
{
    public bool? IsAllowed { get; set; }
    public UpdateEvent Event { get; set; }
    public UpdateAction Action { get; set; }
    public UpdateInstallStatus Status { get; set; }
    public string? Detail { get; set; }
    public UpdateDownloadProgress? Download { get; set; }
}

public sealed record UpdateDownloadProgress
{
    public long SpeedBytesPerSec { get; set; }
    public long ReceivedBytes { get; set; }
    public long TotalBytes { get; set; }
}

public sealed record UpdateCheckState
{
    public string? AvailableVersion { get; set; }
    public UpdateCheckEvent Event { get; set; }
    public UpdateCheckStatus Status { get; set; }
}

public sealed record UpdateChangelog
{
    public string Changelog { get; set; } = "";
}

public sealed record AutoUpdateSettings
{
    public bool? IsEnabled { get; set; }
    /// <summary>"HH:MM"</summary>
    public string? IntervalStart { get; set; }
    /// <summary>"HH:MM"</summary>
    public string? IntervalEnd { get; set; }
}

public sealed record AppInfo
{
    public string Id { get; set; } = "";
    public string? Name { get; set; }
    public string? Version { get; set; }
    public string? ApiVersion { get; set; }
    public string? Author { get; set; }
    public string? Description { get; set; }
    public string? IconPath { get; set; }
    public bool IsDebug { get; set; }
}

public sealed record AppList
{
    public List<AppInfo> Apps { get; set; } = [];
}

public sealed record AppStageResult
{
    public string? Result { get; set; }
    public long InstallKey { get; set; }
    public AppInfo? Staged { get; set; }
    /// <summary>Present when a copy of the same app is already installed (upgrade prompt).</summary>
    public AppInfo? Installed { get; set; }
}

public sealed record AppSettingsDocument
{
    public int Version { get; set; }
    public JsonObject Values { get; set; } = new();
}

public sealed record AppRunning
{
    public string AppId { get; set; } = "";
}

public sealed record AppQueueOperation
{
    public AppQueueOperationType Type { get; set; }
    public string? Url { get; set; }
    public string? Version { get; set; }

    public static AppQueueOperation InstallFrom(string url, string? version = null) =>
        new() { Type = AppQueueOperationType.Install, Url = url, Version = version };

    public static AppQueueOperation Remove() => new() { Type = AppQueueOperationType.Remove };
}

public sealed record AppQueueItem
{
    public long ItemId { get; set; }
    public string AppId { get; set; } = "";
    public AppQueueOperation? Operation { get; set; }
    public AppQueueStatus Status { get; set; }
    public AppQueueItemDetail? Detail { get; set; }
}

public sealed record AppQueueItemDetail
{
    public string? Step { get; set; }
    public double? Progress { get; set; }
}

public sealed record AppQueueList
{
    public List<AppQueueItem> Result { get; set; } = [];
}

public sealed record AppQueueAddRequest
{
    public List<AppQueueRequestEntry> Operations { get; set; } = [];
}

public sealed record AppQueueRequestEntry
{
    public required string AppId { get; set; }
    public required AppQueueOperation Operation { get; set; }
}

public sealed record AppQueueAddResult
{
    public List<AppQueueAddResultEntry> Result { get; set; } = [];
}

public sealed record AppQueueAddResultEntry
{
    public string AppId { get; set; } = "";
    public AppQueueOperation? Operation { get; set; }
    public long? ItemId { get; set; }
    /// <summary>Installer error code when the operation was refused.</summary>
    public string? Error { get; set; }
}

public sealed record AppQueueCancelRequest
{
    public long? ItemId { get; set; }
    public bool? All { get; set; }
}

/// <summary>Raw frame from GET /api/screen.</summary>
public sealed record ScreenFrame(DisplayId Display, int Width, int Height, byte[] Data)
{
    /// <summary>Converts the frame to RGBA8888, row major, top to bottom.</summary>
    public byte[] ToRgba()
    {
        var px = Width * Height;
        var rgba = new byte[px * 4];
        if (Display == DisplayId.Front)
        {
            for (var i = 0; i < px && i * 3 + 2 < Data.Length; i++)
            {
                rgba[i * 4] = Data[i * 3 + 2];
                rgba[i * 4 + 1] = Data[i * 3 + 1];
                rgba[i * 4 + 2] = Data[i * 3];
                rgba[i * 4 + 3] = 255;
            }
        }
        else
        {
            for (var i = 0; i < px && i / 2 < Data.Length; i++)
            {
                var b = Data[i / 2];
                var nibble = (i & 1) == 0 ? b & 0x0F : b >> 4;
                var g = (byte)(nibble * 17);
                rgba[i * 4] = g;
                rgba[i * 4 + 1] = g;
                rgba[i * 4 + 2] = g;
                rgba[i * 4 + 3] = 255;
            }
        }
        return rgba;
    }
}

