// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Models;
using BarUnleashed.Core.Timer;

namespace BarUnleashed.Automation.TimerControl;

public enum TimerAction { Start, Pause, Resume, Stop }

public sealed record TimerStartOptions
{
    /// <summary>Simple countdown length. Null runs the BUSY profile stored on the bar.</summary>
    public TimeSpan? Duration { get; init; }
    public ProfileSlot Profile { get; init; } = ProfileSlot.Busy;
}

public sealed record TimerState(bool Active, bool Paused, string Type, string? Remaining, string Phase);

/// <summary>Timer access used by the webhook API and presence rules. The app can supply its own (sharing its TimerService).</summary>
public interface IAutomationTimer
{
    Task<TimerState?> GetStateAsync(CancellationToken ct);
    Task<bool> RunAsync(TimerAction action, TimerStartOptions? start, CancellationToken ct);
}

/// <summary>
/// Default implementation on top of Core's <see cref="TimerService"/>. Measures the clock offset of each new client once,
/// unless the app supplies its own device clock.
/// </summary>
public sealed class BarTimerControl(Func<IBusyBarClient?> clientProvider, Func<IDeviceClock?>? clockProvider = null) : IAutomationTimer
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IBusyBarClient? _client;
    private TimerService? _service;
    private IDeviceClock? _clock;

    private async Task<(TimerService Service, IDeviceClock Clock)?> GetServiceAsync(CancellationToken ct)
    {
        var client = clientProvider();
        if (client is null) return null;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(client, _client) || _service is null || _clock is null)
            {
                var clock = clockProvider?.Invoke();
                if (clock is null)
                {
                    var dc = new DeviceClock();
                    dc.Apply(await ClockSync.MeasureAsync(client.Time, ct: ct).ConfigureAwait(false));
                    clock = dc;
                }
                _clock = clock;
                _service = new TimerService(client, new TimerController(clock));
                _client = client;
            }
            return (_service, _clock);
        }
        finally { _gate.Release(); }
    }

    public async Task<TimerState?> GetStateAsync(CancellationToken ct)
    {
        var s = await GetServiceAsync(ct).ConfigureAwait(false);
        if (s is null) return null;
        var doc = await s.Value.Service.RefreshAsync(ct).ConfigureAwait(false);
        var v = TimerCountdown.Compute(doc, s.Value.Clock);
        return new TimerState(v.IsActive, v.IsPaused, v.Type.ToString(), v.Remaining is null ? null : v.RemainingText, v.Phase.ToString());
    }

    public async Task<bool> RunAsync(TimerAction action, TimerStartOptions? start, CancellationToken ct)
    {
        var s = await GetServiceAsync(ct).ConfigureAwait(false);
        if (s is null) return false;
        var svc = s.Value.Service;
        var r = action switch
        {
            TimerAction.Start when start?.Duration is { } d => await svc.StartSimpleAsync(d, ct: ct).ConfigureAwait(false),
            TimerAction.Start => await svc.StartProfileAsync(start?.Profile ?? ProfileSlot.Busy, ct).ConfigureAwait(false),
            TimerAction.Pause => await svc.PauseAsync(ct).ConfigureAwait(false),
            TimerAction.Resume => await svc.ResumeAsync(ct).ConfigureAwait(false),
            _ => await svc.StopAsync(ct).ConfigureAwait(false),
        };
        return r.Confirmed;
    }
}
