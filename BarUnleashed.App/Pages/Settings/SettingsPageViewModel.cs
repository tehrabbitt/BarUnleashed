// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Globalization;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BarUnleashed.App.Services;
using BarUnleashed.App.Shell;
using BarUnleashed.Core.Models;
using BarUnleashed.Link.Stream;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LinkBle = BarUnleashed.Link.Stream.BleStatus;
using TimezoneInfo = BarUnleashed.Core.Models.TimezoneInfo;

namespace BarUnleashed.App.Pages.Settings;

public static class SettingsPage
{
    static SettingsPage()
    {
        ViewRegistry.Register<NameEditorViewModel, NameEditorView>();
        ViewRegistry.Register<TimezonePickerViewModel, TimezonePickerView>();
        ViewRegistry.Register<MatterPairingViewModel, MatterPairingView>();
    }

    public static PageDescriptor Descriptor { get; } =
        PageDescriptor.Create<SettingsPageView, SettingsPageViewModel>(PageIds.Settings, Strings.PageSettings, "Icon.Settings", 30, s => new SettingsPageViewModel(s))
        with { HomeTileText = Strings.HomeTileSettings };
}

public enum BleUiState { Unknown, Off, Starting, Waiting, Paired, Connected, Error }

public sealed partial class SettingsPageViewModel : PageViewModel
{
    private const string KeyVolumeBeforeMute = "settings.volume_before_mute";

    private readonly ThrottledSender _brightnessSender;
    private readonly ThrottledSender _volumeSender;
    private readonly DispatcherTimer _clockTick;
    private bool _applying;
    private string? _timezoneName;
    private List<TimezoneInfo>? _tzList;
    private DateTime _bleChangedAt = DateTime.MinValue;

    public SettingsPageViewModel(AppServices services) : base(services)
    {
        _brightnessSender = new ThrottledSender((v, _) => Session.RunAsync((c, ct) => c.Display.SetBrightnessAsync(Brightness.Fixed(v), ct), toastErrors: true));
        _volumeSender = new ThrottledSender((v, settled) => Session.RunAsync((c, ct) => c.Audio.SetVolumeAsync(v, silent: !settled, ct)));
        _clockTick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clockTick.Tick += (_, _) => UpdateClock();
        Session.PropertyChanged += OnSession;
        Session.Connected += OnConnected;
        Services.Settings.PropertyChanged += OnSettings;
        ApplyLive();
        RefreshStatic();
    }

    public SettingsService Settings => Services.Settings;

    [ObservableProperty] public partial bool IsConnected { get; private set; }
    [ObservableProperty] public partial bool IsAdvanced { get; private set; }

    [ObservableProperty] public partial string DeviceName { get; private set; } = "";

    [ObservableProperty] public partial bool BrightnessAuto { get; set; }
    [ObservableProperty] public partial double BrightnessLevel { get; set; } = 50;
    [ObservableProperty] public partial string BrightnessText { get; private set; } = "";

    [ObservableProperty] public partial double Volume { get; set; } = 50;
    [ObservableProperty] public partial bool IsMuted { get; set; }
    [ObservableProperty] public partial string VolumeText { get; private set; } = "";

    [ObservableProperty] public partial string TimezoneText { get; private set; } = "";
    [ObservableProperty] public partial bool CanPickTimezone { get; private set; }
    [ObservableProperty] public partial string DeviceTimeText { get; private set; } = "";
    [ObservableProperty] public partial string ClockStatus { get; private set; } = "";
    [ObservableProperty] public partial bool ClockOff { get; private set; }
    [ObservableProperty] public partial bool IsSettingClock { get; private set; }

    [ObservableProperty] public partial BleUiState Ble { get; private set; }
    [ObservableProperty] public partial string BleText { get; private set; } = "";
    [ObservableProperty] public partial bool BleOn { get; set; }
    [ObservableProperty] public partial bool BleBusy { get; private set; }
    [ObservableProperty] public partial bool CanForgetBle { get; private set; }

    [ObservableProperty] public partial bool MatterSupported { get; private set; } = true;
    [ObservableProperty] public partial string MatterText { get; private set; } = "";
    [ObservableProperty] public partial bool CanForgetMatter { get; private set; }
    [ObservableProperty] public partial bool MatterBusy { get; private set; }

    [ObservableProperty] public partial string ForgetBarText { get; private set; } = "";
    [ObservableProperty] public partial bool CanForgetBar { get; private set; }

    [ObservableProperty] public partial bool AccountSupported { get; private set; }
    [ObservableProperty] public partial string AccountText { get; private set; } = "";
    [ObservableProperty] public partial bool AccountLinked { get; private set; }
    [ObservableProperty] public partial bool StorageSupported { get; private set; }
    [ObservableProperty] public partial string StorageText { get; private set; } = "";
    [ObservableProperty] public partial string StorageFreeText { get; private set; } = "";
    [ObservableProperty] public partial double StorageFraction { get; private set; }
    [ObservableProperty] public partial bool LogDumpSupported { get; private set; }
    [ObservableProperty] public partial bool IsDumpingLog { get; private set; }

    public bool ShowAdvancedDevice => IsAdvanced && IsConnected;
    public string LogDumpText => LogDumpSupported ? SettingsStrings.LogDumpHelp : SettingsStrings.LogDumpUnsupported;

    partial void OnLogDumpSupportedChanged(bool value) => OnPropertyChanged(nameof(LogDumpText));

    private bool _deviceLoaded;
    public override bool IsReadyForScreenshot => IsLoaded && (!Session.IsConnected || _deviceLoaded);

    partial void OnIsAdvancedChanged(bool value) => OnPropertyChanged(nameof(ShowAdvancedDevice));

    partial void OnIsConnectedChanged(bool value) => OnPropertyChanged(nameof(ShowAdvancedDevice));

    protected override async Task OnNavigatedToAsync(object? parameter, CancellationToken ct)
    {
        _clockTick.Start();
        RefreshStatic();
        IsBusy = true;
        try { await LoadAsync(ct); }
        finally { IsBusy = false; }
        _ = RunDemoAsync();
    }

    protected override void OnNavigatedFrom() => _clockTick.Stop();

    private async void OnConnected(object? sender, EventArgs e)
    {
        RefreshStatic();
        if (!_clockTick.IsEnabled) return;
        try { await LoadAsync(PageToken); }
        catch (Exception ex) { Dialogs.ShowError(ex); }
    }

    private void OnSession(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DeviceSession.Live):
                ApplyLive();
                break;
            case nameof(DeviceSession.Status) or nameof(DeviceSession.Capabilities) or nameof(DeviceSession.ClockOffset)
                or nameof(DeviceSession.ClockMismatch) or nameof(DeviceSession.CurrentDevice) or nameof(DeviceSession.DeviceStatus):
                RefreshStatic();
                break;
        }
    }

    private void OnSettings(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsService.AdvancedMode))
        {
            RefreshStatic();
            if (IsAdvanced && IsConnected && _clockTick.IsEnabled) _ = LoadAdvancedAsync(PageToken);
        }
    }

    private void RefreshStatic()
    {
        IsConnected = Session.IsConnected;
        IsAdvanced = Settings.AdvancedMode;
        var caps = Session.Capabilities;
        MatterSupported = caps?.MayBeSupported("GET", "/api/smart_home/pairing") ?? true;
        CanPickTimezone = caps?.MayBeSupported("GET", "/api/time/tzlist") ?? true;
        LogDumpSupported = caps?.LogDump ?? false;
        AccountSupported = caps?.MayBeSupported("GET", "/api/account/info") ?? false;
        StorageSupported = caps?.MayBeSupported("GET", "/api/storage/status") ?? false;

        var serial = Session.CurrentDevice?.SerialNumber ?? Session.DeviceStatus?.Device?.SerialNumber ?? Settings.Current.LastDeviceSerial;
        var known = serial is null ? null : Settings.Store.FindDevice(serial);
        CanForgetBar = known is not null;
        ForgetBarText = known is null
            ? SettingsStrings.ForgetBarNone
            : string.Format(CultureInfo.CurrentCulture, SettingsStrings.ForgetBarHelp, known.Name ?? Session.DisplayName);
        UpdateClock();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        if (!Session.IsConnected) return;
        var live = Session.Live;
        if (live.Name is null)
        {
            var n = await Session.RunAsync((c, t) => c.Name.GetAsync(t), toastErrors: false, ct);
            if (n is not null && Session.Live.Name is null) { DeviceName = n; }
        }
        if (live.Brightness is null)
        {
            var b = await Session.RunAsync<object>(async (c, t) => await c.Display.GetBrightnessAsync(t), toastErrors: false, ct);
            if (b is Brightness br && Session.Live.Brightness is null) Apply(() => { BrightnessAuto = br.IsAuto; if (!br.IsAuto) BrightnessLevel = br.Level; });
        }
        if (live.Volume is null)
        {
            var v = await Session.RunAsync<object>(async (c, t) => await c.Audio.GetVolumeAsync(t), toastErrors: false, ct);
            if (v is int vol && Session.Live.Volume is null) Apply(() => { Volume = vol; IsMuted = vol == 0; });
        }
        if (live.Timezone is null)
        {
            var tz = await Session.RunAsync((c, t) => c.Time.GetTimezoneAsync(t), toastErrors: false, ct);
            if (tz is not null && Session.Live.Timezone is null)
            {
                _timezoneName = tz.Name;
                TimezoneText = TimezoneLabel(tz.Name, TimezoneItem.ParseOffset(tz.Offset));
            }
        }
        if (live.Ble is null)
        {
            var ble = await Session.RunAsync((c, t) => c.Ble.GetStatusAsync(t), toastErrors: false, ct);
            if (ble is not null && Session.Live.Ble is null) SetBle(MapBle(ble.Status));
        }
        if (live.Matter is null && MatterSupported)
        {
            var m = await Session.RunAsync((c, t) => c.SmartHome.GetPairingAsync(t), toastErrors: false, ct);
            if (m is not null && Session.Live.Matter is null)
                SetMatter(m.FabricCount, m.LatestPairingStatus?.Value switch
                {
                    SmartHomePairingState.Started => MatterCommissioning.Started,
                    SmartHomePairingState.Failed => MatterCommissioning.Failed,
                    SmartHomePairingState.CompletedSuccessfully => MatterCommissioning.CompletedSuccessfully,
                    _ => MatterCommissioning.NeverStarted,
                });
            else if (m is null) MatterSupported = false;
        }
        UpdateTexts();
        if (IsAdvanced) await LoadAdvancedAsync(ct);
        _deviceLoaded = true;
        OnPropertyChanged(nameof(IsReadyForScreenshot));
    }

    private async Task LoadAdvancedAsync(CancellationToken ct)
    {
        if (!Session.IsConnected) return;
        if (AccountSupported)
        {
            var info = await Session.RunAsync((c, t) => c.Account.GetInfoAsync(t), toastErrors: false, ct);
            var status = info is { Linked: true } ? await Session.RunAsync((c, t) => c.Account.GetStatusAsync(t), toastErrors: false, ct) : null;
            if (info is null) AccountSupported = false;
            else
            {
                AccountLinked = info.Linked;
                var online = status?.Status switch
                {
                    AccountConnectionStatus.Connected => SettingsStrings.AccountOnline,
                    AccountConnectionStatus.Disconnected or AccountConnectionStatus.Error => SettingsStrings.AccountOffline,
                    _ => null,
                };
                var main = !info.Linked ? SettingsStrings.AccountNotLinked
                    : string.IsNullOrWhiteSpace(info.Email) ? SettingsStrings.AccountLinkedNoMail
                    : string.Format(CultureInfo.CurrentCulture, SettingsStrings.AccountLinked, info.Email);
                AccountText = online is null ? main : $"{main}, {online}";
            }
        }
        if (StorageSupported)
        {
            var st = await Session.RunAsync((c, t) => c.Storage.GetStatusAsync(t), toastErrors: false, ct);
            if (st is null) StorageSupported = false;
            else
            {
                var total = st.TotalBytes > 0 ? st.TotalBytes : st.UsedBytes + st.FreeBytes;
                StorageFraction = total > 0 ? Math.Clamp((double)st.UsedBytes / total, 0, 1) : 0;
                StorageText = string.Format(CultureInfo.CurrentCulture, SettingsStrings.StorageValue, FormatBytes(st.UsedBytes), FormatBytes(total));
                StorageFreeText = string.Format(CultureInfo.CurrentCulture, SettingsStrings.StorageFree, FormatBytes(st.FreeBytes));
            }
        }
    }

    public static string FormatBytes(long b) => b switch
    {
        >= 1L << 30 => string.Create(CultureInfo.CurrentCulture, $"{b / (double)(1L << 30):0.0} GB"),
        >= 1L << 20 => string.Create(CultureInfo.CurrentCulture, $"{b / (double)(1L << 20):0.0} MB"),
        >= 1L << 10 => string.Create(CultureInfo.CurrentCulture, $"{b / 1024.0:0} KB"),
        _ => string.Create(CultureInfo.CurrentCulture, $"{b} B"),
    };

    private void Apply(Action a)
    {
        _applying = true;
        try { a(); }
        finally { _applying = false; }
    }

    private void ApplyLive()
    {
        var l = Session.Live;
        if (l.Name is { } n) DeviceName = n;
        else if (!Session.IsConnected) DeviceName = "";
        else if (DeviceName.Length == 0) DeviceName = Session.DisplayName;

        Apply(() =>
        {
            if (l.Brightness is { } b && !_brightnessSender.IsEditing)
            {
                BrightnessAuto = b.IsAutomatic;
                BrightnessLevel = b.IsAutomatic ? b.ActualLevel : b.ManualLevel ?? b.ActualLevel;
            }
            if (l.Volume is { } v && !_volumeSender.IsEditing)
            {
                Volume = v;
                IsMuted = v == 0;
            }
        });
        if (l.Timezone is { } tz)
        {
            _timezoneName = tz.Name;
            TimezoneText = TimezoneLabel(tz.Name, tz.OffsetMinutes);
        }
        if (l.Ble is { } ble && DateTime.UtcNow - _bleChangedAt > TimeSpan.FromSeconds(1)) SetBle(MapBle(ble.Status));
        if (l.Matter is { } m) SetMatter(m.FabricCount, m.Commissioning);
        UpdateTexts();
    }

    private static string TimezoneLabel(string name, int offsetMinutes)
    {
        var city = TimezoneItem.CityOf(name);
        var off = TimezoneItem.FormatOffset(offsetMinutes);
        return city == off ? city : $"{city}, {off}";
    }

    private void UpdateTexts()
    {
        BrightnessText = BrightnessAuto
            ? (Session.Live.Brightness is { } b ? string.Format(CultureInfo.CurrentCulture, SettingsStrings.BrightnessAutoValue, b.ActualLevel) : SettingsStrings.BrightnessAuto)
            : string.Create(CultureInfo.CurrentCulture, $"{(int)Math.Round(BrightnessLevel)}%");
        VolumeText = IsMuted || Volume <= 0 ? SettingsStrings.VolumeMuted : string.Create(CultureInfo.CurrentCulture, $"{(int)Math.Round(Volume)}%");
    }

    private void UpdateClock()
    {
        if (!Session.IsConnected)
        {
            DeviceTimeText = "--:--:--";
            ClockStatus = SettingsStrings.ClockUnknown;
            ClockOff = false;
            return;
        }
        var offsetMin = Session.Live.Timezone?.OffsetMinutes;
        var now = Session.Clock.Now;
        var local = offsetMin is { } m ? now.ToOffset(TimeSpan.FromMinutes(m)) : now.ToLocalTime();
        DeviceTimeText = local.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        if (Session.ClockOffset is not { } off) { ClockStatus = SettingsStrings.ClockUnknown; ClockOff = false; return; }
        ClockOff = Session.ClockMismatch;
        ClockStatus = !Session.ClockMismatch ? SettingsStrings.ClockInSync
            : string.Format(CultureInfo.CurrentCulture, off > TimeSpan.Zero ? SettingsStrings.ClockAhead : SettingsStrings.ClockBehind, SessionBanners.FormatOffset(off));
    }

    private static BleUiState MapBle(BleState s) => s switch
    {
        BleState.Disabled => BleUiState.Off,
        BleState.Reset or BleState.Initialization => BleUiState.Starting,
        BleState.Enabled => BleUiState.Waiting,
        BleState.Connectable => BleUiState.Paired,
        BleState.Connected => BleUiState.Connected,
        BleState.Error => BleUiState.Error,
        _ => BleUiState.Unknown,
    };

    private static BleUiState MapBle(LinkBle s) => s switch
    {
        LinkBle.Ready => BleUiState.Off,
        LinkBle.Reset or LinkBle.Initialization => BleUiState.Starting,
        LinkBle.Advertising => BleUiState.Waiting,
        LinkBle.Connectable => BleUiState.Paired,
        LinkBle.Connected => BleUiState.Connected,
        _ => BleUiState.Error,
    };

    private void SetBle(BleUiState s)
    {
        Ble = s;
        BleText = s switch
        {
            BleUiState.Off => SettingsStrings.BleOff,
            BleUiState.Starting => SettingsStrings.BleStarting,
            BleUiState.Waiting => SettingsStrings.BleWaiting,
            BleUiState.Paired => SettingsStrings.BlePaired,
            BleUiState.Connected => SettingsStrings.BleConnected,
            BleUiState.Error => SettingsStrings.BleError,
            _ => "",
        };
        Apply(() => BleOn = s is BleUiState.Waiting or BleUiState.Paired or BleUiState.Connected or BleUiState.Starting);
        CanForgetBle = s is BleUiState.Paired or BleUiState.Connected && (Session.Capabilities?.MayBeSupported("DELETE", "/api/ble/pairing") ?? true);
    }

    private void SetMatter(int fabrics, MatterCommissioning commissioning)
    {
        CanForgetMatter = fabrics > 0;
        MatterText = commissioning == MatterCommissioning.Started ? SettingsStrings.MatterPairing
            : fabrics == 1 ? SettingsStrings.MatterOne
            : fabrics > 1 ? string.Format(CultureInfo.CurrentCulture, SettingsStrings.MatterMany, fabrics)
            : commissioning == MatterCommissioning.Failed ? SettingsStrings.MatterFailed
            : SettingsStrings.MatterNone;
    }

    partial void OnBrightnessLevelChanged(double value)
    {
        if (_applying) { UpdateTexts(); return; }
        var level = (int)Math.Round(value);
        if (BrightnessAuto) Apply(() => BrightnessAuto = false);
        UpdateTexts();
        _brightnessSender.Push(level);
    }

    partial void OnBrightnessAutoChanged(bool value)
    {
        UpdateTexts();
        if (_applying) return;
        var level = (int)Math.Round(BrightnessLevel);
        _ = Session.RunAsync((c, ct) => c.Display.SetBrightnessAsync(value ? Brightness.Auto : Brightness.Fixed(level), ct));
    }

    partial void OnVolumeChanged(double value)
    {
        if (_applying) { UpdateTexts(); return; }
        var v = (int)Math.Round(value);
        if (IsMuted != (v == 0)) Apply(() => IsMuted = v == 0);
        UpdateTexts();
        _volumeSender.Push(v);
    }

    partial void OnIsMutedChanged(bool value)
    {
        UpdateTexts();
        if (_applying) return;
        int target;
        if (value)
        {
            if (Volume > 0) Settings.Set(KeyVolumeBeforeMute, ((int)Math.Round(Volume)).ToString(CultureInfo.InvariantCulture));
            target = 0;
        }
        else
        {
            target = int.TryParse(Settings.Get(KeyVolumeBeforeMute), NumberStyles.Integer, CultureInfo.InvariantCulture, out var prev) && prev > 0 ? prev : 50;
        }
        Apply(() => Volume = target);
        UpdateTexts();
        _ = Session.RunAsync((c, ct) => c.Audio.SetVolumeAsync(target, silent: value, ct));
    }

    partial void OnBleOnChanged(bool value)
    {
        if (_applying) return;
        _ = ToggleBleAsync(value);
    }

    private async Task ToggleBleAsync(bool on)
    {
        if (!on && Session.Live.Ble?.Status == LinkBle.Connected)
        {
            if (!await Dialogs.ConfirmAsync(SettingsStrings.BleDisableTitle, SettingsStrings.BleDisableText, SettingsStrings.BleDisableConfirm, destructive: true))
            {
                Apply(() => BleOn = true);
                return;
            }
        }
        BleBusy = true;
        try
        {
            var ok = await Session.RunAsync((c, ct) => on ? c.Ble.EnableAsync(ct) : c.Ble.DisableAsync(ct));
            if (ok)
            {
                _bleChangedAt = DateTime.UtcNow;
                var st = await Session.RunAsync((c, ct) => c.Ble.GetStatusAsync(ct), toastErrors: false);
                SetBle(st is not null ? MapBle(st.Status) : on ? BleUiState.Waiting : BleUiState.Off);
            }
            else Apply(() => BleOn = !on);
        }
        finally { BleBusy = false; }
    }

    [RelayCommand]
    private async Task ForgetBle()
    {
        if (!await Dialogs.ConfirmAsync(SettingsStrings.BleForgetTitle, SettingsStrings.BleForgetText, SettingsStrings.BleForget, destructive: true)) return;
        BleBusy = true;
        try
        {
            if (await Session.RunAsync((c, ct) => c.Ble.ForgetPairingAsync(ct)))
            {
                Dialogs.ShowToast(SettingsStrings.BleForgotten, ToastKind.Success);
                _bleChangedAt = DateTime.UtcNow;
                var st = await Session.RunAsync((c, ct) => c.Ble.GetStatusAsync(ct), toastErrors: false);
                if (st is not null) SetBle(MapBle(st.Status));
            }
        }
        finally { BleBusy = false; }
    }

    [RelayCommand]
    private async Task Rename()
    {
        var vm = new NameEditorViewModel(Services, DeviceName);
        if (await Dialogs.ShowSheetAsync(SettingsStrings.NameEditTitle, vm, 460) is string name) DeviceName = name;
    }

    [RelayCommand]
    private async Task PickTimezone()
    {
        _tzList ??= (await Session.RunAsync<object>(async (c, ct) => await c.Time.GetTimezoneListAsync(ct), ct: PageToken) as IReadOnlyList<TimezoneInfo>)?.ToList();
        if (_tzList is null || _tzList.Count == 0)
        {
            Dialogs.ShowToast(SettingsStrings.TimezoneUnsupported, ToastKind.Warning);
            return;
        }
        var vm = new TimezonePickerViewModel(Services, _tzList.Select(t => TimezoneItem.From(t, _timezoneName)));
        if (await Dialogs.ShowSheetAsync(SettingsStrings.TimezonePick, vm, 520) is TimezoneItem picked)
        {
            _timezoneName = picked.Name;
            TimezoneText = picked.Label;
        }
    }

    [RelayCommand]
    private async Task SetClock()
    {
        IsSettingClock = true;
        try { await Session.SetDeviceClockAsync(); }
        finally { IsSettingClock = false; UpdateClock(); }
    }

    [RelayCommand]
    private async Task PairMatter()
    {
        MatterBusy = true;
        SmartHomePairingPayload? payload;
        try { payload = await Session.RunAsync((c, ct) => c.SmartHome.StartPairingAsync(ct), ct: PageToken); }
        finally { MatterBusy = false; }
        if (payload is null) return;
        var vm = new MatterPairingViewModel(Services, payload);
        await Dialogs.ShowSheetAsync(SettingsStrings.MatterSheetTitle, vm, 480);
        vm.Stop();
    }

    [RelayCommand]
    private async Task ForgetMatter()
    {
        if (!await Dialogs.ConfirmAsync(SettingsStrings.MatterForgetTitle, SettingsStrings.MatterForgetText, SettingsStrings.MatterForgetConfirm, destructive: true)) return;
        MatterBusy = true;
        try
        {
            if (await Session.RunAsync((c, ct) => c.SmartHome.EraseAllPairingsAsync(ct)))
            {
                Dialogs.ShowToast(SettingsStrings.MatterForgotten, ToastKind.Info);
                SetMatter(0, MatterCommissioning.NeverStarted);
            }
        }
        finally { MatterBusy = false; }
    }

    [RelayCommand]
    private async Task ForgetBar()
    {
        var serial = Session.CurrentDevice?.SerialNumber ?? Session.DeviceStatus?.Device?.SerialNumber ?? Settings.Current.LastDeviceSerial;
        var known = serial is null ? null : Settings.Store.FindDevice(serial);
        if (known is null) return;
        var label = known.Name ?? Session.DisplayName;
        if (!await Dialogs.ConfirmAsync(SettingsStrings.ForgetBarTitle, string.Format(CultureInfo.CurrentCulture, SettingsStrings.ForgetBarText, label),
                SettingsStrings.ForgetBarConfirm, destructive: true)) return;
        Settings.Store.RemoveDevice(known.SerialNumber);
        if (Settings.Current.LastDeviceSerial == known.SerialNumber) Settings.Current.LastDeviceSerial = null;
        Settings.Save();
        Dialogs.ShowToast(SettingsStrings.ForgetBarDone, ToastKind.Success);
        RefreshStatic();
    }

    [RelayCommand]
    private async Task Unlink()
    {
        if (!await Dialogs.ConfirmAsync(SettingsStrings.AccountUnlinkTitle, SettingsStrings.AccountUnlinkText, SettingsStrings.AccountUnlink, destructive: true)) return;
        if (await Session.RunAsync((c, ct) => c.Account.UnlinkAsync(ct)))
        {
            Dialogs.ShowToast(SettingsStrings.AccountUnlinkDone, ToastKind.Success);
            await LoadAdvancedAsync(PageToken);
        }
    }

    [RelayCommand]
    private async Task SaveLog()
    {
        var top = UiHelpers.MainTopLevel;
        if (top?.StorageProvider is not { CanSave: true } sp) return;
        var file = await sp.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = SettingsStrings.LogDumpPicker,
            SuggestedFileName = $"busybar-log-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
            DefaultExtension = "txt",
            FileTypeChoices = [new FilePickerFileType("Text") { Patterns = ["*.txt", "*.log"] }, FilePickerFileTypes.All],
        });
        if (file is null) return;
        IsDumpingLog = true;
        try
        {
            var dump = await Session.RunAsync((c, ct) => c.System.DumpLogAsync(null, ct), ct: PageToken);
            if (dump?.Path is not { Length: > 0 } path) return;
            await using var stream = await file.OpenWriteAsync();
            var bytes = await Session.RunAsync<object>(async (c, ct) => await c.Storage.ReadToAsync(path, stream, null, ct), ct: PageToken);
            if (bytes is not null) Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, SettingsStrings.LogDumpDone, file.Name), ToastKind.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Dialogs.ShowError(ex); }
        finally { IsDumpingLog = false; }
    }

    [RelayCommand] private void ConnectHelp() => Navigation.Navigate(PageIds.Connect);

    private bool _demoDone;

    private async Task RunDemoAsync()
    {
        var demo = Services.Options.Demo;
        if (_demoDone) return;
        _demoDone = true;
        if (demo is null || !demo.StartsWith("settings-", StringComparison.Ordinal)) return;
        for (var i = 0; i < 100 && !(Session.IsConnected && _deviceLoaded); i++) await Task.Delay(100);
        await Task.Delay(300);
        switch (demo)
        {
            case "settings-rename": _ = RenameCommand.ExecuteAsync(null); break;
            case "settings-rename-error":
                var vm = new NameEditorViewModel(Services, "A name that is far too long");
                _ = Dialogs.ShowSheetAsync(SettingsStrings.NameEditTitle, vm, 460);
                await Task.Delay(100);
                _ = vm.SaveCommand.ExecuteAsync(null);
                break;
            case "settings-timezone": _ = PickTimezoneCommand.ExecuteAsync(null); break;
            case "settings-matter": _ = PairMatterCommand.ExecuteAsync(null); break;
            case "settings-forget-matter": _ = ForgetMatterCommand.ExecuteAsync(null); break;
            case "settings-forget-bar": _ = ForgetBarCommand.ExecuteAsync(null); break;
            case "settings-unlink": _ = UnlinkCommand.ExecuteAsync(null); break;
            case "settings-bar-change":
                await Task.Delay(400);
                if (Program.Simulator is { } sim)
                    lock (sim.State.Sync)
                    {
                        sim.State.Volume = 0;
                        sim.State.BrightnessAuto = false;
                        sim.State.Brightness = 20;
                        sim.State.BleStatus = "connected";
                        sim.State.Notify(BarUnleashed.Simulator.StateKind.AudioVolume);
                        sim.State.Notify(BarUnleashed.Simulator.StateKind.Brightness);
                        sim.State.Notify(BarUnleashed.Simulator.StateKind.Ble);
                    }
                break;
        }
    }

    public override void Dispose()
    {
        _clockTick.Stop();
        Session.PropertyChanged -= OnSession;
        Session.Connected -= OnConnected;
        Services.Settings.PropertyChanged -= OnSettings;
        base.Dispose();
    }
}
