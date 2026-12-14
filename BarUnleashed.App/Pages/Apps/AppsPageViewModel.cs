// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BarUnleashed.App.Services;
using BarUnleashed.App.Shell;
using BarUnleashed.Core.Capabilities;
using BarUnleashed.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AppInfo = BarUnleashed.Core.Models.AppInfo;

namespace BarUnleashed.App.Pages.Apps;

public static class AppsPage
{
    static AppsPage()
    {
        ViewRegistry.Register<AppInstallViewModel, AppInstallView>();
        ViewRegistry.Register<AppUrlInstallViewModel, AppUrlInstallView>();
    }

    public static PageDescriptor Descriptor { get; } =
        PageDescriptor.Create<AppsPageView, AppsPageViewModel>(PageIds.Apps, Strings.PageApps, "Icon.Apps", 70, s => new AppsPageViewModel(s))
        with { HomeTileText = Strings.HomeTileApps };
}

public sealed partial class AppTileViewModel(AppInfo info, AppsPageViewModel owner) : ObservableObject
{
    public AppInfo Info { get; } = info;
    public AppsPageViewModel Owner { get; } = owner;
    public string Id => Info.Id;
    public string Name => string.IsNullOrWhiteSpace(Info.Name) ? Info.Id : Info.Name!;
    public string VersionText => string.IsNullOrWhiteSpace(Info.Version) ? "" : string.Format(CultureInfo.CurrentCulture, AppsStrings.VersionFormat, Info.Version);
    public string Subtitle => string.IsNullOrWhiteSpace(Info.Author) ? Info.Id : string.Format(CultureInfo.CurrentCulture, AppsStrings.ByAuthor, Info.Author);
    public bool IsDebug => Info.IsDebug;

    [ObservableProperty] public partial Bitmap? Icon { get; set; }
    [ObservableProperty] public partial bool IsRunning { get; set; }

    public bool HasIcon => Icon is not null;
    partial void OnIconChanged(Bitmap? value) => OnPropertyChanged(nameof(HasIcon));
}

public sealed partial class AppQueueItemViewModel(AppQueueItem item, AppsPageViewModel owner) : ObservableObject
{
    public long ItemId { get; } = item.ItemId;
    public string AppId { get; } = item.AppId;
    public AppsPageViewModel Owner { get; } = owner;
    public string OperationText { get; } = item.Operation?.Type == AppQueueOperationType.Remove ? AppsStrings.QueueRemove : AppsStrings.QueueInstall;
    public string StatusText { get; } = Capitalize(item.Status == AppQueueStatus.InProgress
        ? (item.Detail?.Progress is { } p ? string.Format(CultureInfo.CurrentCulture, "{0} {1:0}%", item.Detail.Step ?? AppsStrings.QueueActive, p <= 1 ? p * 100 : p) : item.Detail?.Step ?? AppsStrings.QueueActive)
        : AppsStrings.QueuePending);
    public double Progress { get; } = item.Detail?.Progress is { } q ? (q <= 1 ? q * 100 : q) : 0;
    public bool IsActive { get; } = item.Status == AppQueueStatus.InProgress;

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0], CultureInfo.CurrentCulture) + s[1..].Replace('_', ' ');
}

public sealed partial class AppsPageViewModel : PageViewModel
{
    public const long MaxPackageBytes = 100L * 1024 * 1024;

    private readonly HashSet<string> _launchedHere = new(StringComparer.Ordinal);
    private bool _runningEndpointWorks = true;
    private CancellationTokenSource? _queuePoll;
    private bool _iconsPending;
    private bool _demoPending;

    public AppsPageViewModel(AppServices services) : base(services)
    {
        Session.PropertyChanged += OnSession;
        Services.Settings.PropertyChanged += OnSettings;
        Session.Connected += OnConnected;
        UpdateState();
    }

    public ObservableCollection<AppTileViewModel> Apps { get; } = [];
    public ObservableCollection<AppQueueItemViewModel> QueueItems { get; } = [];

    [ObservableProperty] public partial bool IsConnected { get; private set; }
    [ObservableProperty] public partial bool HasLoaded { get; private set; }
    [ObservableProperty] public partial bool IsDragOver { get; set; }
    [ObservableProperty] public partial bool CanUseQueue { get; private set; }
    [ObservableProperty] public partial AppDetailViewModel? Detail { get; private set; }
    [ObservableProperty] public partial string? RunningAppId { get; private set; }

    public bool HasApps => Apps.Count > 0;
    public bool ShowEmpty => IsConnected && HasLoaded && Apps.Count == 0;
    public bool ShowOffline => !IsConnected;
    public bool ShowGrid => Detail is null;
    public bool ShowDetail => Detail is not null;
    public bool HasQueue => CanUseQueue && QueueItems.Count > 0;
    public bool ShowLoading => IsConnected && !HasLoaded;

    public override bool IsReadyForScreenshot => IsLoaded && !_demoPending && !_iconsPending && (!IsConnected || HasLoaded) && (Detail is null || Detail.IsReady);

    partial void OnDetailChanged(AppDetailViewModel? value)
    {
        OnPropertyChanged(nameof(ShowGrid));
        OnPropertyChanged(nameof(ShowDetail));
    }

    partial void OnIsConnectedChanged(bool value) => RaiseStates();
    partial void OnHasLoadedChanged(bool value) => RaiseStates();
    partial void OnCanUseQueueChanged(bool value) => OnPropertyChanged(nameof(HasQueue));

    private void RaiseStates()
    {
        OnPropertyChanged(nameof(ShowEmpty));
        OnPropertyChanged(nameof(ShowOffline));
        OnPropertyChanged(nameof(ShowLoading));
        OnPropertyChanged(nameof(HasApps));
    }

    private void OnSession(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DeviceSession.Status) or nameof(DeviceSession.Capabilities)) UpdateState();
    }

    private void OnSettings(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsService.AdvancedMode)) UpdateState();
    }

    private void OnConnected(object? sender, EventArgs e)
    {
        _launchedHere.Clear();
        _runningEndpointWorks = true;
        if (Navigation.CurrentId == PageIds.Apps && !_demoPending) _ = RefreshAsync();
    }

    private void UpdateState()
    {
        IsConnected = Session.IsConnected;
        CanUseQueue = Services.Settings.AdvancedMode && Session.Capabilities?.AppQueue == EndpointSupport.Supported;
        if (!IsConnected)
        {
            Detail = null;
            HasLoaded = false;
            Apps.Clear();
            QueueItems.Clear();
            OnPropertyChanged(nameof(HasQueue));
            RaiseStates();
        }
    }

    protected override async Task OnNavigatedToAsync(object? parameter, CancellationToken ct)
    {
        UpdateState();
        var demo = Services.Options.Simulator && AppsDemo.IsAppsDemo(Services.Options.Demo) ? Services.Options.Demo : null;
        if (demo is not null)
        {
            _demoPending = true;
            for (var i = 0; i < 200 && !Session.IsConnected; i++) await Task.Delay(50, ct);
            AppsDemo.Seed(demo);
        }
        try
        {
            await RefreshAsync();
            if (CanUseQueue) StartQueuePolling();
            if (demo is not null) await AppsDemo.RunAsync(this, demo, ct);
        }
        finally
        {
            _demoPending = false;
        }
    }

    protected override void OnNavigatedFrom()
    {
        _queuePoll?.Cancel();
        Detail?.Leave();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (!Session.IsConnected) return;
        IsBusy = true;
        try
        {
            var list = await Session.RunAsync((c, t) => c.Apps.ListAsync(t), ct: PageToken);
            if (list is null) return;
            var old = Apps.ToDictionary(a => a.Id + "|" + a.Info.Version, a => a.Icon, StringComparer.Ordinal);
            Apps.Clear();
            foreach (var info in list.OrderBy(a => a.Name ?? a.Id, StringComparer.CurrentCultureIgnoreCase))
            {
                var tile = new AppTileViewModel(info, this);
                if (old.TryGetValue(info.Id + "|" + info.Version, out var icon)) tile.Icon = icon;
                Apps.Add(tile);
            }
            HasLoaded = true;
            RaiseStates();
            await RefreshRunningAsync();
            _iconsPending = true;
            try
            {
                foreach (var tile in Apps.ToList())
                    tile.Icon ??= await AppIcons.LoadAsync(Session, tile.Info.IconPath, tile.Info.Version, PageToken);
            }
            finally
            {
                _iconsPending = false;
            }
            if (Detail is { } d && Apps.FirstOrDefault(a => a.Id == d.AppId) is { } fresh) d.UpdateInfo(fresh.Info, fresh.Icon);
            if (CanUseQueue) await RefreshQueueAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task RefreshRunningAsync()
    {
        string? running = null;
        var known = false;
        if (_runningEndpointWorks && Session.Capabilities?.MayBeSupported("GET", "/api/apps/running") != false)
        {
            var r = await Session.TryAsync((c, t) => c.Apps.GetRunningAsync(t), PageToken);
            if (r.Ok) { running = r.Value; known = true; }
            else if (r.ApiError is { StatusCode: System.Net.HttpStatusCode.BadRequest }) _runningEndpointWorks = false;
        }
        if (!known) running = _launchedHere.FirstOrDefault();
        SetRunning(running);
    }

    internal void SetRunning(string? appId, bool launchedHere = false)
    {
        if (launchedHere)
        {
            _launchedHere.Clear();
            if (appId is not null) _launchedHere.Add(appId);
        }
        RunningAppId = appId;
        foreach (var a in Apps) a.IsRunning = a.Id == appId;
        Detail?.OnRunningChanged();
    }

    [RelayCommand]
    private async Task OpenAsync(AppTileViewModel? tile)
    {
        if (tile is null) return;
        var detail = new AppDetailViewModel(this, tile.Info, tile.Icon);
        Detail = detail;
        await detail.LoadAsync(PageToken);
    }

    [RelayCommand]
    private void CloseDetail()
    {
        Detail?.Leave();
        Detail = null;
    }

    internal async Task OnAppDeletedAsync()
    {
        Detail = null;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task OpenCatalogAsync()
    {
        var launcher = UiHelpers.MainTopLevel?.Launcher;
        if (launcher is not null) await launcher.LaunchUriAsync(new Uri(AppsStrings.CatalogUrl));
    }

    [RelayCommand]
    private async Task InstallFromFileAsync()
    {
        var sp = UiHelpers.MainTopLevel?.StorageProvider;
        if (sp is null || !sp.CanOpen) return;
        var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = AppsStrings.PickerTitle,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(AppsStrings.PickerFilter) { Patterns = ["*.tgz", "*.tar.gz", "*.tar"] }],
        });
        if (files.Count > 0) await InstallFileAsync(files[0]);
    }

    public static bool IsPackageName(string name) =>
        name.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".tar", StringComparison.OrdinalIgnoreCase);

    public async Task InstallFileAsync(IStorageFile file)
    {
        if (!IsPackageName(file.Name))
        {
            Dialogs.ShowToast(AppsStrings.ErrWrongType, ToastKind.Warning);
            return;
        }
        byte[] data;
        try
        {
            var props = await file.GetBasicPropertiesAsync();
            if (props.Size is { } size && (long)size > MaxPackageBytes)
            {
                Dialogs.ShowToast(AppsStrings.ErrTooLarge, ToastKind.Warning);
                return;
            }
            await using var s = await file.OpenReadAsync();
            using var ms = new MemoryStream();
            await s.CopyToAsync(ms, PageToken);
            data = ms.ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, AppsStrings.ErrReadFile, ex.Message), ToastKind.Error);
            return;
        }
        await InstallBytesAsync(file.Name, data);
    }

    public async Task InstallBytesAsync(string fileName, byte[] data, bool holdUpload = false)
    {
        if (data.LongLength > MaxPackageBytes) { Dialogs.ShowToast(AppsStrings.ErrTooLarge, ToastKind.Warning); return; }
        if (data.Length == 0) { Dialogs.ShowToast(AppsStrings.ErrEmpty, ToastKind.Warning); return; }
        if (!Session.IsConnected) { Dialogs.ShowToast(Strings.ErrorNoDevice, ToastKind.Warning); return; }
        _queuePoll?.Cancel();
        var vm = new AppInstallViewModel(Services, fileName, data) { HoldUpload = holdUpload };
        var sheet = Dialogs.ShowSheetAsync(AppsStrings.InstallSheet, vm, maxWidth: 520);
        _ = vm.StartAsync();
        var result = await sheet;
        vm.Abort();
        if (result is AppInfo installed)
        {
            await RefreshAsync();
            if (Detail is null && Apps.FirstOrDefault(a => a.Id == installed.Id) is { } tile) await OpenAsync(tile);
        }
        if (CanUseQueue) StartQueuePolling();
    }

    [RelayCommand]
    private async Task InstallFromUrlAsync()
    {
        var vm = new AppUrlInstallViewModel(Services);
        var result = await Dialogs.ShowSheetAsync(AppsStrings.UrlSheet, vm, maxWidth: 520);
        if (result is true)
        {
            await RefreshQueueAsync();
            StartQueuePolling();
        }
    }

    private void StartQueuePolling()
    {
        _queuePoll?.Cancel();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(PageToken);
        _queuePoll = cts;
        _ = Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var hadItems = QueueItems.Count > 0;
            while (!cts.IsCancellationRequested && CanUseQueue && Session.IsConnected)
            {
                try { await Task.Delay(QueueItems.Count > 0 ? 1500 : 5000, cts.Token); }
                catch (OperationCanceledException) { return; }
                await RefreshQueueAsync();
                if (hadItems && QueueItems.Count == 0) await RefreshAsync();
                hadItems = QueueItems.Count > 0;
            }
        });
    }

    private async Task RefreshQueueAsync()
    {
        if (!CanUseQueue) return;
        var r = await Session.TryAsync((c, t) => c.Apps.GetQueueAsync(t), PageToken);
        if (!r.Ok || r.Value is null) return;
        QueueItems.Clear();
        foreach (var item in r.Value) QueueItems.Add(new AppQueueItemViewModel(item, this));
        OnPropertyChanged(nameof(HasQueue));
    }

    [RelayCommand]
    private async Task CancelQueueItemAsync(AppQueueItemViewModel? item)
    {
        if (item is null) return;
        if (await Session.RunAsync((c, t) => c.Apps.CancelQueueItemAsync(item.ItemId, t), ct: PageToken))
            Dialogs.ShowToast(AppsStrings.QueueCancelled, ToastKind.Info);
        await RefreshQueueAsync();
    }

    [RelayCommand]
    private async Task CancelAllQueuedAsync()
    {
        if (await Session.RunAsync((c, t) => c.Apps.CancelAllQueuedAsync(t), ct: PageToken))
            Dialogs.ShowToast(AppsStrings.QueueCancelled, ToastKind.Info);
        await RefreshQueueAsync();
    }

    public override void Dispose()
    {
        Session.PropertyChanged -= OnSession;
        Services.Settings.PropertyChanged -= OnSettings;
        Session.Connected -= OnConnected;
        _queuePoll?.Cancel();
        base.Dispose();
    }
}
