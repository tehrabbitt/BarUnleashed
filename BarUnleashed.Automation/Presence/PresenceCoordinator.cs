// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json.Serialization;
using BarUnleashed.Automation.Notifications;
using BarUnleashed.Automation.TimerControl;

namespace BarUnleashed.Automation.Presence;

[JsonConverter(typeof(JsonStringEnumConverter<PresenceMatch>))]
public enum PresenceMatch { Any, InMeeting, InCall, Presenting, Muted }

[JsonConverter(typeof(JsonStringEnumConverter<PresenceTimerAction>))]
public enum PresenceTimerAction { None, Start, Pause, Resume, Stop }

/// <summary>What to show while a call or meeting is detected. The most specific matching rule wins (exact state over Any).</summary>
public sealed record PresenceRule
{
    public bool Enabled { get; set; } = true;
    public PresenceMatch Match { get; set; } = PresenceMatch.Any;
    /// <summary>Optional source filter: "teams", "zoom", "webex" or "microphone".</summary>
    public string? Source { get; set; }
    public string? Text { get; set; } = "ON CALL";
    public string? Icon { get; set; } = "mic";
    public string? Color { get; set; } = "#FC1100";
    public string? Background { get; set; }
    /// <summary>Stock bar animation, for example "on_call" or "meeting". Drawn behind the text when both are set.</summary>
    public string? Animation { get; set; }
    public int Priority { get; set; } = 80;
    public string? Led { get; set; }
    /// <summary>When the call starts. Start only acts if no session is running; Pause only if one is running.</summary>
    public PresenceTimerAction OnStart { get; set; } = PresenceTimerAction.None;
    /// <summary>When the call ends. Only undoes what <see cref="OnStart"/> did, so a session the user started is left alone.</summary>
    public PresenceTimerAction OnEnd { get; set; } = PresenceTimerAction.None;
    /// <summary>Minutes for a timer started by <see cref="OnStart"/>. Null runs the BUSY profile.</summary>
    public int? TimerMinutes { get; set; }

    public bool Applies(PresenceReading r) =>
        Enabled && PresenceStates.IsBusy(r.State) &&
        (Match == PresenceMatch.Any || Match.ToString() == r.State.ToString()) &&
        (string.IsNullOrEmpty(Source) || string.Equals(Source, r.Source, StringComparison.OrdinalIgnoreCase));

    public BarNotification ToNotification(string id) => new()
    {
        Id = id,
        Text = Text,
        Icon = Icon is not null && PixelGlyphs.Exists(Icon) ? Icon : null,
        Color = Color,
        Background = Background,
        Animation = Animation is not null && StockAnimations.Names.Contains(Animation) ? Animation : null,
        Priority = Math.Clamp(Priority, 0, 100),
        Led = Led,
        Duration = 0,
    };

    public static List<PresenceRule> Defaults() =>
    [
        new() { Match = PresenceMatch.Presenting, Text = "PRESENTING", Icon = "star", Color = "#FC1100", Priority = 80 },
        new() { Match = PresenceMatch.Any, Text = "ON CALL", Icon = "mic", Color = "#FC1100", Priority = 80 },
    ];
}

public sealed record PresenceCoordinatorOptions
{
    /// <summary>A busy state must hold this long before the bar changes (filters short mic blips).</summary>
    public TimeSpan OnDelay { get; init; } = TimeSpan.FromSeconds(3);
    /// <summary>Idle must hold this long before the status is cleared (hysteresis across short gaps).</summary>
    public TimeSpan OffDelay { get; init; } = TimeSpan.FromSeconds(8);
    public IReadOnlyList<PresenceRule> Rules { get; init; } = PresenceRule.Defaults();
    public string NotificationId { get; init; } = "presence";
}

public sealed record PresenceSnapshot(PresenceReading Raw, PresenceReading Effective, DateTimeOffset Since, PresenceRule? ActiveRule,
    IReadOnlyList<PresenceReading> Sources, IReadOnlyDictionary<string, string> SourceErrors, string? LastError);

/// <summary>
/// Merges presence sources with debounce and hysteresis and turns the result into a sticky status on the bar through the
/// presenter. Optional timer actions only undo what they did themselves.
/// </summary>
public sealed class PresenceCoordinator : IDisposable
{
    private readonly IReadOnlyList<IPresenceSource> _sources;
    private readonly NotificationPresenter _presenter;
    private readonly IAutomationTimer? _timer;
    private readonly IClock _clock;
    private readonly object _gate = new();
    private Timer? _ticker;

    private PresenceReading _raw;
    private DateTimeOffset _rawSince;
    private PresenceReading _effective;
    private DateTimeOffset _effectiveSince;
    private PresenceRule? _activeRule;
    private bool _weStartedTimer;
    private bool _wePausedTimer;
    private string? _lastError;

    public PresenceCoordinator(IEnumerable<IPresenceSource> sources, NotificationPresenter presenter, IAutomationTimer? timer = null,
        PresenceCoordinatorOptions? options = null, IClock? clock = null)
    {
        _sources = sources.ToList();
        _presenter = presenter;
        _timer = timer;
        _clock = clock ?? SystemClock.Instance;
        Options = options ?? new PresenceCoordinatorOptions();
        var now = _clock.UtcNow;
        _raw = _effective = PresenceReading.Unknown("merged");
        _rawSince = _effectiveSince = now;
    }

    public PresenceCoordinatorOptions Options { get; }
    public IReadOnlyList<IPresenceSource> Sources => _sources;

    public event EventHandler<PresenceSnapshot>? Changed;

    /// <summary>Timer actions run asynchronously; tests can await the last one.</summary>
    public Task LastTimerAction { get; private set; } = Task.CompletedTask;

    public void Start()
    {
        foreach (var s in _sources)
        {
            s.Changed += OnSourceChanged;
            s.Start();
        }
        _ticker = new Timer(_ => Evaluate(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    public void Stop()
    {
        _ticker?.Dispose();
        _ticker = null;
        foreach (var s in _sources)
        {
            s.Changed -= OnSourceChanged;
            s.Stop();
        }
        lock (_gate)
        {
            _raw = _effective = PresenceReading.Unknown("merged");
            _activeRule = null;
        }
        _presenter.Dismiss(Options.NotificationId);
    }

    public void Dispose() => Stop();

    private void OnSourceChanged(object? sender, PresenceReading e) => Evaluate();

    public static PresenceReading Merge(IEnumerable<PresenceReading> readings)
    {
        var list = readings.ToList();
        var best = list.Where(r => PresenceStates.IsBusy(r.State))
            .OrderByDescending(r => PresenceStates.Rank(r.State))
            .ThenBy(r => r.Source == MicrophoneInUseSource.SourceName ? 1 : 0)
            .FirstOrDefault();
        if (best is not null) return best;
        return list.Any(r => r.State == PresenceState.Idle)
            ? new PresenceReading(PresenceState.Idle, "merged")
            : PresenceReading.Unknown("merged");
    }

    public PresenceSnapshot GetSnapshot()
    {
        lock (_gate)
        {
            var errors = _sources.Where(s => s.LastError is not null).ToDictionary(s => s.Name, s => s.LastError!);
            return new PresenceSnapshot(_raw, _effective, _effectiveSince, _activeRule, _sources.Select(s => s.Current).ToList(), errors, _lastError);
        }
    }

    /// <summary>Recomputes the merged state and applies debounce. Called on source changes and once a second.</summary>
    public void Evaluate()
    {
        var now = _clock.UtcNow;
        var merged = Merge(_sources.Select(s => s.Current));
        PresenceReading? apply = null;
        lock (_gate)
        {
            if (merged.State != _raw.State || merged.Source != _raw.Source)
            {
                _raw = merged;
                _rawSince = now;
            }
            else _raw = merged;

            if (_raw.State != _effective.State || (PresenceStates.IsBusy(_raw.State) && _raw.Source != _effective.Source))
            {
                var goingIdle = !PresenceStates.IsBusy(_raw.State);
                var wasBusy = PresenceStates.IsBusy(_effective.State);
                var delay = goingIdle ? (wasBusy ? Options.OffDelay : TimeSpan.Zero) : Options.OnDelay;
                if (now - _rawSince >= delay)
                {
                    _effective = _raw;
                    _effectiveSince = now;
                    apply = _effective;
                }
            }
            else _effective = _raw with { };
        }
        if (apply is not null) Apply(apply);
    }

    private void Apply(PresenceReading state)
    {
        PresenceRule? previous;
        PresenceRule? rule = null;
        lock (_gate)
        {
            previous = _activeRule;
            if (PresenceStates.IsBusy(state.State))
            {
                var candidates = Options.Rules.Where(r => r.Applies(state)).ToList();
                rule = candidates.FirstOrDefault(r => r.Match != PresenceMatch.Any && !string.IsNullOrEmpty(r.Source))
                       ?? candidates.FirstOrDefault(r => r.Match != PresenceMatch.Any)
                       ?? candidates.FirstOrDefault(r => !string.IsNullOrEmpty(r.Source))
                       ?? candidates.FirstOrDefault();
            }
            _activeRule = rule;
        }

        if (rule is not null)
        {
            var result = _presenter.Enqueue(rule.ToNotification(Options.NotificationId));
            if (!result.Accepted) SetError("Status not shown: " + string.Join(" ", result.Errors));
            if (previous is null) RunTimer(rule.OnStart, rule, starting: true);
        }
        else
        {
            _presenter.Dismiss(Options.NotificationId);
            if (previous is not null) RunTimer(previous.OnEnd, previous, starting: false);
        }
        Changed?.Invoke(this, GetSnapshot());
    }

    private void SetError(string message)
    {
        lock (_gate) _lastError = message;
    }

    private void RunTimer(PresenceTimerAction action, PresenceRule rule, bool starting)
    {
        if (_timer is null || action == PresenceTimerAction.None) return;
        LastTimerAction = RunTimerAsync(action, rule, starting);
    }

    private async Task RunTimerAsync(PresenceTimerAction action, PresenceRule rule, bool starting)
    {
        try
        {
            var state = await _timer!.GetStateAsync(CancellationToken.None).ConfigureAwait(false);
            if (state is null) return;
            if (starting)
            {
                _weStartedTimer = false;
                _wePausedTimer = false;
                if (action == PresenceTimerAction.Start && !state.Active)
                {
                    var opts = new TimerStartOptions { Duration = rule.TimerMinutes is { } m ? TimeSpan.FromMinutes(m) : null };
                    _weStartedTimer = await _timer.RunAsync(TimerAction.Start, opts, CancellationToken.None).ConfigureAwait(false);
                }
                else if (action == PresenceTimerAction.Pause && state.Active && !state.Paused)
                {
                    _wePausedTimer = await _timer.RunAsync(TimerAction.Pause, null, CancellationToken.None).ConfigureAwait(false);
                }
                return;
            }
            if (action == PresenceTimerAction.Resume && _wePausedTimer && state.Active && state.Paused)
                await _timer.RunAsync(TimerAction.Resume, null, CancellationToken.None).ConfigureAwait(false);
            else if (action == PresenceTimerAction.Stop && _weStartedTimer && state.Active)
                await _timer.RunAsync(TimerAction.Stop, null, CancellationToken.None).ConfigureAwait(false);
            _weStartedTimer = false;
            _wePausedTimer = false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            SetError("Timer action failed: " + ex.Message);
        }
    }
}
