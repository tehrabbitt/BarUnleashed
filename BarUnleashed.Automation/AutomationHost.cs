// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Automation.Hooks;
using BarUnleashed.Automation.Notifications;
using BarUnleashed.Automation.Presence;
using BarUnleashed.Automation.Server;
using BarUnleashed.Automation.TimerControl;
using BarUnleashed.Core.Api;

namespace BarUnleashed.Automation;

public sealed record AutomationHostOptions
{
    public string? AppVersion { get; init; }
    /// <summary>Called after the last notification is gone when <see cref="EndBehavior.Restore"/> is set, to redraw the app's own status.</summary>
    public Func<IBusyBarClient, CancellationToken, Task>? RestoreAsync { get; init; }
    /// <summary>Timer access shared with the app. Default: <see cref="BarTimerControl"/> over the client provider.</summary>
    public IAutomationTimer? Timer { get; init; }
    /// <summary>Name and address of the connected bar for /v1/status (no request is made for it).</summary>
    public Func<ApiDevice?>? DeviceInfo { get; init; }
    public PresenceEnvironment? Environment { get; init; }
    public IClock? Clock { get; init; }
    public ITimerSessionProbe? TimerProbe { get; init; }
}

public sealed record AutomationError(DateTimeOffset At, string Component, string Message);

public sealed record AutomationHealth(
    bool Running,
    bool ServerRunning,
    int? ServerPort,
    string? ServerUrl,
    long ServerRequests,
    PresenterStatus Presenter,
    PresenceSnapshot? Presence,
    IReadOnlyList<AutomationError> RecentErrors);

/// <summary>
/// Owns the notification presenter, the webhook server and presence detection, and (re)starts them from
/// <see cref="AutomationSettings"/>. The presenter always runs while the host runs, so the app can queue messages itself.
/// </summary>
public sealed class AutomationHost : IAsyncDisposable
{
    private readonly Func<IBusyBarClient?> _clientProvider;
    private readonly Func<string?> _tokenProvider;
    private readonly AutomationHostOptions _options;
    private readonly IClock _clock;
    private readonly IAutomationTimer _timer;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<AutomationError> _errors = [];
    private AutomationSettings _settings = new();
    private string? _presenterKey;
    private string? _serverKey;
    private string? _presenceKey;
    private bool _running;

    public AutomationHost(Func<IBusyBarClient?> clientProvider, Func<string?> tokenProvider, AutomationHostOptions? options = null)
    {
        _clientProvider = clientProvider ?? throw new ArgumentNullException(nameof(clientProvider));
        _tokenProvider = tokenProvider ?? throw new ArgumentNullException(nameof(tokenProvider));
        _options = options ?? new AutomationHostOptions();
        _clock = _options.Clock ?? SystemClock.Instance;
        _timer = _options.Timer ?? new BarTimerControl(clientProvider);
        Presenter = CreatePresenter(_settings.Notifications);
    }

    public NotificationPresenter Presenter { get; private set; }
    public NotificationApiServer? Server { get; private set; }
    public PresenceCoordinator? Presence { get; private set; }
    public AutomationSettings Settings => _settings;
    public bool IsRunning => _running;

    /// <summary>Raised when health changes (presenter, server, presence or errors). May fire on a background thread.</summary>
    public event EventHandler? StateChanged;

    public async Task StartAsync(AutomationSettings settings, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _running = true;
            await ApplyCoreAsync(settings.Normalize()).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
        Raise();
    }

    /// <summary>Applies new settings, restarting only the parts whose settings changed.</summary>
    public async Task ApplySettingsAsync(AutomationSettings settings, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_running) await ApplyCoreAsync(settings.Normalize()).ConfigureAwait(false);
            else _settings = settings.Normalize();
        }
        finally { _gate.Release(); }
        Raise();
    }

    public async Task StopAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _running = false;
            await StopServerAsync().ConfigureAwait(false);
            StopPresence();
            await Presenter.StopAsync().ConfigureAwait(false);
            _presenterKey = _serverKey = _presenceKey = null;
        }
        finally { _gate.Release(); }
        Raise();
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        await Presenter.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Forward timer session state from the state stream so the presenter does not need to poll.</summary>
    public void SetTimerSessionHint(bool? active) => Presenter.SetTimerSessionHint(active);

    public AutomationHealth GetHealth()
    {
        var server = Server;
        List<AutomationError> errors;
        lock (_errors) errors = [.. _errors];
        return new AutomationHealth(
            _running,
            server?.IsRunning ?? false,
            server?.IsRunning == true ? server.Port : null,
            server?.IsRunning == true ? $"http://127.0.0.1:{server.Port}/" : null,
            server?.RequestCount ?? 0,
            Presenter.GetStatus(),
            Presence?.GetSnapshot(),
            errors);
    }

    private async Task ApplyCoreAsync(AutomationSettings s)
    {
        _settings = s;
        var presenterKey = new AutomationSettings { Notifications = s.Notifications }.ToJson();
        if (presenterKey != _presenterKey)
        {
            var old = Presenter;
            var replacement = CreatePresenter(s.Notifications);
            if (_presenterKey is not null)
            {
                await old.StopAsync().ConfigureAwait(false);
                old.Changed -= OnComponentChanged;
                _serverKey = null;
                _presenceKey = null;
            }
            Presenter = replacement;
            Presenter.Start();
            _presenterKey = presenterKey;
        }
        else if (!Presenter.IsRunning) Presenter.Start();

        var serverKey = s.Server.Enabled
            ? new AutomationSettings { Server = s.Server, Adapters = s.Adapters, FallbackTemplate = s.FallbackTemplate }.ToJson()
            : "off";
        if (serverKey != _serverKey)
        {
            await StopServerAsync().ConfigureAwait(false);
            if (s.Server.Enabled) await StartServerAsync(s).ConfigureAwait(false);
            _serverKey = serverKey;
        }

        var presenceKey = s.Presence.Enabled ? new AutomationSettings { Presence = s.Presence }.ToJson() : "off";
        if (presenceKey != _presenceKey)
        {
            StopPresence();
            if (s.Presence.Enabled) StartPresence(s.Presence);
            _presenceKey = presenceKey;
        }
    }

    private NotificationPresenter CreatePresenter(NotificationSettings n)
    {
        var p = new NotificationPresenter(_clientProvider, n.ToPresenterOptions(_options.RestoreAsync), _clock, _options.TimerProbe);
        p.Changed += OnComponentChanged;
        return p;
    }

    private async Task StartServerAsync(AutomationSettings s)
    {
        var mapper = new WebhookMapper(s.Adapters, s.FallbackTemplate);
        var server = new NotificationApiServer(NotificationApiServerOptions.FromSettings(s.Server, _options.AppVersion), Presenter, mapper,
            _tokenProvider, StatusAsync, _timer, _clock);
        try
        {
            await server.StartAsync().ConfigureAwait(false);
            Server = server;
        }
        catch (System.Net.Sockets.SocketException ex)
        {
            AddError("server", $"Could not listen on port {s.Server.Port}: {ex.Message}");
            Server = server;
        }
    }

    private async Task StopServerAsync()
    {
        if (Server is null) return;
        await Server.StopAsync().ConfigureAwait(false);
        Server = null;
    }

    private void StartPresence(PresenceSettings p)
    {
        var env = _options.Environment ?? PresenceEnvironment.Default();
        var interval = TimeSpan.FromSeconds(p.PollSeconds);
        var sources = new List<IPresenceSource>();
        if (p.Microphone) sources.Add(new MicrophoneInUseSource(env, interval, p.IgnoredMicrophoneApps));
        if (p.Teams) sources.Add(new TeamsPresenceSource(env, interval, p.TeamsLogFolder, p.TeamsReadLogs));
        if (p.Zoom) sources.Add(new ZoomPresenceSource(env, interval));
        if (p.Webex) sources.Add(new WebexPresenceSource(env, interval));
        if (!env.Supported) AddError("presence", "Call and meeting detection needs Windows.");
        Presence = new PresenceCoordinator(sources, Presenter, _timer, new PresenceCoordinatorOptions
        {
            OnDelay = TimeSpan.FromSeconds(p.OnDelaySeconds),
            OffDelay = TimeSpan.FromSeconds(p.OffDelaySeconds),
            Rules = p.Rules,
        }, _clock);
        Presence.Changed += (_, _) => Raise();
        Presence.Start();
    }

    private void StopPresence()
    {
        if (Presence is null) return;
        Presence.Stop();
        foreach (var s in Presence.Sources) s.Dispose();
        Presence = null;
    }

    private async Task<ApiStatus> StatusAsync(CancellationToken ct)
    {
        var client = _clientProvider();
        TimerState? timer = null;
        if (client is not null)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            try { timer = await _timer.GetStateAsync(cts.Token).ConfigureAwait(false); }
            catch (Exception ex) when (ex is BusyBarApiException or BusyBarConnectionException or BusyBarTimeoutException or OperationCanceledException) { }
        }
        var presence = Presence?.GetSnapshot();
        return new ApiStatus
        {
            Connected = client is not null,
            Device = client is null ? null : _options.DeviceInfo?.Invoke() ?? new ApiDevice(null, client.BaseUri.Host),
            Timer = timer,
            Presenter = Presenter.GetStatus(),
            Presence = presence is null ? null : new ApiPresence(presence.Effective.State, presence.Effective.Source, presence.Effective.Detail, presence.ActiveRule?.Text),
        };
    }

    private void AddError(string component, string message)
    {
        lock (_errors)
        {
            _errors.Add(new AutomationError(_clock.UtcNow, component, message));
            if (_errors.Count > 20) _errors.RemoveAt(0);
        }
        Raise();
    }

    private void OnComponentChanged(object? sender, EventArgs e) => Raise();

    private void Raise() => StateChanged?.Invoke(this, EventArgs.Empty);
}
