// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text.Json;
using Avalonia.Threading;
using BarUnleashed.Core.Json;
using BarUnleashed.Core.Models;
using BarUnleashed.Core.Timer;
using BarUnleashed.Link.Stream;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BarUnleashed.App.Services;

public enum TimerUiState { NoDevice, Idle, Running, Paused, PhaseEnded, SessionEnded }

/// <summary>
/// Timer state for the UI: follows snapshots from the live stream, ticks the countdown locally,
/// and sends commands through the Core <see cref="TimerService"/>.
/// </summary>
public sealed partial class TimerFacade : ObservableObject
{
    private readonly DeviceSession _session;
    private readonly DialogService _dialogs;
    private readonly DispatcherTimer _tick;
    private TimerController? _controller;
    private TimerService? _service;
    private BusySnapshotDocument _doc = new();
    private BusySnapshotDocument _deviceDoc = new();
    private bool _haveDoc;
    private TimerView? _previous;
    private int _lastRunningIndex = -1;
    private bool _stopRequested;
    private readonly Dictionary<string, TimeSpan> _simpleTotals = new(StringComparer.OrdinalIgnoreCase);
    private Func<TimerController, BusySnapshotDocument>? _lastStart;

    public TimerFacade(DeviceSession session, DialogService dialogs)
    {
        _session = session;
        _dialogs = dialogs;
        _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _tick.Tick += (_, _) => Recompute();
        _session.Connected += OnConnected;
        _session.Disconnected += OnDisconnected;
        _session.ChangeReceived += OnChange;
        _tick.Start();
    }

    [ObservableProperty] public partial TimerView View { get; private set; } = new();
    [ObservableProperty] public partial TimerUiState State { get; private set; } = TimerUiState.NoDevice;
    [ObservableProperty] public partial string RemainingText { get; private set; } = "";
    [ObservableProperty] public partial string UntilText { get; private set; } = "";
    [ObservableProperty] public partial double Progress { get; private set; }
    [ObservableProperty] public partial bool HasProgress { get; private set; }
    [ObservableProperty] public partial string PhaseLabel { get; private set; } = "";
    [ObservableProperty] public partial string CycleText { get; private set; } = "";
    [ObservableProperty] public partial bool PhaseEndedAfterWork { get; private set; }
    [ObservableProperty] public partial int CompletedCycle { get; private set; }
    [ObservableProperty] public partial bool IsCommandRunning { get; private set; }
    [ObservableProperty] public partial BusyProfile? BusyProfile { get; private set; }
    [ObservableProperty] public partial BusyProfile? CustomProfile { get; private set; }

    public bool IsActive => State is TimerUiState.Running or TimerUiState.Paused or TimerUiState.PhaseEnded;
    public bool IsInfinite => View.Type == TimerType.Infinite;
    public bool IsInterval => View.Type == TimerType.Interval;
    public TimerPhase Phase => View.Phase;

    public event EventHandler? Changed;

    private void OnConnected(object? sender, EventArgs e)
    {
        if (_session.Client is not { } client) return;
        _controller = new TimerController(_session.Clock);
        _service = new TimerService(client, _controller) { VerifyByReadBack = false };
        _haveDoc = false;
        _ = InitialReadAsync();
    }

    private void OnDisconnected(object? sender, EventArgs e)
    {
        _controller = null;
        _service = null;
        _haveDoc = false;
        _doc = new BusySnapshotDocument();
        _deviceDoc = _doc;
        _previous = null;
        Recompute();
    }

    private async Task InitialReadAsync()
    {
        var service = _service;
        if (service is null) return;
        var live = _session.Live;
        if (live.TimerJson is { } json) ApplySnapshotJson(json);
        else
        {
            var doc = await _session.RunAsync((_, ct) => service.RefreshAsync(ct), toastErrors: false);
            if (doc is not null && ReferenceEquals(service, _service)) ApplySnapshot(doc);
        }
        if (live.TimerProfiles is { } profiles) ApplyProfiles(profiles);
        await RefreshProfilesAsync();
    }

    public async Task RefreshProfilesAsync()
    {
        if (_session.Capabilities is { TimerProfiles: false }) return;
        var busy = await _session.RunAsync((c, ct) => c.Timer.GetProfileAsync(ProfileSlot.Busy, ct), toastErrors: false);
        var custom = await _session.RunAsync((c, ct) => c.Timer.GetProfileAsync(ProfileSlot.Custom, ct), toastErrors: false);
        if (busy is not null) { BusyProfile = busy; _controller?.ObserveProfile(ProfileSlot.Busy, busy); }
        if (custom is not null) { CustomProfile = custom; _controller?.ObserveProfile(ProfileSlot.Custom, custom); }
    }

    private void OnChange(object? sender, StateChange change)
    {
        switch (change)
        {
            case TimerChanged t: ApplySnapshotJson(t.Json); break;
            case TimerProfilesChanged p: ApplyProfiles(p.Profiles); break;
        }
    }

    private void ApplySnapshotJson(string json)
    {
        try
        {
            if (JsonSerializer.Deserialize(json, BusyBarJsonContext.Default.BusySnapshotDocument) is { } doc) ApplySnapshot(doc);
        }
        catch (JsonException) { /* ignore a malformed snapshot, the next one replaces it */ }
    }

    private void ApplySnapshot(BusySnapshotDocument doc)
    {
        if (_haveDoc && doc.SnapshotTimestampMs < _deviceDoc.SnapshotTimestampMs) return;
        _controller?.Observe(doc);
        _deviceDoc = doc;
        _doc = doc;
        _haveDoc = true;
        Recompute();
    }

    private void ApplyProfiles(IReadOnlyList<TimerProfileJson> profiles)
    {
        foreach (var p in profiles)
        {
            try
            {
                if (JsonSerializer.Deserialize(p.Json, BusyBarJsonContext.Default.BusyProfile) is not { } profile) continue;
                if (p.Slot.Equals("busy", StringComparison.OrdinalIgnoreCase)) { BusyProfile = profile; _controller?.ObserveProfile(ProfileSlot.Busy, profile); }
                else if (p.Slot.Equals("custom", StringComparison.OrdinalIgnoreCase)) { CustomProfile = profile; _controller?.ObserveProfile(ProfileSlot.Custom, profile); }
            }
            catch (JsonException) { }
        }
    }

    private void Recompute()
    {
        if (!_session.IsConnected || !_haveDoc)
        {
            View = new TimerView();
            SetState(_session.IsConnected ? TimerUiState.Idle : TimerUiState.NoDevice);
            RemainingText = UntilText = PhaseLabel = CycleText = "";
            Progress = 0;
            Changed?.Invoke(this, EventArgs.Empty);
            return;
        }

        var v = TimerCountdown.Compute(_doc, _session.Clock);
        var prev = _previous;
        _previous = v;
        View = v;

        if (v.IsActive)
        {
            _stopRequested = false;
            if (v.IsPaused && v.Type == TimerType.Interval && v.IntervalIndex is { } idx && idx > _lastRunningIndex && _lastRunningIndex >= 0
                && v.Remaining is { } rem && v.PhaseTotal is { } tot && tot - rem < TimeSpan.FromSeconds(1.5))
            {
                PhaseEndedAfterWork = idx % 2 == 1;
                CompletedCycle = TimerStateMachine.WorkCycleOf(idx - 1);
                SetState(TimerUiState.PhaseEnded);
            }
            else
            {
                if (!v.IsPaused) _lastRunningIndex = v.IntervalIndex ?? 0;
                SetState(v.IsPaused ? TimerUiState.Paused : TimerUiState.Running);
            }
        }
        else
        {
            var endedNaturally = v.FinishedSinceSnapshot
                || (prev is { IsActive: true, IsPaused: false } && prev.Remaining is { } pr && pr <= TimeSpan.FromSeconds(2.5));
            if (State == TimerUiState.SessionEnded) { }
            else if (!_stopRequested && endedNaturally) SetState(TimerUiState.SessionEnded);
            else SetState(TimerUiState.Idle);
            _lastRunningIndex = -1;
        }

        RemainingText = v.Type == TimerType.Infinite ? "" : v.RemainingText;
        UntilText = v.PhaseEndsAt is { } end
            ? string.Format(CultureInfo.CurrentCulture, Strings.TimerUntil, _session.Clock.ToPcTime(end.ToUnixTimeMilliseconds()).ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture))
            : "";
        var simpleTotal = SimpleTotalFor(v.CardId);
        HasProgress = v.Progress is not null || (v.Type == TimerType.Simple && simpleTotal is not null);
        Progress = v.Progress ?? (v.Type == TimerType.Simple && simpleTotal is { } st && v.Remaining is { } r && st > TimeSpan.Zero
            ? Math.Clamp(1 - r / st, 0, 1)
            : 0);
        PhaseLabel = v.Type switch
        {
            TimerType.Interval => v.Phase == TimerPhase.Rest ? Strings.TimerPhaseRest : Strings.TimerPhaseWork,
            TimerType.Simple or TimerType.Infinite => Strings.TimerPhaseBusy,
            _ => "",
        };
        CycleText = v is { Type: TimerType.Interval, WorkCycle: { } wc, TotalCycles: { } tc }
            ? string.Format(CultureInfo.CurrentCulture, Strings.TimerCycleOf, wc, tc)
            : "";
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(IsInfinite));
        OnPropertyChanged(nameof(IsInterval));
        OnPropertyChanged(nameof(Phase));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void SetState(TimerUiState s)
    {
        if (State != s) State = s;
    }

    private TimeSpan? SimpleTotalFor(string? cardId)
    {
        if (cardId is null) return null;
        if (_simpleTotals.TryGetValue(cardId, out var t)) return t;
        foreach (var p in new[] { BusyProfile, CustomProfile })
            if (p is { TimerSettings: { Type: TimerType.Simple, TotalTimeMs: { } ms } } && string.Equals(p.Id, cardId, StringComparison.OrdinalIgnoreCase))
                return TimeSpan.FromMilliseconds(ms);
        return null;
    }

    public Task StartSimpleAsync(TimeSpan duration, BusyBarSettings? bar = null) => StartAsync(c => c.StartSimple(duration, null, bar));

    public Task StartIntervalAsync(TimerSettings settings, BusyBarSettings? bar = null) =>
        StartAsync(c => c.StartInterval(settings, null, bar));

    public Task StartInfiniteAsync(BusyBarSettings? bar = null) => StartAsync(c => c.StartInfinite(null, bar));

    public Task StartProfileAsync(ProfileSlot slot)
    {
        var profile = slot == ProfileSlot.Busy ? BusyProfile : CustomProfile;
        if (profile is null)
            return StartAsync(c => c.StartInfinite(null, new BusyBarSettings { Theme = slot == ProfileSlot.Busy ? TimerLimits.DefaultBusyTheme : TimerLimits.DefaultCustomTheme }));
        return StartAsync(c => c.StartProfile(profile));
    }

    private Task StartAsync(Func<TimerController, BusySnapshotDocument> build)
    {
        build = WithSimpleTotal(build);
        _lastStart = build;
        _stopRequested = false;
        if (State == TimerUiState.SessionEnded) SetState(TimerUiState.Idle);
        return ExecuteAsync((c, _) => build(c));
    }

    public Task PauseAsync() => ExecuteAsync((c, cur) => c.Pause(cur));
    public Task ResumeAsync() => ExecuteAsync((c, cur) => c.Resume(cur));
    public Task TogglePauseAsync() => ExecuteAsync((c, cur) => c.TogglePause(cur));
    public Task SkipAsync() => ExecuteAsync((c, cur) => c.Skip(cur));
    public Task RestartPhaseAsync() => ExecuteAsync((c, cur) => c.RestartPhase(cur, SimpleTotalFor(cur.Snapshot.CardId)));

    private Func<TimerController, BusySnapshotDocument> WithSimpleTotal(Func<TimerController, BusySnapshotDocument> build) => c =>
    {
        var doc = build(c);
        if (doc.Snapshot is { Type: TimerType.Simple, CardId: { } id, TimeLeftMs: { } ms }) _simpleTotals[id] = TimeSpan.FromMilliseconds(ms);
        return doc;
    };
    public Task AddTimeAsync(TimeSpan extra) => ExecuteAsync((c, cur) => c.AddTime(cur, extra));

    public Task StopAsync()
    {
        _stopRequested = true;
        return ExecuteAsync((c, cur) => c.Stop(cur));
    }

    public void Finish()
    {
        _stopRequested = true;
        SetState(TimerUiState.Idle);
        Recompute();
    }

    public Task RunAgainAsync()
    {
        var start = _lastStart;
        SetState(TimerUiState.Idle);
        return start is null ? StartProfileAsync(ProfileSlot.Busy) : StartAsync(start);
    }

    /// <summary>Writes a hand-built snapshot (used by the screenshot demos and the advanced console).</summary>
    public Task SendRawAsync(Func<TimerController, BusySnapshotDocument> build) => ExecuteAsync((c, _) => build(c));

    public async Task<BusyProfile?> SaveProfileAsync(ProfileSlot slot, BusyProfile profile)
    {
        var service = _service;
        if (service is null) { _dialogs.ShowToast(Strings.ErrorNoDevice, ToastKind.Warning); return null; }
        try
        {
            IsCommandRunning = true;
            var stored = await service.SaveProfileAsync(slot, profile, _session.SessionToken);
            if (slot == ProfileSlot.Busy) BusyProfile = stored; else CustomProfile = stored;
            return stored;
        }
        catch (TimerTimestampException)
        {
            ShowClockProblem();
            return null;
        }
        catch (Exception ex)
        {
            _dialogs.ShowError(ex);
            return null;
        }
        finally
        {
            IsCommandRunning = false;
        }
    }

    private async Task ExecuteAsync(Func<TimerController, BusySnapshotDocument, BusySnapshotDocument> build)
    {
        var service = _service;
        var controller = _controller;
        if (service is null || controller is null || !_session.IsConnected)
        {
            _dialogs.ShowToast(Strings.TimerNoDevice, ToastKind.Warning);
            return;
        }
        var ct = _session.SessionToken;
        IsCommandRunning = true;
        try
        {
            var streamLive = _session.StreamState == StreamConnectionState.Connected && _haveDoc;
            var current = streamLive ? TimerCountdown.Compute(_doc, _session.Clock).Projected : await service.RefreshAsync(ct);
            if (!streamLive) ApplySnapshot(current);
            var doc = build(controller, current);
            await service.SendAsync(doc, ct);
            _doc = doc;
            _haveDoc = true;
            Recompute();
            if (!await WaitForAdoptionAsync(service, doc, ct))
            {
                _doc = _deviceDoc;
                Recompute();
                ShowClockProblem();
            }
        }
        catch (TimerTimestampException)
        {
            ShowClockProblem();
        }
        catch (Exception ex)
        {
            _dialogs.ShowError(ex);
        }
        finally
        {
            IsCommandRunning = false;
        }
    }

    private async Task<bool> WaitForAdoptionAsync(TimerService service, BusySnapshotDocument sent, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2.5);
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(150, ct);
            if (_deviceDoc.SnapshotTimestampMs >= sent.SnapshotTimestampMs) return true;
        }
        var read = await service.RefreshAsync(ct);
        ApplySnapshot(read);
        return read.SnapshotTimestampMs >= sent.SnapshotTimestampMs && read.Snapshot.Type == sent.Snapshot.Type;
    }

    private void ShowClockProblem() =>
        _dialogs.ShowToast(Strings.TimerNotConfirmed, ToastKind.Warning, Strings.BannerClockAction, () => _ = _session.SetDeviceClockAsync());
}
