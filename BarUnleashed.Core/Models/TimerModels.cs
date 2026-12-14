// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json.Serialization;

namespace BarUnleashed.Core.Models;

/// <summary>Wire document of GET and PUT /api/busy/snapshot.</summary>
public sealed record BusySnapshotDocument
{
    public TimerSnapshot Snapshot { get; set; } = TimerSnapshot.NotStarted;
    /// <summary>Unix milliseconds on the device clock.</summary>
    public long SnapshotTimestampMs { get; set; }
}

/// <summary>
/// Flat representation of all snapshot variants. Fields that do not apply to <see cref="Type"/> are null.
/// </summary>
public sealed record TimerSnapshot
{
    public static TimerSnapshot NotStarted => new() { Type = TimerType.NotStarted };

    public TimerType Type { get; set; }
    public string? CardId { get; set; }
    public bool? IsPaused { get; set; }

    public long? TimeLeftMs { get; set; }

    public int? CurrentInterval { get; set; }
    public long? CurrentIntervalTimeTotalMs { get; set; }
    public long? CurrentIntervalTimeLeftMs { get; set; }
    public TimerSettings? IntervalSettings { get; set; }

    public BusyBarSettings? BusyBarSettings { get; set; }

    [JsonIgnore]
    public bool IsActive => Type is TimerType.Infinite or TimerType.Simple or TimerType.Interval;
    [JsonIgnore]
    public bool IsRunning => IsActive && IsPaused != true;
}

/// <summary>
/// Timer settings: profile <c>timer_settings</c> and snapshot <c>interval_settings</c>.
/// Fields that do not apply to <see cref="Type"/> are null.
/// </summary>
public sealed record TimerSettings
{
    public TimerType Type { get; set; }
    public long? TotalTimeMs { get; set; }
    public long? IntervalWorkMs { get; set; }
    public long? IntervalRestMs { get; set; }
    public int? IntervalWorkCyclesCount { get; set; }
    public bool? IsAutostartEnabled { get; set; }

    public static TimerSettings Infinite() => new() { Type = TimerType.Infinite };

    public static TimerSettings Simple(TimeSpan total) =>
        new() { Type = TimerType.Simple, TotalTimeMs = (long)total.TotalMilliseconds };

    public static TimerSettings Interval(TimeSpan work, TimeSpan rest, int cycles, bool autostart) => new()
    {
        Type = TimerType.Interval,
        IntervalWorkMs = (long)work.TotalMilliseconds,
        IntervalRestMs = (long)rest.TotalMilliseconds,
        IntervalWorkCyclesCount = cycles,
        IsAutostartEnabled = autostart,
    };
}

public sealed record BusyBarSettings
{
    public string Theme { get; set; } = "busy";
    public bool ShowWorkPhaseOnly { get; set; }
    public bool TriggerSmartHome { get; set; } = true;

    /// <summary>The values the device substitutes when a snapshot has no bar settings.</summary>
    public static BusyBarSettings DeviceDefault => new();
}

/// <summary>Wire document of GET and PUT /api/busy/profiles/{slot}.</summary>
public sealed record BusyProfile
{
    public int SortOrder { get; set; }
    public string Title { get; set; } = "";
    public string Id { get; set; } = "";
    public TimerSettings TimerSettings { get; set; } = TimerSettings.Infinite();
    public BusyBarSettings BusyBarSettings { get; set; } = new();
    public long ProfileTimestampMs { get; set; }
}
