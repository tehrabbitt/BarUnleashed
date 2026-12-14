// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Core.Api;

namespace BarUnleashed.Core.Timer;

/// <summary>Source of "now" on the device's clock, in Unix milliseconds.</summary>
public interface IDeviceClock
{
    long NowUnixMs();
}

/// <summary>PC clock corrected by a measured offset (device minus PC).</summary>
public sealed class DeviceClock(TimeProvider? timeProvider = null) : IDeviceClock
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private long _offsetMs;

    /// <summary>Device clock minus PC clock.</summary>
    public TimeSpan Offset
    {
        get => TimeSpan.FromMilliseconds(Interlocked.Read(ref _offsetMs));
        set => Interlocked.Exchange(ref _offsetMs, (long)value.TotalMilliseconds);
    }

    public long PcNowUnixMs() => _time.GetUtcNow().ToUnixTimeMilliseconds();

    public long NowUnixMs() => PcNowUnixMs() + Interlocked.Read(ref _offsetMs);

    public DateTimeOffset Now => DateTimeOffset.FromUnixTimeMilliseconds(NowUnixMs());

    /// <summary>Converts a device timestamp to PC wall clock time, for display.</summary>
    public DateTimeOffset ToPcTime(long deviceUnixMs) => DateTimeOffset.FromUnixTimeMilliseconds(deviceUnixMs - Interlocked.Read(ref _offsetMs));

    public void Apply(ClockOffsetSample sample) => Offset = sample.Offset;
}

/// <summary>One measurement of the device clock against the PC clock.</summary>
public sealed record ClockOffsetSample(TimeSpan Offset, TimeSpan RoundTrip, DateTimeOffset DeviceTime)
{
    /// <summary>
    /// Builds a sample from a GET /api/time reply. The device reports whole seconds (truncated), so half a second
    /// is added to centre the estimate; the PC reference is the midpoint of the request.
    /// </summary>
    public static ClockOffsetSample FromExchange(DateTimeOffset deviceTime, DateTimeOffset pcSent, DateTimeOffset pcReceived)
    {
        var rtt = pcReceived - pcSent;
        if (rtt < TimeSpan.Zero) rtt = TimeSpan.Zero;
        var pcMid = pcSent + rtt / 2;
        var deviceMid = deviceTime + TimeSpan.FromMilliseconds(500);
        return new ClockOffsetSample(deviceMid - pcMid, rtt, deviceTime);
    }

    /// <summary>Uncertainty of the estimate: half a second of truncation plus half the round trip.</summary>
    public TimeSpan Uncertainty => TimeSpan.FromMilliseconds(500) + RoundTrip / 2;

    public bool IsWithin(TimeSpan tolerance) => Offset.Duration() <= tolerance;
}

public static class ClockSync
{
    /// <summary>Recommended tolerance before offering to set the device clock.</summary>
    public static readonly TimeSpan DefaultTolerance = TimeSpan.FromSeconds(3);

    /// <summary>Reads GET /api/time several times and returns the sample with the shortest round trip.</summary>
    public static async Task<ClockOffsetSample> MeasureAsync(ITimeApi time, TimeProvider? timeProvider = null, int samples = 3, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(time);
        var tp = timeProvider ?? TimeProvider.System;
        ClockOffsetSample? best = null;
        for (var i = 0; i < Math.Max(1, samples); i++)
        {
            var sent = tp.GetUtcNow();
            var deviceTime = await time.GetDeviceTimeAsync(ct).ConfigureAwait(false);
            var received = tp.GetUtcNow();
            var s = ClockOffsetSample.FromExchange(deviceTime, sent, received);
            if (best is null || s.RoundTrip < best.RoundTrip) best = s;
        }
        return best!;
    }

    /// <summary>Sets the device clock to the PC's UTC time (POST /api/time/timestamp).</summary>
    public static Task SetDeviceTimeToPcAsync(ITimeApi time, TimeProvider? timeProvider = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(time);
        // The wire format has whole seconds; adding half a second turns truncation into rounding.
        var now = (timeProvider ?? TimeProvider.System).GetUtcNow().AddMilliseconds(500);
        return time.SetAsync(now, ct);
    }
}
