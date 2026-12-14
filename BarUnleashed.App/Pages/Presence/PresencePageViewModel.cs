// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Threading;
using BarUnleashed.App.Modules.Automation;
using BarUnleashed.App.Pages.Notifications;
using BarUnleashed.App.Services;
using BarUnleashed.Automation;
using BarUnleashed.Automation.Notifications;
using BarUnleashed.Automation.Presence;
using BarUnleashed.Link.Screen;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Presence;

public static class PresencePage
{
    public const string IconKey = "Icon.ModuleMic";

    public static PageDescriptor Descriptor { get; } =
        PageDescriptor.Create<PresencePageView, PresencePageViewModel>(PageIds.Presence, PresenceStrings.Page, IconKey, 86, s => new PresencePageViewModel(s))
        with { HomeTileText = PresenceStrings.HomeTile };
}

/// <summary>--demo states for screenshots (with --sim). "presence-on" also swaps in a pretend PC where Teams holds the microphone.</summary>
public static class PresenceDemo
{
    public const string On = "presence-on";
    public const string Edit = "presence-edit";
}

public sealed partial class SourceCard(PresencePageViewModel owner, string key, string name, string note) : ObservableObject
{
    public PresencePageViewModel Owner { get; } = owner;
    public string Key { get; } = key;
    public string Name { get; } = name;
    public string Note { get; } = note;
    [ObservableProperty] public partial bool Enabled { get; set; }
    [ObservableProperty] public partial string StateText { get; set; } = PresenceStrings.StateOff;
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string? Detail { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }
    public bool Syncing { get; set; }

    partial void OnEnabledChanged(bool value)
    {
        if (!Syncing) Owner.SetSource(Key, value);
    }
}

public sealed partial class RuleEditor : ObservableObject
{
    private readonly PresenceRule _original;

    public RuleEditor(PresencePageViewModel owner, PresenceRule rule)
    {
        Owner = owner;
        _original = rule;
        MatchIndex = rule.Match switch { PresenceMatch.InCall => 1, PresenceMatch.InMeeting => 2, PresenceMatch.Presenting => 3, _ => 0 };
        Text = rule.Text ?? "";
        Color = BarStyleOptions.Color(rule.Color);
        Icon = BarStyleOptions.Glyph(rule.Icon);
        PauseTimer = rule.OnStart == PresenceTimerAction.Pause;
        UpdatePreview();
    }

    public PresencePageViewModel Owner { get; }
    public IReadOnlyList<string> MatchNames => PresencePageViewModel.MatchNames;
    public IReadOnlyList<GlyphOption> Glyphs => BarStyleOptions.Glyphs;
    public IReadOnlyList<ColorOption> Colors { get; } = BarStyleOptions.Colors;

    [ObservableProperty] public partial int MatchIndex { get; set; }
    [ObservableProperty] public partial string Text { get; set; }
    [ObservableProperty] public partial ColorOption Color { get; set; }
    [ObservableProperty] public partial GlyphOption Icon { get; set; }
    [ObservableProperty] public partial bool PauseTimer { get; set; }
    [ObservableProperty] public partial ScreenImage? Preview { get; private set; }

    partial void OnMatchIndexChanged(int value) => Owner.MarkDirty();
    partial void OnTextChanged(string value) { UpdatePreview(); Owner.MarkDirty(); }
    partial void OnColorChanged(ColorOption value) { UpdatePreview(); Owner.MarkDirty(); }
    partial void OnIconChanged(GlyphOption value) { UpdatePreview(); Owner.MarkDirty(); }
    partial void OnPauseTimerChanged(bool value) => Owner.MarkDirty();

    private void UpdatePreview() => Preview = NotificationPreview.Render(ToRule().ToNotification("preview"));

    public PresenceRule ToRule()
    {
        var pause = PauseTimer;
        var keepActions = !pause && _original.OnStart != PresenceTimerAction.Pause;
        return _original with
        {
            Match = MatchIndex switch { 1 => PresenceMatch.InCall, 2 => PresenceMatch.InMeeting, 3 => PresenceMatch.Presenting, _ => PresenceMatch.Any },
            Text = string.IsNullOrWhiteSpace(Text) ? null : Text.Trim(),
            Color = Color?.Hex,
            Icon = Icon?.Name,
            OnStart = pause ? PresenceTimerAction.Pause : keepActions ? _original.OnStart : PresenceTimerAction.None,
            OnEnd = pause ? PresenceTimerAction.Resume : keepActions ? _original.OnEnd : PresenceTimerAction.None,
        };
    }
}

public sealed partial class IgnoreItem(PresencePageViewModel owner, string name) : ObservableObject
{
    public PresencePageViewModel Owner { get; } = owner;
    public string Name { get; } = name;
}

public sealed partial class PresencePageViewModel : PageViewModel
{
    public static readonly IReadOnlyList<string> MatchNames =
        [PresenceStrings.MatchAny, PresenceStrings.MatchCall, PresenceStrings.MatchMeeting, PresenceStrings.MatchPresenting];

    private readonly AutomationService? _automation;
    private readonly DispatcherTimer _tick;
    private bool _syncing;
    private bool _demoDone;

    public PresencePageViewModel(AppServices services) : base(services)
    {
        _automation = services.TryGet<AutomationService>();
        Sources =
        [
            new SourceCard(this, MicrophoneInUseSource.SourceName, PresenceStrings.SourceMicName, PresenceStrings.SourceMicNote),
            new SourceCard(this, TeamsPresenceSource.SourceName, PresenceStrings.SourceTeamsName, PresenceStrings.SourceTeamsNote),
            new SourceCard(this, ZoomPresenceSource.SourceName, PresenceStrings.SourceZoomName, PresenceStrings.SourceZoomNote),
            new SourceCard(this, WebexPresenceSource.SourceName, PresenceStrings.SourceWebexName, PresenceStrings.SourceWebexNote),
        ];
        _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _tick.Tick += (_, _) => _automation?.RefreshHealth();
        if (_automation is not null)
        {
            _automation.PropertyChanged += OnAutomation;
            _automation.SettingsChanged += OnSettingsChanged;
        }
        services.Settings.PropertyChanged += OnAppSettings;
        SyncFromSettings();
        LoadRules();
        UpdateLive();
    }

    public IReadOnlyList<SourceCard> Sources { get; }
    public ObservableCollection<RuleEditor> Rules { get; } = [];
    public ObservableCollection<IgnoreItem> Ignored { get; } = [];
    public ObservableCollection<IgnoreItem> MicUsers { get; } = [];
    public ObservableCollection<string> DiagLines { get; } = [];

    [ObservableProperty] public partial bool MasterEnabled { get; set; }
    [ObservableProperty] public partial string StatusText { get; private set; } = PresenceStrings.MasterOff;
    [ObservableProperty] public partial bool IsInCall { get; private set; }
    [ObservableProperty] public partial bool RulesDirty { get; private set; }
    [ObservableProperty] public partial string NewIgnore { get; set; } = "";
    [ObservableProperty] public partial ScreenImage? LiveImage { get; private set; }

    public bool IsAdvanced => Services.Settings.AdvancedMode;
    public bool HasIgnored => Ignored.Count > 0;
    public bool HasMicUsers => MicUsers.Count > 0;

    public override bool IsReadyForScreenshot => IsLoaded && (_demoDone || Services.Options.Demo is null);

    protected override async Task OnNavigatedToAsync(object? parameter, CancellationToken ct)
    {
        _tick.Start();
        SyncFromSettings();
        if (!RulesDirty) LoadRules();
        UpdateLive();
        await ApplyDemoAsync(ct);
        _demoDone = true;
        OnPropertyChanged(nameof(IsReadyForScreenshot));
    }

    protected override void OnNavigatedFrom() => _tick.Stop();

    private async Task ApplyDemoAsync(CancellationToken ct)
    {
        if (_automation is null || !Services.Options.Simulator || Services.Options.Demo is not { } demo || !demo.StartsWith("presence", StringComparison.Ordinal)) return;
        for (var i = 0; i < 100 && !Session.IsConnected; i++) await Task.Delay(50, ct);
        await _automation.UpdateAsync(s =>
        {
            s.Presence.Enabled = true;
            s.Presence.IgnoredMicrophoneApps = ["obs64"];
            if (demo == PresenceDemo.Edit) s.Presence.Rules[1].OnStart = PresenceTimerAction.Pause;
        });
        LoadRules();
        if (demo == PresenceDemo.Edit && Rules.Count > 1) Rules[1].Text = "IN A CALL";
        await Task.Delay(4500, ct);
        _automation.RefreshHealth();
        UpdateLive();
    }

    private void OnAutomation(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AutomationService.Health)) UpdateLive();
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => SyncFromSettings();

    private void OnAppSettings(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsService.AdvancedMode)) OnPropertyChanged(nameof(IsAdvanced));
    }

    private void SyncFromSettings()
    {
        if (_automation is null) return;
        var p = _automation.Settings.Presence;
        _syncing = true;
        try
        {
            MasterEnabled = p.Enabled;
            foreach (var s in Sources)
            {
                s.Syncing = true;
                s.Enabled = s.Key switch
                {
                    MicrophoneInUseSource.SourceName => p.Microphone,
                    TeamsPresenceSource.SourceName => p.Teams,
                    ZoomPresenceSource.SourceName => p.Zoom,
                    _ => p.Webex,
                };
                s.Syncing = false;
            }
        }
        finally { _syncing = false; }
        if (!Ignored.Select(i => i.Name).SequenceEqual(p.IgnoredMicrophoneApps))
        {
            Ignored.Clear();
            foreach (var n in p.IgnoredMicrophoneApps) Ignored.Add(new IgnoreItem(this, n));
            OnPropertyChanged(nameof(HasIgnored));
        }
        UpdateLive();
    }

    private void LoadRules()
    {
        if (_automation is null) return;
        Rules.Clear();
        foreach (var r in _automation.Settings.Presence.Rules) Rules.Add(new RuleEditor(this, r));
        RulesDirty = false;
    }

    internal void MarkDirty()
    {
        if (!_syncing) RulesDirty = true;
    }

    internal void SetSource(string key, bool value)
    {
        if (_automation is null || _syncing) return;
        _ = _automation.UpdateAsync(s =>
        {
            switch (key)
            {
                case MicrophoneInUseSource.SourceName: s.Presence.Microphone = value; break;
                case TeamsPresenceSource.SourceName: s.Presence.Teams = value; break;
                case ZoomPresenceSource.SourceName: s.Presence.Zoom = value; break;
                default: s.Presence.Webex = value; break;
            }
        });
    }

    partial void OnMasterEnabledChanged(bool value)
    {
        if (_automation is not null && !_syncing) _ = _automation.UpdateAsync(s => s.Presence.Enabled = value);
    }

    [RelayCommand]
    private async Task SaveRules()
    {
        if (_automation is null) return;
        var rules = Rules.Select(r => r.ToRule()).ToList();
        await _automation.UpdateAsync(s => s.Presence.Rules = rules);
        LoadRules();
        Dialogs.ShowToast(PresenceStrings.RulesSaved, ToastKind.Success);
    }

    [RelayCommand]
    private void RevertRules() => LoadRules();

    [RelayCommand]
    private void AddRule()
    {
        Rules.Add(new RuleEditor(this, new PresenceRule { Match = PresenceMatch.InMeeting, Text = PresenceStrings.NewRuleText, Icon = "calendar", Color = "#FF5C16", Priority = 80 }));
        RulesDirty = true;
    }

    [RelayCommand]
    private async Task RemoveRule(RuleEditor rule)
    {
        if (!await Dialogs.ConfirmAsync(PresenceStrings.RemoveRuleTitle, PresenceStrings.RemoveRuleText, PresenceStrings.RemoveRule, destructive: true)) return;
        Rules.Remove(rule);
        RulesDirty = true;
    }

    [RelayCommand]
    private Task AddIgnore() => AddIgnoreName(NewIgnore);

    [RelayCommand]
    private Task IgnoreMicUser(IgnoreItem item) => AddIgnoreName(item.Name);

    private async Task AddIgnoreName(string? raw)
    {
        var name = raw?.Trim();
        if (string.IsNullOrEmpty(name) || _automation is null) return;
        await _automation.UpdateAsync(s =>
        {
            if (!s.Presence.IgnoredMicrophoneApps.Contains(name, StringComparer.OrdinalIgnoreCase)) s.Presence.IgnoredMicrophoneApps.Add(name);
        });
        NewIgnore = "";
    }

    [RelayCommand]
    private async Task RemoveIgnore(IgnoreItem item)
    {
        if (_automation is null) return;
        await _automation.UpdateAsync(s => s.Presence.IgnoredMicrophoneApps.RemoveAll(n => string.Equals(n, item.Name, StringComparison.OrdinalIgnoreCase)));
    }

    private void UpdateLive()
    {
        if (_automation is null) return;
        var settings = _automation.Settings.Presence;
        var snap = _automation.Health.Presence;
        var effective = snap?.Effective;
        IsInCall = settings.Enabled && effective is not null && PresenceStates.IsBusy(effective.State);
        var unsupported = snap is { Sources.Count: > 0 } && snap.Sources.All(r => r.State == PresenceState.Unknown)
            && _automation.Health.RecentErrors.Any(e => e.Component == "presence");
        StatusText = !settings.Enabled ? PresenceStrings.MasterOff
            : unsupported ? PresenceStrings.MasterUnsupported
            : IsInCall ? string.Format(CultureInfo.CurrentCulture, PresenceStrings.MasterBusy, Describe(effective!))
            : PresenceStrings.MasterIdle;
        LiveImage = IsInCall && snap?.ActiveRule is { } rule ? NotificationPreview.Render(rule.ToNotification("presence")) : null;

        foreach (var card in Sources)
        {
            var reading = snap?.Sources.FirstOrDefault(r => r.Source == card.Key);
            var on = settings.Enabled && card.Enabled;
            card.IsBusy = on && reading is not null && PresenceStates.IsBusy(reading.State);
            card.StateText = !on ? PresenceStrings.StateOff : reading is null ? PresenceStrings.StateUnknown : StateName(reading.State);
            card.Detail = on ? reading?.Detail : null;
            card.Error = on && snap?.SourceErrors.TryGetValue(card.Key, out var err) == true ? err : null;
        }

        var mic = _automation.Host.Presence?.Sources.OfType<MicrophoneInUseSource>().FirstOrDefault();
        var users = mic?.Users.Select(u => u.ExecutableName).Distinct(StringComparer.OrdinalIgnoreCase).ToList() ?? [];
        if (!MicUsers.Select(m => m.Name).SequenceEqual(users))
        {
            MicUsers.Clear();
            foreach (var u in users) MicUsers.Add(new IgnoreItem(this, u));
            OnPropertyChanged(nameof(HasMicUsers));
        }

        var lines = new List<string>();
        if (snap is not null)
        {
            lines.Add($"{PresenceStrings.DiagRaw,-20}{snap.Raw.State} ({snap.Raw.Source})");
            lines.Add($"{PresenceStrings.DiagShown,-20}{snap.Effective.State} ({snap.Effective.Source})");
            lines.Add($"{PresenceStrings.DiagSince,-20}{snap.Since.ToLocalTime():HH:mm:ss}");
            lines.Add($"{PresenceStrings.DiagRule,-20}{snap.ActiveRule?.Text ?? PresenceStrings.DiagNone}");
            foreach (var r in snap.Sources)
                lines.Add($"{r.Source,-20}{r.State}{(r.Detail is { Length: > 0 } d ? "  " + d : "")}{(snap.SourceErrors.TryGetValue(r.Source, out var e) ? "  ! " + e : "")}");
            if (mic is not null)
                lines.Add($"{PresenceStrings.DiagMicUsers,-20}{(mic.Users.Count == 0 ? PresenceStrings.DiagNone : string.Join(", ", mic.Users.Select(u => u.ExecutablePath ?? u.KeyName)))}");
            if (snap.LastError is { Length: > 0 } le) lines.Add($"{PresenceStrings.DiagLastError,-20}{le}");
        }
        if (!lines.SequenceEqual(DiagLines))
        {
            DiagLines.Clear();
            foreach (var l in lines) DiagLines.Add(l);
        }
    }

    private static string Describe(PresenceReading r)
    {
        var app = r.Source switch
        {
            TeamsPresenceSource.SourceName => PresenceStrings.SourceTeamsName,
            ZoomPresenceSource.SourceName => PresenceStrings.SourceZoomName,
            WebexPresenceSource.SourceName => PresenceStrings.SourceWebexName,
            _ => null,
        };
        var state = StateName(r.State);
        return app is null ? state : $"{state} ({app})";
    }

    private static string StateName(PresenceState s) => s switch
    {
        PresenceState.Idle => PresenceStrings.StateIdle,
        PresenceState.InCall => PresenceStrings.StateInCall,
        PresenceState.InMeeting => PresenceStrings.StateInMeeting,
        PresenceState.Presenting => PresenceStrings.StatePresenting,
        PresenceState.Muted => PresenceStrings.StateMuted,
        _ => PresenceStrings.StateUnknown,
    };

    public override void Dispose()
    {
        _tick.Stop();
        if (_automation is not null)
        {
            _automation.PropertyChanged -= OnAutomation;
            _automation.SettingsChanged -= OnSettingsChanged;
        }
        Services.Settings.PropertyChanged -= OnAppSettings;
        base.Dispose();
    }
}
