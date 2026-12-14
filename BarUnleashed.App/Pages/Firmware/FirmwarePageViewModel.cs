// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Formats.Tar;
using System.Globalization;
using System.Text;
using Avalonia.Platform.Storage;
using BarUnleashed.App.Services;
using BarUnleashed.App.Shell;
using BarUnleashed.Ble;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Firmware;
using BarUnleashed.Core.Models;
using BarUnleashed.Link.Discovery;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Firmware;

public static class FirmwarePage
{
    static FirmwarePage() => ViewRegistry.Register<ChangelogViewModel, ChangelogView>();

    public static PageDescriptor Descriptor { get; } =
        PageDescriptor.Create<FirmwarePageView, FirmwarePageViewModel>(PageIds.Firmware, Strings.PageFirmware, "Icon.Firmware", 50, s => new FirmwarePageViewModel(s))
        with { HomeTileText = Strings.HomeTileFirmware };
}

public enum FirmwareStage { Idle, Preflight, Uploading, Downloading, Installing, Rebooting, Success, Failed }

public sealed record DetailRow(string Label, string Value, bool Mono = true);

public sealed class ChangelogViewModel(string text)
{
    public string Text { get; } = string.IsNullOrWhiteSpace(text) ? FirmwareStrings.ChangelogEmpty : text.Trim();
}

public sealed partial class FirmwarePageViewModel : PageViewModel
{
    private const string BannerId = "firmware.progress";
    private const string UpdateHost = "update.busy.app";
    private static readonly TimeSpan RebootTimeout = TimeSpan.FromMinutes(6);
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(20);
    private static HttpClient? s_web;

    private string? _expectedSha;
    private string? _lastAction;
    private string? _checkedVersion;
    private bool _checkFailed;
    private bool _applyingAuto;
    private CancellationTokenSource? _opCts;
    private TransportKind? _demoTransport;

    public FirmwarePageViewModel(AppServices services) : base(services)
    {
        WindowTimes = Enumerable.Range(0, 48).Select(i => $"{i / 2:00}:{i % 2 * 30:00}").ToList();
        Session.PropertyChanged += OnSession;
        Services.Settings.PropertyChanged += OnSettings;
        Refresh();
    }

    public ObservableCollection<DetailRow> Details { get; } = [];
    public IReadOnlyList<string> WindowTimes { get; }

    [ObservableProperty] public partial bool IsConnected { get; private set; }
    [ObservableProperty] public partial string CurrentVersion { get; private set; } = FirmwareStrings.UnknownVersion;
    [ObservableProperty] public partial string BuildText { get; private set; } = "";
    [ObservableProperty] public partial string? AvailableVersion { get; private set; }
    [ObservableProperty] public partial string ChipText { get; private set; } = FirmwareStrings.ChipNotChecked;
    [ObservableProperty] public partial string ChipBrush { get; private set; } = "Brush.TextTertiary";
    [ObservableProperty] public partial bool WifiOk { get; private set; }
    [ObservableProperty] public partial bool SelfUpdateSupported { get; private set; } = true;
    [ObservableProperty] public partial bool IsChecking { get; private set; }

    [ObservableProperty] public partial FirmwareStage Stage { get; private set; }
    [ObservableProperty] public partial string StageTitle { get; private set; } = "";
    [ObservableProperty] public partial string StageText { get; private set; } = "";
    [ObservableProperty] public partial double StageProgress { get; private set; }
    [ObservableProperty] public partial bool StageIndeterminate { get; private set; } = true;
    [ObservableProperty] public partial bool ShowDoNotUnplug { get; private set; }
    [ObservableProperty] public partial bool CanAbort { get; private set; }
    [ObservableProperty] public partial string FailText { get; private set; } = "";
    [ObservableProperty] public partial string FailGuidance { get; private set; } = "";

    [ObservableProperty] public partial string? FilePath { get; private set; }
    [ObservableProperty] public partial string FileName { get; private set; } = "";
    [ObservableProperty] public partial string FileSize { get; private set; } = "";
    [ObservableProperty] public partial string FileSha { get; private set; } = "";
    [ObservableProperty] public partial bool IsHashing { get; private set; }
    [ObservableProperty] public partial string FileProblem { get; private set; } = "";
    [ObservableProperty] public partial string ShaNote { get; private set; } = "";
    [ObservableProperty] public partial bool ShaMatches { get; private set; }

    [ObservableProperty] public partial bool IsBle { get; private set; }
    [ObservableProperty] public partial bool IsLan { get; private set; }
    [ObservableProperty] public partial string BatteryText { get; private set; } = "";
    [ObservableProperty] public partial bool BatteryLow { get; private set; }

    [ObservableProperty] public partial bool AutoSupported { get; private set; }
    [ObservableProperty] public partial bool AutoEnabled { get; set; }
    [ObservableProperty] public partial int WindowStartIndex { get; set; } = 4;
    [ObservableProperty] public partial int WindowEndIndex { get; set; } = 10;

    [ObservableProperty] public partial bool OnlineBusy { get; private set; }
    [ObservableProperty] public partial string OnlineStatus { get; private set; } = "";
    [ObservableProperty] public partial bool OnlineFound { get; private set; }
    [ObservableProperty] public partial string OnlineVersion { get; private set; } = "";
    [ObservableProperty] public partial string OnlineCompare { get; private set; } = "";
    [ObservableProperty] public partial string OnlineNotes { get; private set; } = "";
    [ObservableProperty] public partial bool OnlineCanDownload { get; private set; }
    private FirmwareSelection? _online;

    public bool IsOperating => Stage is FirmwareStage.Preflight or FirmwareStage.Uploading or FirmwareStage.Downloading or FirmwareStage.Installing or FirmwareStage.Rebooting;
    public bool IsFinished => Stage is FirmwareStage.Success or FirmwareStage.Failed;
    public bool ShowStageCard => IsOperating || IsFinished;
    public bool ShowMain => IsConnected && !ShowStageCard;
    public bool ShowOffline => !IsConnected && !ShowStageCard;
    public bool IsSuccess => Stage == FirmwareStage.Success;
    public bool IsFailed => Stage == FirmwareStage.Failed;
    public bool HasUpdate => !string.IsNullOrEmpty(AvailableVersion);
    public bool HasFile => FilePath is not null;
    public bool HasFileProblem => FileProblem.Length > 0;
    public bool HasShaNote => ShaNote.Length > 0;
    public bool ShowWifiCallout => IsConnected && !WifiOk && SelfUpdateSupported;
    public bool CanCheck => IsConnected && WifiOk && SelfUpdateSupported && !IsChecking && !IsOperating;
    public bool CanUpdateNow => HasUpdate && WifiOk && SelfUpdateSupported && !IsOperating && !BatteryLow;
    public bool CanInstallFile => HasFile && !IsHashing && !HasFileProblem && !IsBle && !IsOperating && IsConnected && !BatteryLow && (_expectedSha is null || ShaMatches);
    public bool ShowFileWifiWarning => HasFile && IsLan;
    public bool HasOnlineStatus => OnlineStatus.Length > 0;
    public string UpdateNowText => string.Format(CultureInfo.CurrentCulture, FirmwareStrings.UpdateNow, AvailableVersion);

    partial void OnStageChanged(FirmwareStage value) => RaiseAll();
    partial void OnIsConnectedChanged(bool value) => RaiseAll();
    partial void OnAvailableVersionChanged(string? value) => RaiseAll();
    partial void OnWifiOkChanged(bool value) => RaiseAll();
    partial void OnIsCheckingChanged(bool value) => RaiseAll();
    partial void OnFilePathChanged(string? value) => RaiseAll();
    partial void OnIsHashingChanged(bool value) => RaiseAll();
    partial void OnFileProblemChanged(string value) => RaiseAll();
    partial void OnShaNoteChanged(string value) => RaiseAll();
    partial void OnIsBleChanged(bool value) => RaiseAll();
    partial void OnIsLanChanged(bool value) => RaiseAll();
    partial void OnBatteryLowChanged(bool value) => RaiseAll();
    partial void OnOnlineStatusChanged(string value) => OnPropertyChanged(nameof(HasOnlineStatus));

    private void RaiseAll()
    {
        foreach (var n in new[]
        {
            nameof(IsOperating), nameof(IsFinished), nameof(ShowStageCard), nameof(ShowMain), nameof(ShowOffline), nameof(IsSuccess), nameof(IsFailed),
            nameof(HasUpdate), nameof(HasFile), nameof(HasFileProblem), nameof(HasShaNote), nameof(ShowWifiCallout), nameof(CanCheck), nameof(CanUpdateNow),
            nameof(CanInstallFile), nameof(ShowFileWifiWarning), nameof(UpdateNowText),
        }) OnPropertyChanged(n);
    }

    protected override async Task OnNavigatedToAsync(object? parameter, CancellationToken ct)
    {
        Refresh();
        if (Session.IsConnected && AutoSupported && Session.Live.AutoUpdate is null)
        {
            var a = await Session.RunAsync((c, t) => c.Update.GetAutoUpdateAsync(t), toastErrors: false, ct);
            if (a is not null) ApplyAuto(a.IsEnabled ?? false, ParseHm(a.IntervalStart), ParseHm(a.IntervalEnd));
        }
        _ = RunDemoAsync();
    }

    private void OnSession(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DeviceSession.Live) or nameof(DeviceSession.Status) or nameof(DeviceSession.DeviceStatus)
            or nameof(DeviceSession.AvailableUpdate) or nameof(DeviceSession.Capabilities) or nameof(DeviceSession.Endpoint))
            Refresh();
    }

    private void OnSettings(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsService.AdvancedMode)) BuildDetails();
    }

    private void Refresh()
    {
        var s = Session;
        IsConnected = s.IsConnected;
        var fw = s.DeviceStatus?.Firmware;
        if (s.IsConnected)
        {
            CurrentVersion = fw?.Version ?? FirmwareStrings.UnknownVersion;
            BuildText = fw?.BuildDate is { Length: > 0 } d ? string.Format(CultureInfo.CurrentCulture, FirmwareStrings.BuiltOn, d) : "";
        }
        var available = s.AvailableUpdate ?? _checkedVersion;
        AvailableVersion = available is not null && available != fw?.Version ? available : null;
        WifiOk = s.WifiConnected;
        var caps = s.Capabilities;
        SelfUpdateSupported = caps?.MayBeSupported("POST", "/api/update/install") ?? true;
        AutoSupported = caps?.MayBeSupported("GET", "/api/update/autoupdate") ?? false;
        var transport = s.Endpoint?.Transport;
        IsBle = _demoTransport == BleDeviceTransport.TransportKindBle || transport == BleDeviceTransport.TransportKindBle;
        IsLan = _demoTransport == TransportKind.Lan || transport == TransportKind.Lan;
        var pct = s.BatteryPercent;
        BatteryLow = pct is { } p && p < UpdatePreflight.MinBatteryPercent;
        BatteryText = pct is not { } b ? ""
            : BatteryLow ? string.Format(CultureInfo.CurrentCulture, FirmwareStrings.BatteryLow, b)
            : string.Format(CultureInfo.CurrentCulture, s.IsCharging ? FirmwareStrings.BatteryCharging : FirmwareStrings.Battery, b);

        if (s.Live.FirmwareCheck is { } fc && fc.Result == Link.Stream.FirmwareCheckResult.Failure) _checkFailed = true;
        (ChipText, ChipBrush) = HasUpdate ? (string.Format(CultureInfo.CurrentCulture, FirmwareStrings.ChipAvailable, AvailableVersion), "Brush.Accent")
            : _checkFailed ? (FirmwareStrings.ChipCheckFailed, "Brush.Warning")
            : s.Live.FirmwareCheck?.Result == Link.Stream.FirmwareCheckResult.NotAvailable || _lastAction == "uptodate" ? (FirmwareStrings.ChipUpToDate, "Brush.Success")
            : (FirmwareStrings.ChipNotChecked, "Brush.TextTertiary");

        if (s.Live.AutoUpdate is { } au) ApplyAuto(au.Enabled, au.WindowStartMinutes, au.WindowEndMinutes);
        BuildDetails();
        RaiseAll();
    }

    private void BuildDetails()
    {
        Details.Clear();
        var st = Session.DeviceStatus;
        if (st is null) return;
        var adv = Services.Settings.AdvancedMode;
        void Add(string label, string? value, bool always = false, bool mono = true)
        {
            if (!string.IsNullOrWhiteSpace(value) && (always || adv)) Details.Add(new DetailRow(label, value, mono));
        }
        var fw = st.Firmware;
        Add(FirmwareStrings.DVersion, fw?.Version, true);
        Add(FirmwareStrings.DBuild, fw?.BuildDate, true);
        Add(FirmwareStrings.DBranch, fw?.Branch, true);
        Add(FirmwareStrings.DApi, st.System?.ApiSemver ?? Session.Capabilities?.Version?.ToString(), true);
        Add(FirmwareStrings.DTarget, fw?.TargetName);
        Add(FirmwareStrings.DCommit, fw?.CommitHash);
        Add(FirmwareStrings.DIntercom, fw?.IntercomVersion);
        Add(FirmwareStrings.DNwp, fw?.NwpVersion);
        Add(FirmwareStrings.DMatter, fw?.MatterVersion);
        Add(FirmwareStrings.DSecurity, st.Device?.FirmwareSecurity switch
        {
            FirmwareSecurity.Secure => FirmwareStrings.SecurityOn,
            FirmwareSecurity.Insecure => FirmwareStrings.SecurityOff,
            _ => null,
        }, mono: false);
        Add(FirmwareStrings.DUptime, st.System?.Uptime, true);
        Add(FirmwareStrings.DBoot, st.System?.BootTimeUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
    }

    private static int ParseHm(string? hm)
    {
        if (hm is null) return -1;
        var p = hm.Split(':');
        return p.Length == 2 && int.TryParse(p[0], CultureInfo.InvariantCulture, out var h) && int.TryParse(p[1], CultureInfo.InvariantCulture, out var m) ? h * 60 + m : -1;
    }

    private static string ToHm(int index) => $"{index / 2:00}:{index % 2 * 30:00}";

    private void ApplyAuto(bool enabled, int startMin, int endMin)
    {
        _applyingAuto = true;
        try
        {
            AutoEnabled = enabled;
            if (startMin >= 0) WindowStartIndex = Math.Clamp((int)Math.Round(startMin / 30.0), 0, 47);
            if (endMin >= 0) WindowEndIndex = Math.Clamp((int)Math.Round(endMin / 30.0), 0, 47);
        }
        finally { _applyingAuto = false; }
    }

    partial void OnAutoEnabledChanged(bool value) => SaveAuto(new AutoUpdateSettings { IsEnabled = value });
    partial void OnWindowStartIndexChanged(int value) => SaveAuto(new AutoUpdateSettings { IntervalStart = ToHm(value) });
    partial void OnWindowEndIndexChanged(int value) => SaveAuto(new AutoUpdateSettings { IntervalEnd = ToHm(value) });

    private void SaveAuto(AutoUpdateSettings change)
    {
        if (_applyingAuto || !Session.IsConnected) return;
        _ = Session.RunAsync((c, ct) => c.Update.SetAutoUpdateAsync(change, ct));
    }

    [RelayCommand]
    private async Task CheckUpdates()
    {
        if (!CanCheck) return;
        IsChecking = true;
        _checkFailed = false;
        try
        {
            var r = await Session.RunAsync((c, ct) => new FirmwareUpdater(c).CheckForUpdateAsync(ct), ct: PageToken);
            if (r is null) return;
            switch (r.Status)
            {
                case UpdateCheckStatus.Available when !string.IsNullOrEmpty(r.AvailableVersion):
                    _checkedVersion = r.AvailableVersion;
                    _lastAction = "available";
                    break;
                case UpdateCheckStatus.NotAvailable:
                    _checkedVersion = null;
                    _lastAction = "uptodate";
                    Dialogs.ShowToast(FirmwareStrings.NoUpdate, ToastKind.Success);
                    break;
                default:
                    _checkFailed = true;
                    Dialogs.ShowToast(FirmwareStrings.CheckFailed, ToastKind.Warning);
                    break;
            }
        }
        finally
        {
            IsChecking = false;
            Refresh();
        }
    }

    [RelayCommand]
    private async Task ShowChangelog(string? version)
    {
        var v = version ?? AvailableVersion;
        if (string.IsNullOrEmpty(v)) return;
        var text = await Session.RunAsync((c, ct) => c.Update.GetChangelogAsync(v, ct), ct: PageToken);
        if (text is null) return;
        await Dialogs.ShowSheetAsync(string.Format(CultureInfo.CurrentCulture, FirmwareStrings.ChangelogTitle, v), new ChangelogViewModel(text), 600);
    }

    [RelayCommand]
    private Task ShowOnlineNotes() =>
        Dialogs.ShowSheetAsync(string.Format(CultureInfo.CurrentCulture, FirmwareStrings.ChangelogTitle, OnlineVersion), new ChangelogViewModel(OnlineNotes), 600);

    private void SetStage(FirmwareStage stage, string title, string text = "", double? progress = null, bool doNotUnplug = false, bool canAbort = false)
    {
        Stage = stage;
        StageTitle = title;
        StageText = text;
        StageIndeterminate = progress is null;
        StageProgress = progress ?? 0;
        ShowDoNotUnplug = doNotUnplug;
        CanAbort = canAbort;
        if (IsOperating)
            Dialogs.SetBanner(new BannerItem { Id = BannerId, Title = FirmwareStrings.BannerTitle, Text = FirmwareStrings.DoNotUnplug, Kind = BannerKind.Warning });
        else Dialogs.ClearBanner(BannerId);
    }

    private void Fail(string text, string? guidance = null)
    {
        FailText = text;
        FailGuidance = guidance ?? FirmwareStrings.FailGuidance;
        SetStage(FirmwareStage.Failed, FirmwareStrings.FailTitle);
    }

    private async Task<long?> BootTimeAsync(CancellationToken ct)
    {
        var sys = await Session.RunAsync((c, t) => c.System.GetSystemAsync(t), toastErrors: false, ct);
        return sys?.BootTime;
    }

    private async Task<string?> PreflightAsync(CancellationToken ct)
    {
        SetStage(FirmwareStage.Preflight, FirmwareStrings.StagePreflight, FirmwareStrings.StagePreflightText, doNotUnplug: false);
        var pre = await Session.RunAsync((c, t) => new FirmwareUpdater(c).PreflightAsync(t), toastErrors: false, ct);
        if (pre is null) return FirmwareStrings.FailNoReply;
        if (pre.CanUpdate) return null;
        if (pre.BatteryCharge is { } b && b < UpdatePreflight.MinBatteryPercent) return FirmwareStrings.FailBatteryLow;
        return string.Join(" ", pre.Blockers);
    }

    [RelayCommand]
    private async Task UpdateNow()
    {
        if (!CanUpdateNow || AvailableVersion is not { } version) return;
        _opCts = new CancellationTokenSource();
        var ct = _opCts.Token;
        try
        {
            if (await PreflightAsync(ct) is { } blocked) { Fail(blocked); return; }
            if (await BootTimeAsync(ct) is not { } boot) { Fail(FirmwareStrings.FailNoReply); return; }

            var err = await Session.RunAsync<string>(async (c, t) =>
            {
                try { await c.Update.InstallAsync(version, t); return ""; }
                catch (BusyBarApiException ex) { return MapInstallError(ex); }
            }, toastErrors: false, ct);
            if (err is null) { Fail(FirmwareStrings.FailNoReply); return; }
            if (err.Length > 0) { Fail(err); return; }

            SetStage(FirmwareStage.Downloading, string.Format(CultureInfo.CurrentCulture, FirmwareStrings.StageDownloading, version), "", 0, canAbort: true);
            var deadline = DateTime.UtcNow + DownloadTimeout;
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(1500, ct);
                if (!Session.IsConnected) break;
                var st = await Session.RunAsync((c, t) => c.Update.GetStatusAsync(t), toastErrors: false, ct);
                if (st?.Install is not { } i)
                {
                    if (!Session.IsConnected) break;
                    continue;
                }
                if (i.Status == UpdateInstallStatus.DownloadAbort)
                {
                    SetStage(FirmwareStage.Idle, "");
                    Dialogs.ShowToast(FirmwareStrings.Aborted, ToastKind.Info);
                    return;
                }
                if (UpdatePreflight.IsInstallFailure(i.Status))
                {
                    Fail(string.Format(CultureInfo.CurrentCulture, FirmwareStrings.FailDevice, Describe(i)));
                    return;
                }
                if (i.Action == UpdateAction.Download && i.Download is { TotalBytes: > 0 } d)
                    SetStage(FirmwareStage.Downloading, StageTitle,
                        string.Format(CultureInfo.CurrentCulture, FirmwareStrings.StageDownloadingText, FormatBytes(d.ReceivedBytes), FormatBytes(d.TotalBytes)),
                        Math.Clamp((double)d.ReceivedBytes / d.TotalBytes, 0, 1), canAbort: true);
                else if (i.Action is UpdateAction.ShaVerification or UpdateAction.Unpack or UpdateAction.Prepare)
                    SetStage(FirmwareStage.Installing, FirmwareStrings.StageInstalling, FirmwareStrings.StageInstallingText, doNotUnplug: true);
                else if (i.Action == UpdateAction.Apply) break;
            }
            await WaitForRebootAsync(boot, ct);
        }
        catch (OperationCanceledException) when (Stage != FirmwareStage.Idle)
        {
            if (IsOperating) Fail(FirmwareStrings.FailNoReply);
        }
        finally
        {
            _opCts?.Dispose();
            _opCts = null;
        }
    }

    private static string MapInstallError(BusyBarApiException ex) => ex.ErrorCode switch
    {
        "battery_low" => FirmwareStrings.FailBatteryLow,
        "busy" => FirmwareStrings.FailBusy,
        "not_available" or "version_mismatch" => FirmwareStrings.FailNotAvailable,
        _ => string.Format(CultureInfo.CurrentCulture, FirmwareStrings.FailDevice, ex.Error ?? ex.StatusCode.ToString()),
    };

    private static string Describe(UpdateInstallState i) =>
        string.IsNullOrWhiteSpace(i.Detail) ? i.Status.ToString() : $"{i.Status} ({i.Detail})";

    [RelayCommand]
    private async Task Abort()
    {
        CanAbort = false;
        await Session.RunAsync((c, ct) => c.Update.AbortDownloadAsync(ct));
    }

    private async Task WaitForRebootAsync(long previousBoot, CancellationToken ct)
    {
        SetStage(FirmwareStage.Rebooting, FirmwareStrings.StageRebooting, FirmwareStrings.StageRebootingText, doNotUnplug: true);
        var deadline = DateTime.UtcNow + RebootTimeout;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(2000, ct);
            if (!Session.IsConnected) continue;
            var sys = await Session.RunAsync((c, t) => c.System.GetSystemAsync(t), toastErrors: false, ct);
            if (sys is null || !RebootDetector.HasRebooted(previousBoot, sys)) continue;
            await Session.RefreshStatusAsync();
            var v = Session.DeviceStatus?.Firmware?.Version;
            StageText = v is null ? FirmwareStrings.SuccessTextUnknown : string.Format(CultureInfo.CurrentCulture, FirmwareStrings.SuccessText, v);
            SetStage(FirmwareStage.Success, FirmwareStrings.SuccessTitle, StageText);
            _checkedVersion = null;
            AvailableVersion = null;
            ClearFile();
            return;
        }
        Fail(FirmwareStrings.FailRebootTimeout, "");
    }

    [RelayCommand]
    private async Task ChooseFile()
    {
        var sp = UiHelpers.MainTopLevel?.StorageProvider;
        if (sp is not { CanOpen: true }) return;
        var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = FirmwareStrings.FilePicker,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(FirmwareStrings.FileTypes) { Patterns = ["*.tgz", "*.tar.gz", "*.tar"] }, FilePickerFileTypes.All],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        await SelectFileAsync(path, null);
    }

    private async Task SelectFileAsync(string path, string? expectedSha)
    {
        _expectedSha = expectedSha;
        FilePath = path;
        FileName = Path.GetFileName(path);
        FileSha = "";
        ShaNote = "";
        ShaMatches = false;
        FileProblem = "";
        long len;
        try { len = new FileInfo(path).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { FileProblem = ex.Message; return; }
        FileSize = FormatBytes(len);
        if (len == 0) { FileProblem = FirmwareStrings.FileEmpty; return; }
        if (len > FirmwareFile.MaxBundleBytes) { FileProblem = FirmwareStrings.FileTooBig; return; }
        IsHashing = true;
        try
        {
            await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true);
            FileSha = await FirmwareFile.ComputeSha256Async(fs, PageToken);
            if (_expectedSha is { } exp)
            {
                ShaMatches = string.Equals(exp.Trim(), FileSha, StringComparison.OrdinalIgnoreCase);
                ShaNote = ShaMatches ? FirmwareStrings.FileShaMatches : FirmwareStrings.FileShaMismatch;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { FileProblem = ex.Message; }
        catch (OperationCanceledException) { ClearFile(); }
        finally { IsHashing = false; RaiseAll(); }
    }

    private void ClearFile()
    {
        FilePath = null;
        FileName = FileSize = FileSha = ShaNote = FileProblem = "";
        _expectedSha = null;
    }

    [RelayCommand]
    private async Task InstallFile()
    {
        if (!CanInstallFile || FilePath is not { } path) return;
        if (IsLan && !await Dialogs.ConfirmAsync(FirmwareStrings.FileWifiConfirmTitle, FirmwareStrings.FileWifiConfirmText, FirmwareStrings.FileWifiConfirm)) return;
        _opCts = new CancellationTokenSource();
        var ct = _opCts.Token;
        try
        {
            await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true);
            var length = fs.Length;
            if (_expectedSha is { } exp && !await FirmwareFile.VerifySha256Async(fs, exp, ct)) { Fail(FirmwareStrings.FileShaMismatch); return; }
            fs.Position = 0;

            if (await PreflightAsync(ct) is { } blocked) { Fail(blocked); return; }
            if (await BootTimeAsync(ct) is not { } boot) { Fail(FirmwareStrings.FailNoReply); return; }

            var total = FormatBytes(length);
            SetStage(FirmwareStage.Uploading, FirmwareStrings.StageUploading,
                string.Format(CultureInfo.CurrentCulture, FirmwareStrings.StageUploadingText, FormatBytes(0), total), 0, doNotUnplug: true);
            long sent = 0;
            var progress = new Progress<long>(b =>
            {
                sent = Math.Max(sent, b);
                if (Stage != FirmwareStage.Uploading) return;
                StageProgress = Math.Clamp((double)b / length, 0, 1);
                StageIndeterminate = false;
                StageText = string.Format(CultureInfo.CurrentCulture, FirmwareStrings.StageUploadingText, FormatBytes(b), total);
            });
            var err = await Session.RunAsync<string>(async (c, t) =>
            {
                try
                {
                    var r = await c.Update.UploadAsync(fs, length, progress, t);
                    sent = Math.Max(sent, r.BytesSent);
                    return "";
                }
                catch (BusyBarApiException ex) { return string.Format(CultureInfo.CurrentCulture, FirmwareStrings.FailDevice, ex.Error ?? ex.StatusCode.ToString()); }
            }, toastErrors: false, ct);
            if (err is { Length: > 0 }) { Fail(err); return; }
            if (err is null && sent < length) { Fail(FirmwareStrings.FailUploadDropped); return; }
            await WaitForRebootAsync(boot, ct);
        }
        catch (OperationCanceledException)
        {
            if (IsOperating) Fail(FirmwareStrings.FailNoReply);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Fail(ex.Message);
        }
        finally
        {
            _opCts?.Dispose();
            _opCts = null;
        }
    }

    [RelayCommand]
    private void Dismiss()
    {
        SetStage(FirmwareStage.Idle, "");
        Refresh();
    }

    [RelayCommand]
    private async Task LookOnline()
    {
        var target = Session.DeviceStatus?.Firmware?.Target;
        OnlineBusy = true;
        OnlineFound = false;
        OnlineStatus = FirmwareStrings.OnlineLoading;
        try
        {
            s_web ??= new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            var json = await s_web.GetStringAsync(FirmwareDirectory.DefaultUrl, PageToken);
            var dir = FirmwareDirectory.Parse(json);
            _online = target is { } t ? dir.SelectLatest(t) : null;
            if (_online is null) { OnlineStatus = FirmwareStrings.OnlineNone; return; }
            ShowOnline(_online);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            if (PageToken.IsCancellationRequested) return;
            OnlineStatus = string.Format(CultureInfo.CurrentCulture, FirmwareStrings.OnlineFailed, ex is TaskCanceledException ? Strings.ErrorTimeout : ex.Message);
        }
        finally { OnlineBusy = false; }
    }

    private void ShowOnline(FirmwareSelection sel)
    {
        OnlineVersion = sel.Version.Version;
        OnlineNotes = sel.Version.Changelog ?? "";
        OnlineFound = true;
        OnlineStatus = string.Format(CultureInfo.CurrentCulture, FirmwareStrings.OnlineLatest, OnlineVersion);
        var cmp = CompareVersions(OnlineVersion, Session.DeviceStatus?.Firmware?.Version);
        OnlineCompare = cmp == 0 ? FirmwareStrings.OnlineSame : cmp > 0 ? FirmwareStrings.OnlineNewer : FirmwareStrings.OnlineOlder;
        var ok = Uri.TryCreate(sel.File.Url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host.Equals(UpdateHost, StringComparison.OrdinalIgnoreCase);
        OnlineCanDownload = ok && !string.IsNullOrWhiteSpace(sel.File.Sha256);
        if (!ok) OnlineStatus += "\n" + string.Format(CultureInfo.CurrentCulture, FirmwareStrings.OnlineForeignHost, sel.File.Url);
    }

    private static int CompareVersions(string a, string? b)
    {
        if (b is null) return 1;
        return Version.TryParse(a.Split('-')[0], out var va) && Version.TryParse(b.Split('-')[0], out var vb) ? va.CompareTo(vb) : string.CompareOrdinal(a, b);
    }

    [RelayCommand]
    private async Task DownloadOnline()
    {
        if (_online is not { } sel || !OnlineCanDownload || s_web is null) return;
        var sp = UiHelpers.MainTopLevel?.StorageProvider;
        if (sp is not { CanSave: true }) return;
        var name = Path.GetFileName(new Uri(sel.File.Url).AbsolutePath);
        var file = await sp.SaveFilePickerAsync(new FilePickerSaveOptions { Title = FirmwareStrings.OnlineSave, SuggestedFileName = name, ShowOverwritePrompt = true });
        if (file?.TryGetLocalPath() is not { } path) return;
        OnlineBusy = true;
        try
        {
            using var resp = await s_web.GetAsync(sel.File.Url, HttpCompletionOption.ResponseHeadersRead, PageToken);
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength;
            if (total > FirmwareFile.MaxBundleBytes) throw new HttpRequestException(FirmwareStrings.FileTooBig);
            await using (var src = await resp.Content.ReadAsStreamAsync(PageToken))
            await using (var dst = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
            {
                var buf = new byte[81920];
                long done = 0;
                int n;
                while ((n = await src.ReadAsync(buf, PageToken)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), PageToken);
                    done += n;
                    if (done > FirmwareFile.MaxBundleBytes) throw new HttpRequestException(FirmwareStrings.FileTooBig);
                    OnlineStatus = string.Format(CultureInfo.CurrentCulture, FirmwareStrings.OnlineDownloading,
                        total is > 0 ? $"{FormatBytes(done)} / {FormatBytes(total.Value)}" : FormatBytes(done));
                }
            }
            OnlineStatus = string.Format(CultureInfo.CurrentCulture, FirmwareStrings.OnlineLatest, OnlineVersion);
            await SelectFileAsync(path, sel.File.Sha256);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or TaskCanceledException)
        {
            if (!PageToken.IsCancellationRequested)
                OnlineStatus = string.Format(CultureInfo.CurrentCulture, FirmwareStrings.OnlineFailed, ex.Message);
        }
        finally { OnlineBusy = false; }
    }

    [RelayCommand] private void ConnectHelp() => Navigation.Navigate(PageIds.Connect);
    [RelayCommand] private void OpenWifi() => Navigation.Navigate(PageIds.Wifi);

    public static string FormatBytes(long b) => b switch
    {
        >= 1L << 20 => string.Create(CultureInfo.CurrentCulture, $"{b / (double)(1L << 20):0.0} MB"),
        >= 1L << 10 => string.Create(CultureInfo.CurrentCulture, $"{b / 1024.0:0} KB"),
        _ => string.Create(CultureInfo.CurrentCulture, $"{b} B"),
    };

    private static string MakeDemoBundle(string version)
    {
        var path = Path.Combine(Path.GetTempPath(), $"barunleashed-demo-{version}.tar");
        using var fs = File.Create(path);
        using var tar = new TarWriter(fs);
        var manifest = Encoding.UTF8.GetBytes($$"""{"version":"{{version}}","target":22,"update_name":"demo"}""");
        var e = new PaxTarEntry(TarEntryType.RegularFile, "update.json") { DataStream = new MemoryStream(manifest) };
        tar.WriteEntry(e);
        var blob = new PaxTarEntry(TarEntryType.RegularFile, "firmware.bin") { DataStream = new MemoryStream(new byte[256 * 1024]) };
        tar.WriteEntry(blob);
        return path;
    }

    private bool _demoDone;

    private async Task RunDemoAsync()
    {
        var demo = Services.Options.Demo;
        if (_demoDone) return;
        _demoDone = true;
        if (demo is null || !demo.StartsWith("firmware-", StringComparison.Ordinal)) return;
        for (var i = 0; i < 100 && !(Session.IsConnected && Session.DeviceStatus is not null); i++) await Task.Delay(100);
        await Task.Delay(400);
        switch (demo)
        {
            case "firmware-changelog": _ = ShowChangelogCommand.ExecuteAsync(null); break;
            case "firmware-file": await SelectFileAsync(MakeDemoBundle("1.2.0"), null); break;
            case "firmware-flash":
                await SelectFileAsync(MakeDemoBundle("1.2.0"), null);
                _ = InstallFileCommand.ExecuteAsync(null);
                break;
            case "firmware-selfupdate": _ = UpdateNowCommand.ExecuteAsync(null); break;
            case "firmware-check": _ = CheckUpdatesCommand.ExecuteAsync(null); break;
            case "firmware-abort":
                _ = UpdateNowCommand.ExecuteAsync(null);
                await Task.Delay(3000);
                await AbortCommand.ExecuteAsync(null);
                break;
            case "firmware-lan":
                _demoTransport = TransportKind.Lan;
                Refresh();
                await SelectFileAsync(MakeDemoBundle("1.2.0"), null);
                break;
            case "firmware-ble":
                _demoTransport = BleDeviceTransport.TransportKindBle;
                Refresh();
                break;
            case "firmware-uploading":
                SetStage(FirmwareStage.Uploading, FirmwareStrings.StageUploading,
                    string.Format(CultureInfo.CurrentCulture, FirmwareStrings.StageUploadingText, "17.2 MB", "41.0 MB"), 0.42, doNotUnplug: true);
                break;
            case "firmware-downloading":
                SetStage(FirmwareStage.Downloading, string.Format(CultureInfo.CurrentCulture, FirmwareStrings.StageDownloading, "1.2.0"),
                    string.Format(CultureInfo.CurrentCulture, FirmwareStrings.StageDownloadingText, "0.6 MB", "1.7 MB"), 0.35, canAbort: true);
                break;
            case "firmware-failed": Fail(FirmwareStrings.FailUploadDropped); break;
            case "firmware-online":
                var sample = $$"""{"channels":[{"id":"release","versions":[{"version":"1.2.0","timestamp":1765000000,"changelog":"Sample notes for the demo.","files":[{"url":"https://{{UpdateHost}}/busybar-firmware/demo.tgz","target":"f22","type":"update_signed_tgz","sha256":"00"}]}]}]}""";
                _online = FirmwareDirectory.Parse(sample).SelectLatest(Session.DeviceStatus?.Firmware?.Target ?? 22);
                if (_online is not null) ShowOnline(_online);
                break;
        }
    }

    public override void Dispose()
    {
        _opCts?.Cancel();
        Session.PropertyChanged -= OnSession;
        Services.Settings.PropertyChanged -= OnSettings;
        base.Dispose();
    }
}
