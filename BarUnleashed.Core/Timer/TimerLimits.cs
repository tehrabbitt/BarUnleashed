// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Core.Timer;

/// <summary>Firmware limits and defaults of the BUSY timer.</summary>
public static class TimerLimits
{
    public static readonly TimeSpan SimpleMin = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan SimpleMax = TimeSpan.FromHours(24);
    public static readonly TimeSpan SimpleDefault = TimeSpan.FromMinutes(20);

    public static readonly TimeSpan IntervalPhaseMin = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan IntervalPhaseMax = TimeSpan.FromHours(8);
    public static readonly TimeSpan WorkDefault = TimeSpan.FromMinutes(20);
    public static readonly TimeSpan RestDefault = TimeSpan.FromMinutes(5);

    public const int CyclesMin = 2;
    public const int CyclesMax = 35;
    public const int CyclesDefault = 3;

    /// <summary>Step used by the device's own pickers. Not enforced by the API.</summary>
    public static readonly TimeSpan DeviceStep = TimeSpan.FromMinutes(5);

    public const int MaxCurrentInterval = 68;
    public const long MaxSnapshotTimeLeftMs = 24L * 60 * 60 * 1000;
    public const long MaxIntervalTimeMs = 8L * 60 * 60 * 1000;

    /// <summary>A snapshot stamped more than this far ahead of the device clock is rejected with 400.</summary>
    public const long MaxFutureMs = 60_000;

    public const int MaxTitleBytes = 128;
    public const int MaxThemeLength = 64;
    public const int CardIdLength = 36;

    public const string DefaultBusyTheme = "busy";
    public const string DefaultCustomTheme = "keep_out";

    /// <summary>Themes shipped with the firmware. Custom themes may exist on a device.</summary>
    public static IReadOnlyList<string> StockThemes { get; } =
    [
        "busy", "back_soon", "booked", "chill_time", "coding", "dnd", "flow", "keep_out",
        "low_social_battery", "lunch", "meeting", "on_air", "on_call",
    ];
}
