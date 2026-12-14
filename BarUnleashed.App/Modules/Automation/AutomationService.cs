// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using System.Text;
using BarUnleashed.App.Services;
using BarUnleashed.Automation;
using BarUnleashed.Automation.Presence;
using BarUnleashed.Automation.Server;
using BarUnleashed.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BarUnleashed.App.Modules.Automation;

/// <summary>
/// Owns the AutomationHost for the app lifetime: settings in the app settings file, the API token protected with
/// ISecretProtector, the timer session hint, and a pause switch for notifications.
/// </summary>
public sealed partial class AutomationService : ObservableObject, IAsyncDisposable
{
    public const string SettingsKey = "automation";
    public const string TokenKey = "automation.api_token";

    private readonly AppServices _services;
    private readonly ISecretProtector _protector;
    private readonly SynchronizationContext? _ui;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AutomationSettings _settings;
    private string? _token;
    private bool? _lastHint;
    private int _healthQueued;

    public AutomationService(AppServices services, ISecretProtector? protector = null, PresenceEnvironment? environment = null)
    {
        _services = services;
        _protector = protector ?? SecretProtectors.CreateDefault();
        _ui = SynchronizationContext.Current;
        _settings = Load(services.Settings.Get(SettingsKey));
        _token = LoadToken();
        Host = new AutomationHost(ClientForPresenter, () => _token, new AutomationHostOptions
        {
            AppVersion = typeof(AutomationService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0],
            DeviceInfo = () => services.Session.IsConnected ? new ApiDevice(services.Session.DisplayName, services.Session.Endpoint?.BaseUri.Host) : null,
            Environment = environment,
        });
        Host.StateChanged += (_, _) => QueueHealth();
        Health = Host.GetHealth();
    }

    public AutomationHost Host { get; }

    /// <summary>A copy of the current settings. Change them with <see cref="UpdateAsync"/>.</summary>
    public AutomationSettings Settings => Clone(_settings);

    [ObservableProperty] public partial AutomationHealth Health { get; private set; }
    [ObservableProperty] public partial bool IsPaused { get; private set; }

    public bool ServerEnabled => _settings.Server.Enabled;
    public bool PresenceEnabled => _settings.Presence.Enabled;
    public string? Token => _token;
    public bool HasToken => !string.IsNullOrEmpty(_token);

    /// <summary>False where the token cannot be encrypted (not Windows): it is then kept for this session only.</summary>
    public bool CanStoreToken => _protector.IsAvailable;

    public event EventHandler? SettingsChanged;

    private Core.Api.IBusyBarClient? ClientForPresenter() => IsPaused ? null : _services.Session.Client;

    public async Task StartAsync(CancellationToken ct = default)
    {
        _services.Timer.Changed += OnTimer;
        _services.Session.Disconnected += OnDisconnected;
        await Host.StartAsync(_settings, ct);
        QueueHealth();
    }

    public async Task UpdateAsync(Action<AutomationSettings> edit)
    {
        await _gate.WaitAsync();
        try
        {
            var next = Clone(_settings);
            edit(next);
            next.Normalize();
            if (next.Server.Enabled && !HasToken) SetToken(ApiSecurity.GenerateToken());
            _settings = next;
            _services.Settings.Set(SettingsKey, next.ToJson());
            await Host.ApplySettingsAsync(next);
        }
        finally { _gate.Release(); }
        OnPropertyChanged(nameof(ServerEnabled));
        OnPropertyChanged(nameof(PresenceEnabled));
        SettingsChanged?.Invoke(this, EventArgs.Empty);
        QueueHealth();
    }

    public void RegenerateToken()
    {
        SetToken(ApiSecurity.GenerateToken());
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task SetPausedAsync(bool paused)
    {
        if (paused == IsPaused) return;
        if (paused)
        {
            Host.Presenter.Clear();
            await Task.Delay(700);
            IsPaused = true;
        }
        else
        {
            foreach (var n in Host.Presenter.GetQueue().Where(n => n.Id != "presence")) Host.Presenter.Dismiss(n.Id);
            IsPaused = false;
        }
        QueueHealth();
    }

    public Task TogglePresenceAsync() => UpdateAsync(s => s.Presence.Enabled = !s.Presence.Enabled);

    private void SetToken(string token)
    {
        _token = token;
        OnPropertyChanged(nameof(Token));
        OnPropertyChanged(nameof(HasToken));
        if (!_protector.IsAvailable) return;
        try
        {
            var data = _protector.Protect(Encoding.UTF8.GetBytes(token));
            _services.Settings.Set(TokenKey, _protector.Scheme + ":" + Convert.ToBase64String(data));
        }
        catch (Exception) { /* kept in memory for this session */ }
    }

    private string? LoadToken()
    {
        if (_services.Settings.Get(TokenKey) is not { Length: > 0 } stored || !_protector.IsAvailable) return null;
        var colon = stored.IndexOf(':');
        if (colon <= 0 || stored[..colon] != _protector.Scheme) return null;
        try { return Encoding.UTF8.GetString(_protector.Unprotect(Convert.FromBase64String(stored[(colon + 1)..]))); }
        catch (Exception) { return null; }
    }

    private void OnTimer(object? sender, EventArgs e)
    {
        bool? hint = _services.Session.IsConnected && _services.Session.Live.TimerJson is not null ? _services.Timer.IsActive : null;
        if (hint == _lastHint) return;
        _lastHint = hint;
        Host.SetTimerSessionHint(hint);
    }

    private void OnDisconnected(object? sender, EventArgs e)
    {
        _lastHint = null;
        Host.SetTimerSessionHint(null);
    }

    private void QueueHealth()
    {
        if (_ui is null)
        {
            Health = Host.GetHealth();
            return;
        }
        if (Interlocked.Exchange(ref _healthQueued, 1) == 1) return;
        _ui.Post(_ =>
        {
            Interlocked.Exchange(ref _healthQueued, 0);
            Health = Host.GetHealth();
        }, null);
    }

    public void RefreshHealth() => Health = Host.GetHealth();

    private static AutomationSettings Load(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new AutomationSettings().Normalize();
        try { return AutomationSettings.FromJson(json); }
        catch (Exception) { return new AutomationSettings().Normalize(); }
    }

    public static AutomationSettings Clone(AutomationSettings s) => AutomationSettings.FromJson(s.ToJson());

    public async ValueTask DisposeAsync()
    {
        _services.Timer.Changed -= OnTimer;
        _services.Session.Disconnected -= OnDisconnected;
        await Host.DisposeAsync();
    }
}
