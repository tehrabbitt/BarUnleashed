// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Threading;
using BarUnleashed.App.Modules.Automation;
using BarUnleashed.App.Services;
using BarUnleashed.App.Shell;
using BarUnleashed.Automation;
using BarUnleashed.Automation.Hooks;
using BarUnleashed.Automation.Notifications;
using BarUnleashed.Link.Screen;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Notifications;

public static class NotificationsPage
{
    public const string IconKey = "Icon.ModuleBell";

    public static PageDescriptor Descriptor { get; } =
        PageDescriptor.Create<NotificationsPageView, NotificationsPageViewModel>(PageIds.Notifications, NotificationsStrings.Page, IconKey, 85, s => new NotificationsPageViewModel(s))
        with { HomeTileText = NotificationsStrings.HomeTile };
}

/// <summary>--demo states for screenshots (with --sim).</summary>
public static class NotificationsDemo
{
    public const string On = "notify-on";
    public const string Lan = "notify-lan";
    public const string Test = "notify-test";
    public const string Error = "notify-error";
}

public sealed record GlyphOption(string? Name, string Label, ScreenImage? Image);

public sealed record ColorOption(string Name, string Hex)
{
    public string Brush => Hex;
}

public sealed record ExampleOption(string Name);

public sealed partial class QueueItem(NotificationsPageViewModel owner, NotificationInfo info) : ObservableObject
{
    public NotificationsPageViewModel Owner { get; } = owner;
    public NotificationInfo Info { get; } = info;
    public string Id => Info.Id;
    public string Headline => !string.IsNullOrWhiteSpace(Info.Title) ? Info.Title! : Info.Text ?? Info.Id;
    public string? Detail => !string.IsNullOrWhiteSpace(Info.Title) ? Info.Text : null;
    public bool HasDetail => !string.IsNullOrWhiteSpace(Detail);
    public bool IsShowing => Info.State == NotificationState.Showing;
    public string StateText => Info.State switch
    {
        NotificationState.Showing => NotificationsStrings.StateShowing,
        NotificationState.Held => NotificationsStrings.StateHeld,
        _ => NotificationsStrings.StateQueued,
    };
    public string Meta => Info.Sticky ? NotificationsStrings.Sticky : $"id {Info.Id}  |  priority {Info.Priority}";
}

public sealed partial class AdapterItem(NotificationsPageViewModel owner, WebhookAdapterDefinition def, bool builtIn, bool overridden) : ObservableObject
{
    public NotificationsPageViewModel Owner { get; } = owner;
    public WebhookAdapterDefinition Definition { get; } = def;
    public string Name => Definition.Name;
    public string Path => "/v1/hooks/" + Definition.Name;
    public string? Description => Definition.Description;
    public bool IsBuiltIn { get; } = builtIn;
    public bool IsCustom => !IsBuiltIn;
    public bool IsOverridden { get; } = overridden;
    public string Kind => IsBuiltIn ? NotificationsStrings.BuiltIn : NotificationsStrings.Custom;
}

public sealed partial class NotificationsPageViewModel : PageViewModel
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private readonly AutomationService? _automation;
    private readonly DispatcherTimer _tick;
    private bool _syncing;
    private bool _demoDone;
    private string? _editingAdapter;
    private static TcpListener? _demoBlocker;

    public NotificationsPageViewModel(AppServices services) : base(services)
    {
        _automation = services.TryGet<AutomationService>();
        TestIcon = Glyphs.First(g => g.Name == "check");
        TestColor = Colors[0];
        _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _tick.Tick += (_, _) => _automation?.RefreshHealth();
        if (_automation is not null)
        {
            _automation.PropertyChanged += OnAutomation;
            _automation.SettingsChanged += OnSettingsChanged;
        }
        services.Settings.PropertyChanged += OnAppSettings;
        Session.PropertyChanged += OnSession;
        SyncFromSettings();
        UpdatePreview();
    }

    public bool IsAvailable => _automation is not null;
    public bool IsAdvanced => Services.Settings.AdvancedMode;

    public IReadOnlyList<string> AccessNames { get; } = [NotificationsStrings.AccessLocal, NotificationsStrings.AccessLan];
    public IReadOnlyList<string> PolicyNames { get; } = [NotificationsStrings.PolicyHold, NotificationsStrings.PolicyDrop];
    public IReadOnlyList<string> ExampleNames { get; } = ["curl", "PowerShell", "Python", "Home Assistant"];
    public IReadOnlyList<GlyphOption> Glyphs => BarStyleOptions.Glyphs;
    public IReadOnlyList<ColorOption> Colors => BarStyleOptions.Colors;

    public ObservableCollection<QueueItem> Queue { get; } = [];
    public ObservableCollection<AdapterItem> Adapters { get; } = [];
    public ObservableCollection<string> RecentErrors { get; } = [];

    [ObservableProperty] public partial bool ServerEnabled { get; set; }
    [ObservableProperty] public partial int AccessIndex { get; set; }
    [ObservableProperty] public partial bool RequireTokenLocal { get; set; }
    [ObservableProperty] public partial string PortText { get; set; } = "";
    [ObservableProperty] public partial bool PortDirty { get; private set; }
    [ObservableProperty] public partial int PolicyIndex { get; set; }
    [ObservableProperty] public partial int DefaultDuration { get; set; } = 8;
    [ObservableProperty] public partial int DrawPriority { get; set; } = 60;
    [ObservableProperty] public partial bool TimerEndpoints { get; set; }

    [ObservableProperty] public partial string StatusText { get; private set; } = "";
    [ObservableProperty] public partial bool StatusOk { get; private set; }
    [ObservableProperty] public partial bool StatusError { get; private set; }
    [ObservableProperty] public partial bool IsPaused { get; private set; }
    [ObservableProperty] public partial string? LanAddressText { get; private set; }
    [ObservableProperty] public partial string PortHelp { get; private set; } = "";

    [ObservableProperty] public partial bool TokenRevealed { get; private set; }
    [ObservableProperty] public partial string TokenDisplay { get; private set; } = "";
    [ObservableProperty] public partial bool HasToken { get; private set; }
    [ObservableProperty] public partial string TokenHelp { get; private set; } = NotificationsStrings.TokenHelp;

    [ObservableProperty] public partial string TestTitle { get; set; } = NotificationsStrings.TestDefaultTitle;
    [ObservableProperty] public partial string TestText { get; set; } = NotificationsStrings.TestDefaultText;
    [ObservableProperty] public partial GlyphOption? TestIcon { get; set; }
    [ObservableProperty] public partial ColorOption? TestColor { get; set; }
    [ObservableProperty] public partial int TestDuration { get; set; } = 8;
    [ObservableProperty] public partial ScreenImage? Preview { get; private set; }

    [ObservableProperty] public partial string HealthBarText { get; private set; } = "";
    [ObservableProperty] public partial bool HealthBarOk { get; private set; }
    [ObservableProperty] public partial string? HealthHeldText { get; private set; }
    [ObservableProperty] public partial string? LastErrorText { get; private set; }
    [ObservableProperty] public partial string RequestsText { get; private set; } = "";

    [ObservableProperty] public partial int ExampleIndex { get; set; }
    [ObservableProperty] public partial string ExampleText { get; private set; } = "";

    [ObservableProperty] public partial bool IsEditingAdapter { get; private set; }
    [ObservableProperty] public partial string AdapterEditorText { get; set; } = "";
    [ObservableProperty] public partial string? AdapterEditorError { get; private set; }
    [ObservableProperty] public partial string FallbackText { get; set; } = "";
    [ObservableProperty] public partial string? FallbackError { get; private set; }
    [ObservableProperty] public partial string TesterHook { get; set; } = "custom";
    [ObservableProperty] public partial string TesterPayload { get; set; } = "{\n  \"title\": \"Printer\",\n  \"message\": \"Job finished\"\n}";
    [ObservableProperty] public partial string? TesterResult { get; private set; }
    [ObservableProperty] public partial ScreenImage? TesterPreview { get; private set; }

    public bool ShowLanWarning => AccessIndex == 1;
    public bool ShowAccessLocalHelp => AccessIndex == 0;
    public bool ShowToken => AccessIndex == 1 || RequireTokenLocal || IsAdvanced;
    public bool HasQueue => Queue.Count > 0;
    public bool HasLastError => !string.IsNullOrEmpty(LastErrorText);
    public bool HasHeld => !string.IsNullOrEmpty(HealthHeldText);
    public bool HasTesterPreview => TesterPreview is not null;
    public bool HasRecentErrors => RecentErrors.Count > 0;

    public override bool IsReadyForScreenshot => IsLoaded && (_demoDone || Services.Options.Demo is null);

    protected override async Task OnNavigatedToAsync(object? parameter, CancellationToken ct)
    {
        _tick.Start();
        SyncFromSettings();
        UpdateHealth();
        await ApplyDemoAsync(ct);
        _demoDone = true;
        OnPropertyChanged(nameof(IsReadyForScreenshot));
    }

    protected override void OnNavigatedFrom() => _tick.Stop();

    private async Task ApplyDemoAsync(CancellationToken ct)
    {
        if (_automation is null || !Services.Options.Simulator || Services.Options.Demo is not { } demo || !demo.StartsWith("notify", StringComparison.Ordinal)) return;
        for (var i = 0; i < 100 && !Session.IsConnected; i++) await Task.Delay(50, ct);
        switch (demo)
        {
            case NotificationsDemo.On or NotificationsDemo.Test:
                await _automation.UpdateAsync(s => s.Server.Enabled = true);
                _automation.Host.Presenter.Enqueue(new BarNotification { Id = "door", Title = "Home", Text = "Front door opened", Icon = "home", Duration = 0, Priority = 70 });
                _automation.Host.Presenter.Enqueue(new BarNotification { Id = "ci", Title = "CI", Text = "Deploy to staging finished", Icon = "check", Duration = 30 });
                _automation.Host.Presenter.Enqueue(new BarNotification { Id = "mail", Text = "3 new messages", Icon = "mail", Duration = 20, Priority = 40 });
                if (demo == NotificationsDemo.Test)
                {
                    TestTitle = "NAS";
                    TestText = "Backup done";
                    TestIcon = Glyphs.First(g => g.Name == "star");
                    TestColor = Colors.First(c => c.Name == "Yellow");
                }
                break;
            case NotificationsDemo.Lan:
                await _automation.UpdateAsync(s => { s.Server.Enabled = true; s.Server.AllowLan = true; });
                TokenRevealed = false;
                break;
            case NotificationsDemo.Error:
                _demoBlocker = new TcpListener(System.Net.IPAddress.Loopback, BarUnleashed.Automation.ServerSettings.DefaultPort);
                try { _demoBlocker.Start(); } catch (SocketException) { }
                await _automation.UpdateAsync(s => s.Server.Enabled = true);
                break;
        }
        await Task.Delay(1200, ct);
        _automation.RefreshHealth();
        SyncFromSettings();
        UpdateHealth();
    }

    private void OnAutomation(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AutomationService.Health) or nameof(AutomationService.IsPaused)) UpdateHealth();
        else if (e.PropertyName is nameof(AutomationService.Token)) UpdateToken();
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => SyncFromSettings();

    private void OnAppSettings(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SettingsService.AdvancedMode)) return;
        OnPropertyChanged(nameof(IsAdvanced));
        OnPropertyChanged(nameof(ShowToken));
    }

    private void OnSession(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DeviceSession.Status)) UpdateHealth();
    }

    private void SyncFromSettings()
    {
        if (_automation is null) return;
        var s = _automation.Settings;
        _syncing = true;
        try
        {
            ServerEnabled = s.Server.Enabled;
            AccessIndex = s.Server.AllowLan ? 1 : 0;
            RequireTokenLocal = s.Server.RequireTokenOnLoopback;
            if (!PortDirty) PortText = s.Server.Port.ToString(CultureInfo.InvariantCulture);
            PolicyIndex = s.Notifications.TimerPolicy == TimerSessionPolicy.Drop ? 1 : 0;
            DefaultDuration = s.Notifications.DefaultDurationSeconds;
            DrawPriority = s.Notifications.DrawPriority;
            TimerEndpoints = s.Server.EnableTimerEndpoints;
            TestDuration = TestDuration == 8 ? s.Notifications.DefaultDurationSeconds : TestDuration;
            if (FallbackError is null) FallbackText = TemplateToJson(s.FallbackTemplate ?? BuiltInWebhookAdapters.DefaultFallback);
        }
        finally { _syncing = false; }
        PortHelp = string.Format(CultureInfo.CurrentCulture, NotificationsStrings.PortHelp, s.Server.Port);
        LanAddressText = s.Server.AllowLan ? string.Format(CultureInfo.CurrentCulture, NotificationsStrings.LanAddress, $"http://{LocalAddress()}:{s.Server.Port}") : null;
        RebuildAdapters(s);
        UpdateToken();
        UpdateStatus();
        UpdateExample();
        OnPropertyChanged(nameof(ShowLanWarning));
        OnPropertyChanged(nameof(ShowAccessLocalHelp));
        OnPropertyChanged(nameof(ShowToken));
    }

    private Task Apply(Action<AutomationSettings> edit) => _automation is null || _syncing ? Task.CompletedTask : _automation.UpdateAsync(edit);

    partial void OnServerEnabledChanged(bool value) => _ = Apply(s => s.Server.Enabled = value);
    partial void OnAccessIndexChanged(int value)
    {
        OnPropertyChanged(nameof(ShowLanWarning));
        OnPropertyChanged(nameof(ShowAccessLocalHelp));
        OnPropertyChanged(nameof(ShowToken));
        _ = Apply(s => s.Server.AllowLan = value == 1);
    }
    partial void OnRequireTokenLocalChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowToken));
        _ = Apply(s => s.Server.RequireTokenOnLoopback = value);
    }
    partial void OnPolicyIndexChanged(int value) => _ = Apply(s => s.Notifications.TimerPolicy = value == 1 ? TimerSessionPolicy.Drop : TimerSessionPolicy.Hold);
    partial void OnDefaultDurationChanged(int value) => _ = Apply(s => s.Notifications.DefaultDurationSeconds = value);
    partial void OnDrawPriorityChanged(int value) => _ = Apply(s => s.Notifications.DrawPriority = value);
    partial void OnTimerEndpointsChanged(bool value) => _ = Apply(s => s.Server.EnableTimerEndpoints = value);
    partial void OnPortTextChanged(string value)
    {
        if (_syncing || _automation is null) return;
        PortDirty = value.Trim() != _automation.Settings.Server.Port.ToString(CultureInfo.InvariantCulture);
    }
    partial void OnExampleIndexChanged(int value) => UpdateExample();
    partial void OnTestTitleChanged(string value) => UpdatePreview();
    partial void OnTestTextChanged(string value) => UpdatePreview();
    partial void OnTestIconChanged(GlyphOption? value) => UpdatePreview();
    partial void OnTestColorChanged(ColorOption? value) => UpdatePreview();
    partial void OnTesterPreviewChanged(ScreenImage? value) => OnPropertyChanged(nameof(HasTesterPreview));
    partial void OnLastErrorTextChanged(string? value) => OnPropertyChanged(nameof(HasLastError));
    partial void OnHealthHeldTextChanged(string? value) => OnPropertyChanged(nameof(HasHeld));

    [RelayCommand]
    private async Task ApplyPort()
    {
        if (!int.TryParse(PortText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) || port is < 1024 or > 65535)
        {
            Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, NotificationsStrings.PortHelp, PortText), ToastKind.Warning);
            return;
        }
        PortDirty = false;
        if (_automation is not null) await _automation.UpdateAsync(s => s.Server.Port = port);
    }

    [RelayCommand]
    private Task Resume() => _automation?.SetPausedAsync(false) ?? Task.CompletedTask;

    [RelayCommand]
    private void ToggleReveal()
    {
        TokenRevealed = !TokenRevealed;
        UpdateToken();
        UpdateExample();
    }

    [RelayCommand]
    private async Task CopyToken()
    {
        if (_automation?.Token is { } t && await UiHelpers.CopyTextAsync(t)) Dialogs.ShowToast(NotificationsStrings.TokenCopied, ToastKind.Success);
    }

    [RelayCommand]
    private async Task RegenerateToken()
    {
        if (_automation is null) return;
        if (!await Dialogs.ConfirmAsync(NotificationsStrings.RegenerateTitle, NotificationsStrings.RegenerateText, NotificationsStrings.Regenerate, destructive: true)) return;
        _automation.RegenerateToken();
        UpdateToken();
        UpdateExample();
    }

    [RelayCommand]
    private async Task CopyExample()
    {
        if (await UiHelpers.CopyTextAsync(ExampleText)) Dialogs.ShowToast(Strings.Copied, ToastKind.Success);
    }

    private BarNotification BuildTest() => new()
    {
        Id = "test",
        Title = string.IsNullOrWhiteSpace(TestTitle) ? null : TestTitle.Trim(),
        Text = string.IsNullOrWhiteSpace(TestText) ? null : TestText.Trim(),
        Icon = TestIcon?.Name,
        Color = TestColor?.Hex,
        TitleColor = TestColor is { Name: not "White" } c ? c.Hex : null,
        Duration = Math.Clamp(TestDuration, 1, 3600),
    };

    private void UpdatePreview() => Preview = NotificationPreview.Render(BuildTest());

    [RelayCommand]
    private void SendTest()
    {
        if (_automation is null) return;
        var r = _automation.Host.Presenter.Enqueue(BuildTest());
        if (r.Accepted) Dialogs.ShowToast(Session.IsConnected ? NotificationsStrings.Sent : NotificationsStrings.SentQueued, ToastKind.Success);
        else Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, NotificationsStrings.SendFailed, r.Errors.Count > 0 ? string.Join(", ", r.Errors) : r.Status.ToString()), ToastKind.Warning);
        _automation.RefreshHealth();
    }

    [RelayCommand]
    private void DismissItem(QueueItem item)
    {
        _automation?.Host.Presenter.Dismiss(item.Id);
        _automation?.RefreshHealth();
    }

    [RelayCommand]
    private async Task ClearQueue()
    {
        if (_automation is null) return;
        if (!await Dialogs.ConfirmAsync(NotificationsStrings.ClearTitle, NotificationsStrings.ClearText, NotificationsStrings.ClearAll, destructive: true)) return;
        _automation.Host.Presenter.Clear();
        _automation.RefreshHealth();
    }

    private void UpdateToken()
    {
        var token = _automation?.Token;
        HasToken = !string.IsNullOrEmpty(token);
        TokenDisplay = token is null ? NotificationsStrings.TokenNone : TokenRevealed ? token : new string('\u2022', 24);
        TokenHelp = _automation?.CanStoreToken == false ? NotificationsStrings.TokenHelp + " " + NotificationsStrings.TokenHelpEphemeral : NotificationsStrings.TokenHelp;
    }

    private void UpdateStatus()
    {
        if (_automation is null) return;
        var h = _automation.Health;
        var s = _automation.Settings.Server;
        var serverError = h.RecentErrors.LastOrDefault(e => e.Component == "server");
        StatusError = s.Enabled && !h.ServerRunning && serverError is not null;
        StatusOk = s.Enabled && h.ServerRunning;
        var url = $"http://127.0.0.1:{h.ServerPort ?? s.Port}";
        StatusText = !s.Enabled ? NotificationsStrings.MasterOff
            : StatusError ? string.Format(CultureInfo.CurrentCulture, NotificationsStrings.MasterError, serverError!.Message)
            : s.AllowLan ? string.Format(CultureInfo.CurrentCulture, NotificationsStrings.MasterLan, url)
            : string.Format(CultureInfo.CurrentCulture, NotificationsStrings.MasterOn, url);
    }

    private void UpdateHealth()
    {
        if (_automation is null) return;
        IsPaused = _automation.IsPaused;
        var h = _automation.Health;
        var p = h.Presenter;
        HealthBarOk = p.Connected;
        HealthBarText = p.Connected ? NotificationsStrings.HealthConnected : NotificationsStrings.HealthNotConnected;
        HealthHeldText = p.HeldByTimer ? NotificationsStrings.HealthHeldTimer : p.HeldByPriority ? NotificationsStrings.HealthHeldPriority : null;
        LastErrorText = p.LastError is { Length: > 0 } le ? string.Format(CultureInfo.CurrentCulture, NotificationsStrings.LastError, le) : null;
        RequestsText = string.Format(CultureInfo.CurrentCulture, NotificationsStrings.HealthRequests, h.ServerRequests);

        var items = _automation.Host.Presenter.GetQueue();
        if (!items.Select(i => (i.Id, i.State, i.Title, i.Text)).SequenceEqual(Queue.Select(q => (q.Id, q.Info.State, q.Info.Title, q.Info.Text))))
        {
            Queue.Clear();
            foreach (var i in items) Queue.Add(new QueueItem(this, i));
            OnPropertyChanged(nameof(HasQueue));
        }
        var errors = h.RecentErrors.Reverse().Take(5).Select(e => $"{e.At.ToLocalTime():HH:mm:ss}  {e.Component}: {e.Message}").ToList();
        if (!errors.SequenceEqual(RecentErrors))
        {
            RecentErrors.Clear();
            foreach (var e in errors) RecentErrors.Add(e);
            OnPropertyChanged(nameof(HasRecentErrors));
        }
        UpdateStatus();
    }

    private void UpdateExample()
    {
        if (_automation is null) return;
        var s = _automation.Settings.Server;
        var port = s.Port;
        var needToken = s.AllowLan || s.RequireTokenOnLoopback;
        var real = TokenRevealed && _automation.Token is { } t ? t : null;
        var local = $"http://127.0.0.1:{port}";
        var lan = $"http://{(s.AllowLan ? LocalAddress() : "<this-pc-address>")}:{port}";
        ExampleText = ExampleIndex switch
        {
            1 => Examples.PowerShell(local, needToken, real),
            2 => Examples.Python(local, needToken, real),
            3 => Examples.HomeAssistant(lan, real),
            _ => Examples.Curl(local, needToken, real),
        };
    }

    private static string LocalAddress()
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var ip = ni.GetIPProperties().UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork);
                if (ip is not null) return ip.Address.ToString();
            }
        }
        catch (Exception) { }
        return "<this-pc-address>";
    }

    // Advanced: adapters, fallback template, tester

    private void RebuildAdapters(AutomationSettings s)
    {
        var custom = s.Adapters.ToDictionary(a => a.Name, StringComparer.OrdinalIgnoreCase);
        Adapters.Clear();
        foreach (var b in BuiltInWebhookAdapters.All)
            if (!custom.ContainsKey(b.Name)) Adapters.Add(new AdapterItem(this, b, true, false));
        foreach (var c in s.Adapters)
            Adapters.Add(new AdapterItem(this, c, false, BuiltInWebhookAdapters.All.Any(b => string.Equals(b.Name, c.Name, StringComparison.OrdinalIgnoreCase))));
    }

    [RelayCommand]
    private void AddAdapter()
    {
        _editingAdapter = null;
        AdapterEditorText = AdapterToJson(new WebhookAdapterDefinition
        {
            Name = "printer",
            Description = "3D printer job updates",
            Template = new NotificationTemplate { Title = "3D printer", Text = "{{job.file}} {{job.state|lower}}", Icon = "gear", Duration = "20" },
            Rules = [new WebhookRule { When = new() { ["job.state"] = "FAILED|ERROR" }, Set = new NotificationTemplate { Icon = "error", Priority = "90" } }],
        });
        AdapterEditorError = null;
        IsEditingAdapter = true;
    }

    [RelayCommand]
    private void EditAdapter(AdapterItem item)
    {
        _editingAdapter = item.IsCustom ? item.Name : null;
        AdapterEditorText = AdapterToJson(item.Definition);
        AdapterEditorError = null;
        IsEditingAdapter = true;
    }

    [RelayCommand]
    private void CancelAdapter()
    {
        IsEditingAdapter = false;
        AdapterEditorError = null;
    }

    [RelayCommand]
    private async Task SaveAdapter()
    {
        if (_automation is null) return;
        WebhookAdapterDefinition def;
        try { def = ParseAdapter(AdapterEditorText); }
        catch (Exception ex) { AdapterEditorError = string.Format(CultureInfo.CurrentCulture, NotificationsStrings.InvalidJson, ex.Message); return; }
        if (!WebhookMapper.IsValidName(def.Name)) { AdapterEditorError = NotificationsStrings.InvalidName; return; }
        var replacing = _editingAdapter;
        await _automation.UpdateAsync(s =>
        {
            s.Adapters.RemoveAll(a => string.Equals(a.Name, def.Name, StringComparison.OrdinalIgnoreCase)
                || (replacing is not null && string.Equals(a.Name, replacing, StringComparison.OrdinalIgnoreCase)));
            s.Adapters.Add(def);
        });
        IsEditingAdapter = false;
        AdapterEditorError = null;
        Dialogs.ShowToast(NotificationsStrings.Saved, ToastKind.Success);
    }

    [RelayCommand]
    private async Task DeleteAdapter(AdapterItem item)
    {
        if (_automation is null || item.IsBuiltIn) return;
        if (!await Dialogs.ConfirmAsync(NotificationsStrings.DeleteAdapterTitle,
                string.Format(CultureInfo.CurrentCulture, NotificationsStrings.DeleteAdapterText, item.Name), NotificationsStrings.Delete, destructive: true)) return;
        await _automation.UpdateAsync(s => s.Adapters.RemoveAll(a => string.Equals(a.Name, item.Name, StringComparison.OrdinalIgnoreCase)));
    }

    [RelayCommand]
    private async Task SaveFallback()
    {
        if (_automation is null) return;
        NotificationTemplate t;
        try { t = ParseTemplate(FallbackText); }
        catch (Exception ex) { FallbackError = string.Format(CultureInfo.CurrentCulture, NotificationsStrings.InvalidJson, ex.Message); return; }
        FallbackError = null;
        await _automation.UpdateAsync(s => s.FallbackTemplate = t);
        Dialogs.ShowToast(NotificationsStrings.Saved, ToastKind.Success);
    }

    [RelayCommand]
    private async Task ResetFallback()
    {
        if (_automation is null) return;
        FallbackError = null;
        await _automation.UpdateAsync(s => s.FallbackTemplate = null);
        FallbackText = TemplateToJson(BuiltInWebhookAdapters.DefaultFallback);
    }

    [RelayCommand]
    private void RunTester()
    {
        if (_automation is null) return;
        TesterPreview = null;
        JsonNode? payload;
        try { payload = JsonNode.Parse(TesterPayload, documentOptions: Lenient); }
        catch (Exception ex) { TesterResult = string.Format(CultureInfo.CurrentCulture, NotificationsStrings.InvalidJson, ex.Message); return; }
        NotificationTemplate? fallback = null;
        try { fallback = ParseTemplate(FallbackText); }
        catch (Exception) { fallback = _automation.Settings.FallbackTemplate; }
        var name = string.IsNullOrWhiteSpace(TesterHook) ? "custom" : TesterHook.Trim();
        var r = new WebhookMapper(_automation.Settings.Adapters, fallback).Map(name, payload);
        TesterResult = r.Outcome switch
        {
            WebhookOutcome.Skip => string.Format(CultureInfo.CurrentCulture, NotificationsStrings.TesterSkip, r.Adapter),
            WebhookOutcome.Dismiss => string.Format(CultureInfo.CurrentCulture, NotificationsStrings.TesterDismiss, r.DismissId, r.Adapter),
            WebhookOutcome.Notify when r.Notification is { } n => string.Format(CultureInfo.CurrentCulture, NotificationsStrings.TesterNotify, r.Adapter,
                string.Join("  |  ", new[] { n.Title, n.Text }.Where(x => !string.IsNullOrWhiteSpace(x)))),
            _ => r.Error ?? r.Outcome.ToString(),
        };
        if (r.Notification is { } note) TesterPreview = NotificationPreview.Render(note);
    }

    private static string AdapterToJson(WebhookAdapterDefinition d)
    {
        var node = JsonNode.Parse(new AutomationSettings { Adapters = [d] }.ToJson())!["adapters"]![0]!;
        return node.ToJsonString(Indented);
    }

    private static WebhookAdapterDefinition ParseAdapter(string json)
    {
        var node = JsonNode.Parse(json, documentOptions: Lenient) ?? throw new JsonException("empty");
        var s = AutomationSettings.FromJson(new JsonObject { ["adapters"] = new JsonArray(node) }.ToJsonString());
        return s.Adapters.Single();
    }

    private static string TemplateToJson(NotificationTemplate t)
    {
        var node = JsonNode.Parse(new AutomationSettings { FallbackTemplate = t }.ToJson())!["fallback_template"]!;
        return node.ToJsonString(Indented);
    }

    private static NotificationTemplate ParseTemplate(string json)
    {
        var node = JsonNode.Parse(json, documentOptions: Lenient) ?? throw new JsonException("empty");
        return AutomationSettings.FromJson(new JsonObject { ["fallback_template"] = node }.ToJsonString()).FallbackTemplate ?? throw new JsonException("empty");
    }

    public override void Dispose()
    {
        _tick.Stop();
        if (_automation is not null)
        {
            _automation.PropertyChanged -= OnAutomation;
            _automation.SettingsChanged -= OnSettingsChanged;
        }
        Services.Settings.PropertyChanged -= OnAppSettings;
        Session.PropertyChanged -= OnSession;
        base.Dispose();
    }
}

internal static class Examples
{
    private const string Body = "{\"title\":\"Build\",\"text\":\"All tests passed\",\"icon\":\"check\",\"duration\":10}";

    public static string Curl(string url, bool token, string? real)
    {
        var auth = token ? $"  -H \"Authorization: Bearer {real ?? "$BAR_TOKEN"}\" \\\n" : "";
        return $"curl -X POST {url}/v1/notify \\\n{auth}  -H \"Content-Type: application/json\" \\\n  -d '{Body}'\n\n" +
               $"# remove it again (same id)\ncurl -X DELETE {url}/v1/notify/build{(token ? $" -H \"Authorization: Bearer {real ?? "$BAR_TOKEN"}\"" : "")}";
    }

    public static string PowerShell(string url, bool token, string? real)
    {
        var headers = token ? $"$headers = @{{ Authorization = \"Bearer {real ?? "$env:BAR_TOKEN"}\" }}\n" : "";
        var use = token ? " -Headers $headers" : "";
        return "$body = @{ id = \"build\"; title = \"Build\"; text = \"All tests passed\"; icon = \"check\"; duration = 10 } | ConvertTo-Json\n" +
               headers +
               $"Invoke-RestMethod -Method Post -Uri {url}/v1/notify -ContentType \"application/json\" -Body $body{use}";
    }

    public static string Python(string url, bool token, string? real)
    {
        var auth = !token ? ""
            : real is not null ? $"    req.add_header(\"Authorization\", \"Bearer {real}\")\n"
            : "    req.add_header(\"Authorization\", \"Bearer \" + os.environ[\"BAR_TOKEN\"])\n";
        return "import json, os, urllib.request\n\n" +
               "def notify(text, **fields):\n" +
               "    data = json.dumps({\"text\": text, **fields}).encode()\n" +
               $"    req = urllib.request.Request(\"{url}/v1/notify\", data=data, method=\"POST\",\n" +
               "                                 headers={\"Content-Type\": \"application/json\"})\n" +
               auth +
               "    with urllib.request.urlopen(req, timeout=5) as r:\n" +
               "        return json.load(r)\n\n" +
               "notify(\"Backup finished\", title=\"NAS\", icon=\"check\", duration=15)";
    }

    public static string HomeAssistant(string url, string? real) =>
        "# configuration.yaml (turn on \"Other devices on my network\")\n" +
        "rest_command:\n" +
        "  busy_bar_notify:\n" +
        $"    url: \"{url}/v1/hooks/homeassistant\"\n" +
        "    method: POST\n" +
        "    content_type: \"application/json\"\n" +
        "    headers:\n" +
        (real is not null ? $"      Authorization: \"Bearer {real}\"\n" : "      Authorization: !secret busy_bar_token   # \"Bearer <token>\" in secrets.yaml\n") +
        "    payload: '{\"title\": \"{{ title }}\", \"message\": \"{{ message }}\", \"data\": {\"icon\": \"{{ icon | default(''home'') }}\"}}'\n\n" +
        "# in an automation:\n" +
        "#   action: rest_command.busy_bar_notify\n" +
        "#   data: { title: \"Door\", message: \"Front door opened\", icon: \"warning\" }";
}
