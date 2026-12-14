// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Automation.Notifications;

public enum TimerSessionPolicy
{
    /// <summary>Keep everything queued until the session ends (durations start when the message is actually shown).</summary>
    Hold,
    /// <summary>Drop timed messages that arrive or wait during a session; messages with duration 0 are still held.</summary>
    Drop,
}

public enum EndBehavior
{
    /// <summary>Remove our drawing; the bar shows whatever its running app draws underneath.</summary>
    Clear,
    /// <summary>Remove our drawing, then call <see cref="PresenterOptions.RestoreAsync"/> so the app can put its own status back.</summary>
    Restore,
}

public enum EnqueueStatus { Queued, Replaced, Invalid, RateLimited, QueueFull, Dropped }

public sealed record EnqueueResult(EnqueueStatus Status, string? Id, IReadOnlyList<string> Errors)
{
    public bool Accepted => Status is EnqueueStatus.Queued or EnqueueStatus.Replaced;
}

public enum NotificationState { Queued, Showing, Held }

public sealed record NotificationInfo(string Id, string? Title, string? Text, int Priority, bool Sticky, NotificationState State,
    DateTimeOffset EnqueuedAt, DateTimeOffset? EndsAt);

public sealed record PresenterStatus(bool Connected, string? ActiveId, bool HeldByTimer, bool HeldByPriority, int QueueLength,
    string? LastError, DateTimeOffset? LastErrorAt);

public sealed record PresenterOptions
{
    public RenderOptions Render { get; init; } = new();
    public TimeSpan DefaultDuration { get; init; } = TimeSpan.FromSeconds(8);
    public TimeSpan MaxQueueAge { get; init; } = TimeSpan.FromMinutes(10);
    public int MaxQueueLength { get; init; } = 50;
    /// <summary>Accepted notifications per minute (token bucket). Replacements count too.</summary>
    public int MaxPerMinute { get; init; } = 30;
    /// <summary>Minimum gap between two draw requests.</summary>
    public TimeSpan MinDrawInterval { get; init; } = TimeSpan.FromMilliseconds(400);
    /// <summary>Device side element timeout for long or sticky messages; the presenter renews it at half time.</summary>
    public TimeSpan Lease { get; init; } = TimeSpan.FromSeconds(60);
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(5);
    public TimerSessionPolicy TimerPolicy { get; init; } = TimerSessionPolicy.Hold;
    public EndBehavior EndBehavior { get; init; } = EndBehavior.Clear;
    public Func<IBusyBarClient, CancellationToken, Task>? RestoreAsync { get; init; }
    public bool PlaySounds { get; init; } = true;
}

/// <summary>
/// Queue of notifications shown on whichever bar is connected. Highest priority first, then timed before sticky, then
/// arrival order. Survives disconnects: the queue stays and the current message is redrawn on the next device.
/// </summary>
public sealed class NotificationPresenter : IAsyncDisposable
{
    private sealed class Entry
    {
        public required string Id { get; init; }
        public required BarNotification N { get; set; }
        public required long Seq { get; init; }
        public DateTimeOffset EnqueuedAt { get; set; }
        public int Version { get; set; }
        public bool Shown { get; set; }
        public bool Announced { get; set; }
        public DateTimeOffset? EndsAt { get; set; }
        public TimeSpan? Remaining { get; set; }
        public bool Sticky => N.IsSticky;
    }

    private readonly Func<IBusyBarClient?> _clientProvider;
    private readonly IClock _clock;
    private readonly ITimerSessionProbe _timerProbe;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _io = new(1, 1);
    private readonly SemaphoreSlim _signal = new(0, int.MaxValue);
    private readonly List<Entry> _entries = [];
    private readonly TokenBucket _bucket;
    private readonly HashSet<string> _uploaded = new(StringComparer.Ordinal);
    private long _seq;
    private long _autoId;

    private Entry? _active;
    private IBusyBarClient? _drawnClient;
    private string? _drawnId;
    private int _drawnVersion;
    private List<string> _drawnElements = [];
    private DateTimeOffset _leaseRenewAt;
    private DateTimeOffset _lastDrawAt = DateTimeOffset.MinValue;
    private DateTimeOffset _retryAt = DateTimeOffset.MinValue;
    private bool? _timerHint;
    private bool _heldByTimer;
    private bool _heldByPriority;
    private bool _connected;
    private string? _lastError;
    private DateTimeOffset? _lastErrorAt;

    private CancellationTokenSource? _loopCts;
    private Task? _loop;

    public NotificationPresenter(Func<IBusyBarClient?> clientProvider, PresenterOptions? options = null, IClock? clock = null,
        ITimerSessionProbe? timerProbe = null)
    {
        _clientProvider = clientProvider ?? throw new ArgumentNullException(nameof(clientProvider));
        Options = options ?? new PresenterOptions();
        _clock = clock ?? SystemClock.Instance;
        _timerProbe = timerProbe ?? new SnapshotTimerSessionProbe(_clock);
        _bucket = new TokenBucket(Math.Max(1, Options.MaxPerMinute), TimeSpan.FromMinutes(1), _clock);
    }

    public PresenterOptions Options { get; }

    /// <summary>Raised after the queue or display state changed. May fire on a background thread.</summary>
    public event EventHandler? Changed;

    public bool IsRunning => _loop is { IsCompleted: false };

    public EnqueueResult Enqueue(BarNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);
        var errors = notification.Validate();
        if (errors.Count > 0) return new EnqueueResult(EnqueueStatus.Invalid, notification.Id, errors);
        if (notification.Image is not null)
        {
            try { PngDecoder.DecodeBase64(notification.Image); }
            catch (ImageDecodeException ex) { return new EnqueueResult(EnqueueStatus.Invalid, notification.Id, [ex.Message]); }
        }

        EnqueueResult result;
        lock (_gate)
        {
            var existing = notification.Id is null ? null : _entries.FirstOrDefault(e => e.Id == notification.Id);
            if (existing is null && _entries.Count >= Options.MaxQueueLength)
                return new EnqueueResult(EnqueueStatus.QueueFull, notification.Id, ["The queue is full."]);
            if (!_bucket.TryTake())
                return new EnqueueResult(EnqueueStatus.RateLimited, notification.Id, ["Too many notifications; try again shortly."]);
            if (_heldByTimer && Options.TimerPolicy == TimerSessionPolicy.Drop && !notification.IsSticky)
                return new EnqueueResult(EnqueueStatus.Dropped, notification.Id, ["A timer session is running and the policy drops messages."]);

            var now = _clock.UtcNow;
            if (existing is not null)
            {
                existing.N = notification;
                existing.Version++;
                existing.EnqueuedAt = now;
                existing.Shown = false;
                existing.Announced = false;
                existing.EndsAt = null;
                existing.Remaining = null;
                result = new EnqueueResult(EnqueueStatus.Replaced, existing.Id, []);
            }
            else
            {
                var id = notification.Id ?? $"n{Interlocked.Increment(ref _autoId)}";
                _entries.Add(new Entry { Id = id, N = notification, Seq = ++_seq, EnqueuedAt = now });
                result = new EnqueueResult(EnqueueStatus.Queued, id, []);
            }
        }
        Kick();
        return result;
    }

    public bool Dismiss(string id)
    {
        bool removed;
        lock (_gate) removed = _entries.RemoveAll(e => e.Id == id) > 0;
        if (removed) Kick();
        return removed;
    }

    public int Clear()
    {
        int n;
        lock (_gate)
        {
            n = _entries.Count;
            _entries.Clear();
        }
        Kick();
        return n;
    }

    public bool Contains(string id)
    {
        lock (_gate) return _entries.Any(e => e.Id == id);
    }

    public IReadOnlyList<NotificationInfo> GetQueue()
    {
        lock (_gate)
        {
            return Ordered().Select(e => new NotificationInfo(e.Id, e.N.Title, e.N.Text, e.N.Priority, e.Sticky,
                    e == _active && _drawnId == e.Id ? NotificationState.Showing
                    : (_heldByTimer || _heldByPriority) && e == _active ? NotificationState.Held : NotificationState.Queued,
                    e.EnqueuedAt, e.EndsAt))
                .ToList();
        }
    }

    public PresenterStatus GetStatus()
    {
        lock (_gate)
            return new PresenterStatus(_connected, _drawnId, _heldByTimer, _heldByPriority, _entries.Count, _lastError, _lastErrorAt);
    }

    /// <summary>Push timer session state from the state stream (true, false) or go back to polling the device (null).</summary>
    public void SetTimerSessionHint(bool? active)
    {
        lock (_gate) _timerHint = active;
        if (_timerProbe is SnapshotTimerSessionProbe p) p.Invalidate();
        Kick();
    }

    public void Start()
    {
        if (IsRunning) return;
        _loopCts = new CancellationTokenSource();
        var ct = _loopCts.Token;
        _loop = Task.Run(() => RunLoopAsync(ct), CancellationToken.None);
    }

    public async Task StopAsync(bool clearDevice = true)
    {
        if (_loopCts is null) return;
        _loopCts.Cancel();
        try { if (_loop is not null) await _loop.ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        _loopCts.Dispose();
        _loopCts = null;
        _loop = null;
        if (clearDevice) await ClearDeviceAsync(CancellationToken.None).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _io.Dispose();
        _signal.Dispose();
    }

    private void Kick()
    {
        try { _signal.Release(); } catch (ObjectDisposedException) { }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TimeSpan wait;
            try { wait = await TickAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                RecordError(ex.Message);
                wait = Options.RetryDelay;
            }
            try { await _signal.WaitAsync(wait, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            while (_signal.CurrentCount > 0 && _signal.Wait(0)) { }
        }
    }

    private IEnumerable<Entry> Ordered() =>
        _entries.OrderByDescending(e => e.N.Priority).ThenBy(e => e.Sticky ? 1 : 0).ThenBy(e => e.Seq);

    private TimeSpan DurationOf(Entry e) =>
        e.N.Duration is { } d ? TimeSpan.FromSeconds(d) : Options.DefaultDuration;

    /// <summary>Runs one scheduling step and returns how long to wait before the next one. Public for tests and manual pumping.</summary>
    public async Task<TimeSpan> TickAsync(CancellationToken ct = default)
    {
        await _io.WaitAsync(ct).ConfigureAwait(false);
        try { return await TickCoreAsync(ct).ConfigureAwait(false); }
        finally { _io.Release(); }
    }

    private async Task<TimeSpan> TickCoreAsync(CancellationToken ct)
    {
        var now = _clock.UtcNow;
        Entry? desired;
        var changed = false;
        lock (_gate)
        {
            changed |= _entries.RemoveAll(e =>
                (e.EndsAt is { } end && end <= now) ||
                (!e.Shown && now - e.EnqueuedAt > (e.N.Ttl is { } ttl ? TimeSpan.FromSeconds(ttl) : Options.MaxQueueAge))) > 0;
            if (_heldByTimer && Options.TimerPolicy == TimerSessionPolicy.Drop)
                changed |= _entries.RemoveAll(e => !e.Sticky) > 0;

            desired = Ordered().FirstOrDefault();
            if (_active is not null && _active != desired && _entries.Contains(_active) && _active.EndsAt is { } activeEnd)
            {
                _active.Remaining = activeEnd - now;
                _active.EndsAt = null;
                _active.Shown = false;
            }
            _active = desired;
        }
        if (changed) Changed?.Invoke(this, EventArgs.Empty);

        var client = _clientProvider();
        if (client is null)
        {
            SetConnected(false);
            lock (_gate) { _drawnClient = null; _drawnId = null; _drawnElements = []; }
            return NextWait(now, Options.RetryDelay);
        }
        SetConnected(true);
        if (!ReferenceEquals(client, _drawnClient))
        {
            lock (_gate)
            {
                _drawnClient = client;
                _drawnId = null;
                _drawnElements = [];
                _uploaded.Clear();
            }
        }

        if (now < _retryAt) return NextWait(now, _retryAt - now);

        if (desired is null)
        {
            if (_drawnId is not null || _drawnElements.Count > 0) await ClearDeviceAsync(ct).ConfigureAwait(false);
            SetHeld(false, false);
            return NextWait(now, TimeSpan.FromSeconds(30));
        }

        var needsDraw = _drawnId != desired.Id || _drawnVersion != desired.Version || now >= _leaseRenewAt;
        if (!needsDraw && !_heldByTimer && !_heldByPriority) return NextWait(now, TimeSpan.FromSeconds(30));

        if (now - _lastDrawAt < Options.MinDrawInterval) return NextWait(now, Options.MinDrawInterval - (now - _lastDrawAt));

        bool timerActive;
        try { timerActive = await IsTimerActiveAsync(client, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is BusyBarConnectionException or BusyBarTimeoutException or BusyBarApiException)
        {
            return Fail(now, ex.Message);
        }
        if (timerActive)
        {
            SetHeld(true, false);
            lock (_gate) { _drawnId = null; _drawnElements = []; }
            if (Options.TimerPolicy == TimerSessionPolicy.Drop)
            {
                bool dropped;
                lock (_gate) dropped = _entries.RemoveAll(e => !e.Sticky) > 0;
                if (dropped) Changed?.Invoke(this, EventArgs.Empty);
            }
            return NextWait(now, Options.RetryDelay);
        }

        return await DrawAsync(client, desired, now, ct).ConfigureAwait(false);
    }

    private async Task<bool> IsTimerActiveAsync(IBusyBarClient client, CancellationToken ct)
    {
        bool? hint;
        lock (_gate) hint = _timerHint;
        return hint ?? await _timerProbe.IsSessionActiveAsync(client, ct).ConfigureAwait(false);
    }

    private async Task<TimeSpan> DrawAsync(IBusyBarClient client, Entry entry, DateTimeOffset now, CancellationToken ct)
    {
        var firstShow = !entry.Shown;
        var remaining = entry.Sticky ? (TimeSpan?)null : entry.Remaining ?? DurationOf(entry);
        if (!firstShow && entry.EndsAt is { } end) remaining = end - now;

        var lease = Options.Lease;
        var timeoutSeconds = remaining is { } r && r < lease
            ? (int)Math.Ceiling(r.TotalSeconds) + 2
            : (int)Math.Ceiling(lease.TotalSeconds);

        RenderPlan plan;
        try { plan = NotificationRenderer.Render(entry.N, Options.Render, timeoutSeconds); }
        catch (ImageDecodeException ex)
        {
            DropEntry(entry, "Image could not be decoded: " + ex.Message);
            return TimeSpan.Zero;
        }
        if (entry.Announced) plan.Draw.LedNotificationColor = null;

        try
        {
            foreach (var up in plan.Uploads)
            {
                if (_uploaded.Contains(up.FileName)) continue;
                using var ms = new MemoryStream(up.Content, writable: false);
                await client.Assets.UploadAsync(Options.Render.ApplicationName, up.FileName, ms, up.Content.Length, null, ct).ConfigureAwait(false);
                _uploaded.Add(up.FileName);
            }
            await client.Assets.DrawAsync(plan.Draw, ct).ConfigureAwait(false);
        }
        catch (BusyBarApiException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
        {
            _lastDrawAt = now;
            if (_timerProbe is SnapshotTimerSessionProbe p) p.Invalidate();
            bool timer;
            try { timer = await IsTimerActiveAsync(client, ct).ConfigureAwait(false); }
            catch (Exception probeEx) when (probeEx is BusyBarConnectionException or BusyBarTimeoutException or BusyBarApiException) { timer = false; }
            SetHeld(timer, !timer);
            lock (_gate) { _drawnId = null; _drawnElements = []; }
            if (!timer) RecordError("The bar refused the drawing: another app is drawing at a higher priority.");
            return NextWait(now, Options.RetryDelay);
        }
        catch (BusyBarApiException ex) when (ex.StatusCode == HttpStatusCode.BadRequest)
        {
            _lastDrawAt = now;
            DropEntry(entry, "The bar rejected the notification: " + (ex.Error ?? "Bad Request"));
            return TimeSpan.Zero;
        }
        catch (Exception ex) when (ex is BusyBarConnectionException or BusyBarTimeoutException or BusyBarApiException)
        {
            _lastDrawAt = now;
            lock (_gate) { _drawnClient = null; _drawnId = null; _drawnElements = []; }
            return Fail(now, ex.Message);
        }

        _lastDrawAt = now;
        var stale = _drawnElements.Except(plan.ElementIds).ToList();
        if (stale.Count > 0)
        {
            try { await client.Assets.ClearDrawAsync(Options.Render.ApplicationName, stale, ct).ConfigureAwait(false); }
            catch (BusyBarApiException) { }
            catch (Exception ex) when (ex is BusyBarConnectionException or BusyBarTimeoutException) { }
        }

        lock (_gate)
        {
            _drawnId = entry.Id;
            _drawnVersion = entry.Version;
            _drawnElements = plan.ElementIds.ToList();
            if (firstShow)
            {
                entry.Shown = true;
                entry.EndsAt = remaining is { } rem ? now + rem : null;
                entry.Remaining = null;
            }
            var renewIn = TimeSpan.FromSeconds(Math.Max(1, timeoutSeconds / 2.0));
            _leaseRenewAt = now + renewIn;
            if (entry.EndsAt is { } e2 && e2 < _leaseRenewAt) _leaseRenewAt = DateTimeOffset.MaxValue;
            _lastError = null;
        }
        SetHeld(false, false);
        Changed?.Invoke(this, EventArgs.Empty);

        var announce = !entry.Announced;
        entry.Announced = true;
        if (announce && Options.PlaySounds && plan.SoundStockPath is not null)
        {
            try
            {
                await client.Audio.PlayAsync(new PlayAudioRequest { ApplicationName = Options.Render.ApplicationName, StockPath = plan.SoundStockPath }, ct)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is BusyBarApiException or BusyBarConnectionException or BusyBarTimeoutException)
            {
                RecordError("Sound failed: " + ex.Message);
            }
        }
        return NextWait(now, TimeSpan.FromSeconds(30));
    }

    private async Task ClearDeviceAsync(CancellationToken ct)
    {
        var client = _drawnClient ?? _clientProvider();
        bool hadDrawing;
        lock (_gate)
        {
            hadDrawing = _drawnId is not null || _drawnElements.Count > 0;
            _drawnId = null;
            _drawnElements = [];
        }
        if (client is null || !hadDrawing) return;
        try
        {
            await client.Assets.ClearDrawAsync(Options.Render.ApplicationName, null, ct).ConfigureAwait(false);
        }
        catch (BusyBarApiException) { }
        catch (Exception ex) when (ex is BusyBarConnectionException or BusyBarTimeoutException) { return; }
        if (Options.EndBehavior == EndBehavior.Restore && Options.RestoreAsync is { } restore)
        {
            try { await restore(client, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { RecordError("Restore failed: " + ex.Message); }
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void DropEntry(Entry entry, string error)
    {
        lock (_gate) _entries.Remove(entry);
        RecordError(error);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private TimeSpan Fail(DateTimeOffset now, string error)
    {
        RecordError(error);
        _retryAt = now + Options.RetryDelay;
        return Options.RetryDelay;
    }

    private void RecordError(string error)
    {
        lock (_gate)
        {
            _lastError = error;
            _lastErrorAt = _clock.UtcNow;
        }
    }

    private void SetConnected(bool value)
    {
        bool changed;
        lock (_gate)
        {
            changed = _connected != value;
            _connected = value;
        }
        if (changed) Changed?.Invoke(this, EventArgs.Empty);
    }

    private void SetHeld(bool timer, bool priority)
    {
        bool changed;
        lock (_gate)
        {
            changed = _heldByTimer != timer || _heldByPriority != priority;
            _heldByTimer = timer;
            _heldByPriority = priority;
        }
        if (changed) Changed?.Invoke(this, EventArgs.Empty);
    }

    private TimeSpan NextWait(DateTimeOffset now, TimeSpan fallback)
    {
        var next = now + fallback;
        lock (_gate)
        {
            foreach (var e in _entries)
            {
                if (e.EndsAt is { } end && end < next) next = end;
                if (!e.Shown)
                {
                    var exp = e.EnqueuedAt + (e.N.Ttl is { } ttl ? TimeSpan.FromSeconds(ttl) : Options.MaxQueueAge);
                    if (exp < next) next = exp;
                }
            }
            if (_drawnId is not null && _leaseRenewAt < next) next = _leaseRenewAt;
        }
        var wait = next - now;
        if (wait < TimeSpan.FromMilliseconds(20)) wait = TimeSpan.FromMilliseconds(20);
        return wait > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : wait;
    }
}
