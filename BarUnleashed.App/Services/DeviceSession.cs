// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using Avalonia.Threading;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Capabilities;
using BarUnleashed.Core.Models;
using BarUnleashed.Core.Timer;
using BarUnleashed.Link;
using BarUnleashed.Link.Discovery;
using BarUnleashed.Link.Screen;
using BarUnleashed.Link.Stream;
using CommunityToolkit.Mvvm.ComponentModel;
using LinkDevice = BarUnleashed.Link.Discovery.KnownDevice;
using ScreenFrame = BarUnleashed.Link.Stream.ScreenFrame;

namespace BarUnleashed.App.Services;

public enum SessionStatus { Starting, NoAdapter, DriverMissing, Waking, Connecting, Connected }

/// <summary>
/// Owns discovery, the HTTP client, the live state stream and the device clock for the current bar.
/// All properties and events change on the UI thread.
/// </summary>
public sealed partial class DeviceSession : ObservableObject, IAsyncDisposable
{
    private readonly SettingsService _settings;
    private readonly DialogService _dialogs;
    private readonly UsbProbeOptions _usbOptions;
    private readonly List<Func<DeviceEndpoint, IDeviceTransport?>> _transportFactories = [];
    private SynchronizationContext? _ui;
    private HttpClient? _http;
    private StateStreamClient? _stream;
    private CancellationTokenSource _sessionCts = new();
    private int _generation;
    private string? _preferredSerial;
    private bool _started;

    public DeviceSession(SettingsService settings, DialogService dialogs, UsbProbeOptions? usbOptions = null)
    {
        _settings = settings;
        _dialogs = dialogs;
        _usbOptions = usbOptions ?? new UsbProbeOptions();
        _preferredSerial = settings.Current.LastDeviceSerial;
    }

    public ConnectionManager Connections { get; private set; } = null!;
    public UsbProbe Usb { get; private set; } = null!;
    public MdnsBrowser? Mdns { get; private set; }
    /// <summary>HTTP client of the open session (base address is <see cref="IBusyBarClient.BaseUri"/>), for raw requests such as the API console.</summary>
    public HttpClient? Http => _http;
    public DeviceClock Clock { get; } = new();
    public TimeSpan ClockTolerance { get; set; } = ClockSync.DefaultTolerance;

    [ObservableProperty] public partial SessionStatus Status { get; private set; } = SessionStatus.Starting;
    [ObservableProperty] public partial UsbProbeState UsbState { get; private set; } = UsbProbeState.Unknown;
    [ObservableProperty] public partial IReadOnlyList<LinkDevice> Devices { get; private set; } = [];
    [ObservableProperty] public partial LinkDevice? CurrentDevice { get; private set; }
    [ObservableProperty] public partial DeviceEndpoint? Endpoint { get; private set; }
    [ObservableProperty] public partial IBusyBarClient? Client { get; private set; }
    [ObservableProperty] public partial DeviceCapabilities? Capabilities { get; private set; }
    [ObservableProperty] public partial DeviceStatus? DeviceStatus { get; private set; }
    [ObservableProperty] public partial DeviceLiveState Live { get; private set; } = DeviceLiveState.Empty;
    [ObservableProperty] public partial ScreenImage? FrontImage { get; private set; }
    [ObservableProperty] public partial StreamConnectionState StreamState { get; private set; } = StreamConnectionState.Idle;
    [ObservableProperty] public partial StreamError? LastStreamError { get; private set; }
    [ObservableProperty] public partial bool IsClientLimit { get; private set; }
    [ObservableProperty] public partial bool StreamTrouble { get; private set; }
    [ObservableProperty] public partial TimeSpan? ClockOffset { get; private set; }
    [ObservableProperty] public partial bool ClockMismatch { get; private set; }
    /// <summary>Firmware version the bar reports as available, from GET /api/update/status and the stream.</summary>
    [ObservableProperty] public partial string? AvailableUpdate { get; private set; }

    public bool IsConnected => Status == SessionStatus.Connected;
    public bool IsLan => Endpoint?.Transport == TransportKind.Lan;
    public bool IsBle => Endpoint?.Transport == TransportKind.Ble;

    /// <summary>Limits of the current Bluetooth transport (no firmware upload, no WebSocket); null over USB and LAN.</summary>
    [ObservableProperty] public partial BarUnleashed.Ble.BleCapabilities? TransportLimits { get; private set; }

    /// <summary>False over Bluetooth: firmware files need USB or Wi-Fi.</summary>
    public bool CanUploadFirmware => TransportLimits?.SupportsFirmwareUpload ?? true;
    public CancellationToken SessionToken => _sessionCts.Token;

    public string DisplayName =>
        Live.Name ?? CurrentDevice?.Name ?? DeviceStatus?.Device?.OtpModel ?? Strings.HomeGreetingFallback;

    public int? BatteryPercent => Live.PowerKnown ? Live.Power?.ChargePercent : DeviceStatus?.Power?.BatteryCharge;

    public bool IsCharging => Live.PowerKnown
        ? Live.Power?.Status is BatteryState.Charging
        : DeviceStatus?.Power?.State is PowerState.Charging;

    public bool IsCharged => Live.PowerKnown
        ? Live.Power?.Status is BatteryState.Charged
        : DeviceStatus?.Power?.State is PowerState.Charged;

    public bool WifiConnected => Live.Wifi?.State == WifiLinkState.Connected;

    public event EventHandler<ScreenImage>? FrameArrived;
    public event EventHandler<StateChange>? ChangeReceived;
    public event EventHandler<DeviceInput>? InputReceived;
    public event EventHandler? Connected;
    public event EventHandler? Disconnected;

    /// <summary>
    /// Lets a module supply the transport for an endpoint (for example Bluetooth). Return null to pass.
    /// The built-in USB and LAN transport is used when no factory answers.
    /// </summary>
    public void AddTransportFactory(Func<DeviceEndpoint, IDeviceTransport?> factory) => _transportFactories.Add(factory);

    /// <summary>Which discovered bars may be opened automatically when none is open (null: any). Explicit selection ignores it.</summary>
    public Func<LinkDevice, bool>? AutoOpenFilter { get; set; }

    public void Start()
    {
        if (_started) return;
        _started = true;
        _ui = SynchronizationContext.Current;
        Connections = new ConnectionManager(eventContext: _ui);
        Usb = new UsbProbe(new UsbProbeOptions
        {
            DeviceAddress = _usbOptions.DeviceAddress,
            Port = _usbOptions.Port,
            RequireAdapter = _usbOptions.RequireAdapter,
            PollInterval = _usbOptions.PollInterval,
            ConnectTimeout = _usbOptions.ConnectTimeout,
            HttpTimeout = _usbOptions.HttpTimeout,
            EventContext = _ui,
        });
        Usb.StateChanged += OnUsbStateChanged;
        Connections.DevicesChanged += OnDevicesChanged;
        Connections.EndpointSwitched += OnEndpointSwitched;
        Connections.Attach(Usb);
        Usb.Start();
    }

    /// <summary>Starts mDNS browsing for bars on the LAN. Off by default because it opens a UDP socket.</summary>
    public void StartLanDiscovery(Func<MdnsDeviceInfo, string?>? tokenProvider = null)
    {
        if (Mdns is not null) return;
        Mdns = new MdnsBrowser(options: new MdnsBrowserOptions { EventContext = _ui });
        Connections.Attach(Mdns, tokenProvider);
        Mdns.Start();
    }

    public void ProbeNow() => Usb?.Trigger();

    public async Task SelectDeviceAsync(LinkDevice device)
    {
        _preferredSerial = device.SerialNumber;
        if (CurrentDevice?.Key == device.Key) return;
        await OpenAsync(device);
    }

    private void OnUsbStateChanged(object? sender, UsbProbeState state)
    {
        UsbState = state;
        if (CurrentDevice is null) Status = MapProbe(state);
    }

    private static SessionStatus MapProbe(UsbProbeState s) => s.Status switch
    {
        UsbProbeStatus.NoAdapter => s.DriverMayBeMissing ? SessionStatus.DriverMissing : SessionStatus.NoAdapter,
        UsbProbeStatus.AdapterButNoDevice => SessionStatus.Waking,
        UsbProbeStatus.Connected => SessionStatus.Connecting,
        _ => SessionStatus.Starting,
    };

    private async void OnDevicesChanged(object? sender, IReadOnlyList<LinkDevice> devices)
    {
        try
        {
            Devices = devices;
            if (CurrentDevice is { } cur)
            {
                var still = devices.FirstOrDefault(d => d.Key == cur.Key || (cur.SerialNumber is not null && d.SerialNumber == cur.SerialNumber));
                if (still is null)
                {
                    await CloseAsync();
                    Status = MapProbe(UsbState);
                }
                else CurrentDevice = still;
            }
            IReadOnlyList<LinkDevice> openable = AutoOpenFilter is { } filter ? devices.Where(filter).ToList() : devices;
            if (CurrentDevice is null && openable.Count > 0)
            {
                var pick = openable.FirstOrDefault(d => d.SerialNumber is not null && d.SerialNumber == _preferredSerial) ?? openable[0];
                await OpenAsync(pick);
            }
        }
        catch (Exception ex)
        {
            _dialogs.ShowError(ex);
        }
    }

    private async void OnEndpointSwitched(object? sender, EndpointSwitchedEventArgs e)
    {
        try
        {
            if (CurrentDevice is { } cur && (cur.Key == e.Device.Key || cur.SerialNumber == e.Device.SerialNumber))
            {
                if (AutoOpenFilter is { } filter && !filter(e.Device)) await CloseAsync();
                else await OpenAsync(e.Device);
            }
        }
        catch (Exception ex)
        {
            _dialogs.ShowError(ex);
        }
    }

    private async Task OpenAsync(LinkDevice device)
    {
        await CloseAsync();
        var gen = ++_generation;
        _sessionCts = new CancellationTokenSource();
        var ct = _sessionCts.Token;
        var ep = device.Preferred;

        IDeviceTransport transport = _transportFactories.Select(f => f(ep)).FirstOrDefault(t => t is not null) ?? new NetworkDeviceTransport(ep);
        var token = ep.Transport == TransportKind.Lan && !string.IsNullOrEmpty(ep.Token) ? ep.Token : null;
        _http = new HttpClient(transport.CreateHttpHandler(), disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.ExpectContinue = false;
        var client = new BusyBarClient(_http, transport.BaseAddress, token, new BusyBarClientOptions
        {
            RequestTimeout = TimeSpan.FromSeconds(8),
        });

        CurrentDevice = device;
        Endpoint = ep;
        Client = client;
        Status = SessionStatus.Connecting;
        Live = DeviceLiveState.Empty;

        var ble = transport as BarUnleashed.Ble.BleDeviceTransport;
        TransportLimits = ble?.Capabilities;
        _stream = new StateStreamClient(new StateStreamOptions
        {
            BaseUri = transport.BaseAddress,
            Token = token,
            EventContext = _ui,
            TransportFactory = transport.CreateStateStream,
            SilenceTimeout = ble is null ? TimeSpan.FromSeconds(5) : TimeSpan.FromSeconds(15),
            ConnectTimeout = ble is null ? TimeSpan.FromSeconds(5) : TimeSpan.FromSeconds(60),
        });
        _stream.StateUpdated += OnStreamState;
        _stream.ChangeReceived += OnStreamChange;
        _stream.FrameReceived += OnStreamFrame;
        _stream.InputReceived += OnStreamInput;
        _stream.ConnectionStateChanged += OnStreamConnection;
        _stream.Error += OnStreamError;
        _stream.Start();

        var capsTask = Guard(() => CapabilityProbe.DetectAsync(client, ct: ct));
        var statusTask = Guard(() => client.System.GetStatusAsync(ct));
        var clockTask = Guard(() => ClockSync.MeasureAsync(client.Time, ct: ct));
        var updateTask = Guard(() => client.Update.GetStatusAsync(ct));
        await Task.WhenAll(capsTask, statusTask, clockTask, updateTask);
        if (gen != _generation) return;

        Capabilities = capsTask.Result;
        DeviceStatus = statusTask.Result;
        if (clockTask.Result is { } sample) ApplyClock(sample);
        if (updateTask.Result?.Check is { Status: UpdateCheckStatus.Available, AvailableVersion: { Length: > 0 } v }) AvailableUpdate = v;

        Status = SessionStatus.Connected;
        RememberDevice(device, ep);
        RaiseDerived();
        Connected?.Invoke(this, EventArgs.Empty);

        if (ClockMismatch && _settings.AutoSetDeviceClock)
            await SetDeviceClockAsync(quiet: true);
    }

    private async Task<T?> Guard<T>(Func<Task<T>> f) where T : class
    {
        try { return await f(); }
        catch (Exception ex) when (!ErrorText.IsCancellation(ex)) { return null; }
        catch (OperationCanceledException) { return null; }
    }

    private void ApplyClock(ClockOffsetSample sample)
    {
        Clock.Apply(sample);
        ClockOffset = sample.Offset;
        ClockMismatch = !sample.IsWithin(ClockTolerance);
    }

    private void RememberDevice(LinkDevice device, DeviceEndpoint ep)
    {
        var serial = device.SerialNumber ?? DeviceStatus?.Device?.SerialNumber;
        if (string.IsNullOrWhiteSpace(serial)) return;
        var known = _settings.Store.GetOrAddDevice(serial);
        known.Name = device.Name ?? known.Name;
        if (ep.Transport != TransportKind.Ble)
        {
            known.LastHost = ep.BaseUri.Host;
            known.LastTransport = ep.Transport == TransportKind.Usb ? BarUnleashed.Core.Models.TransportType.Usb : BarUnleashed.Core.Models.TransportType.Wifi;
        }
        known.LastFirmwareVersion = DeviceStatus?.Firmware?.Version ?? known.LastFirmwareVersion;
        known.LastApiSemver = ep.ApiVersion ?? known.LastApiSemver;
        known.LastSeen = DateTimeOffset.UtcNow;
        _settings.Current.LastDeviceSerial = serial;
        _settings.Save();
    }

    private async Task CloseAsync()
    {
        var wasOpen = CurrentDevice is not null;
        _generation++;
        await _sessionCts.CancelAsync();
        var stream = _stream;
        _stream = null;
        if (stream is not null)
        {
            stream.StateUpdated -= OnStreamState;
            stream.ChangeReceived -= OnStreamChange;
            stream.FrameReceived -= OnStreamFrame;
            stream.InputReceived -= OnStreamInput;
            stream.ConnectionStateChanged -= OnStreamConnection;
            stream.Error -= OnStreamError;
            try { await stream.DisposeAsync(); } catch (Exception) { /* closing a dead socket */ }
        }
        _http?.Dispose();
        _http = null;
        Client = null;
        CurrentDevice = null;
        Endpoint = null;
        Capabilities = null;
        TransportLimits = null;
        DeviceStatus = null;
        Live = DeviceLiveState.Empty;
        FrontImage = null;
        StreamState = StreamConnectionState.Idle;
        StreamTrouble = false;
        IsClientLimit = false;
        ClockMismatch = false;
        ClockOffset = null;
        AvailableUpdate = null;
        RaiseDerived();
        if (wasOpen) Disconnected?.Invoke(this, EventArgs.Empty);
    }

    private void OnStreamState(object? sender, DeviceLiveState s)
    {
        if (!ReferenceEquals(sender, _stream)) return;
        Live = s;
        RaiseDerived();
    }

    private void OnStreamChange(object? sender, StateChange c)
    {
        if (!ReferenceEquals(sender, _stream)) return;
        if (c is FirmwareCheckChanged fc)
        {
            if (fc.Check.Result == FirmwareCheckResult.Available) AvailableUpdate = fc.Check.AvailableVersion;
            else if (fc.Check.Result == FirmwareCheckResult.NotAvailable) AvailableUpdate = null;
        }
        ChangeReceived?.Invoke(this, c);
    }

    private void OnStreamFrame(object? sender, ScreenFrame f)
    {
        if (!ReferenceEquals(sender, _stream) || f.Display != DisplayKind.Front) return;
        FrontImage = f.Image;
        FrameArrived?.Invoke(this, f.Image);
    }

    private void OnStreamInput(object? sender, DeviceInput input)
    {
        if (ReferenceEquals(sender, _stream)) InputReceived?.Invoke(this, input);
    }

    private void OnStreamConnection(object? sender, StreamConnectionStateChangedEventArgs e)
    {
        if (!ReferenceEquals(sender, _stream)) return;
        StreamState = e.Current;
        if (e.Current == StreamConnectionState.Connected)
        {
            StreamTrouble = false;
            IsClientLimit = false;
            LastStreamError = null;
        }
    }

    private void OnStreamError(object? sender, StreamError e)
    {
        if (!ReferenceEquals(sender, _stream)) return;
        LastStreamError = e;
        if (e.Kind == StreamErrorKind.ClientLimit) IsClientLimit = true;
        else if (e.Kind is StreamErrorKind.ConnectFailed or StreamErrorKind.ConnectionLost or StreamErrorKind.Silence or StreamErrorKind.Unauthorized)
            StreamTrouble = true;
    }

    private void RaiseDerived()
    {
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(IsLan));
        OnPropertyChanged(nameof(IsBle));
        OnPropertyChanged(nameof(CanUploadFirmware));
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(BatteryPercent));
        OnPropertyChanged(nameof(IsCharging));
        OnPropertyChanged(nameof(IsCharged));
        OnPropertyChanged(nameof(WifiConnected));
    }

    partial void OnStatusChanged(SessionStatus value) => OnPropertyChanged(nameof(IsConnected));

    /// <summary>Re-reads /api/status (identity, firmware, power).</summary>
    public async Task RefreshStatusAsync()
    {
        var s = await RunAsync((c, ct) => c.System.GetStatusAsync(ct), toastErrors: false);
        if (s is not null) { DeviceStatus = s; RaiseDerived(); }
    }

    public async Task<bool> SetDeviceClockAsync(bool quiet = false)
    {
        var ok = await RunAsync((c, ct) => ClockSync.SetDeviceTimeToPcAsync(c.Time, ct: ct));
        if (!ok) return false;
        var sample = await RunAsync((c, ct) => ClockSync.MeasureAsync(c.Time, ct: ct), toastErrors: false);
        if (sample is not null) ApplyClock(sample);
        else { Clock.Offset = TimeSpan.Zero; ClockOffset = TimeSpan.Zero; ClockMismatch = false; }
        if (!quiet) _dialogs.ShowToast(Strings.ClockSetDone, ToastKind.Success);
        return true;
    }

    /// <summary>
    /// Runs a device call with the session's cancellation. Errors become a friendly toast (unless disabled) and null.
    /// A call that is still running when the bar disconnects is cancelled.
    /// </summary>
    public async Task<T?> RunAsync<T>(Func<IBusyBarClient, CancellationToken, Task<T>> action, bool toastErrors = true, CancellationToken ct = default)
        where T : class
    {
        var client = Client;
        if (client is null)
        {
            if (toastErrors) _dialogs.ShowToast(Strings.ErrorNoDevice, ToastKind.Warning);
            return null;
        }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_sessionCts.Token, ct);
        try
        {
            return await action(client, linked.Token);
        }
        catch (Exception ex)
        {
            if (toastErrors && !ErrorText.IsCancellation(ex)) _dialogs.ShowError(ex);
            if (ex is BusyBarConnectionException) ProbeNow();
            return null;
        }
    }

    public async Task<bool> RunAsync(Func<IBusyBarClient, CancellationToken, Task> action, bool toastErrors = true, CancellationToken ct = default)
    {
        var r = await RunAsync<object>(async (c, t) => { await action(c, t); return true; }, toastErrors, ct);
        return r is not null;
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync();
        if (Usb is not null)
        {
            Usb.StateChanged -= OnUsbStateChanged;
            await Usb.DisposeAsync();
        }
        if (Mdns is not null) await Mdns.DisposeAsync();
        Connections?.Dispose();
    }

    public static UsbProbeOptions SimulatorProbe(Uri url) => new()
    {
        DeviceAddress = IPAddress.Parse(url.Host),
        Port = url.Port,
        RequireAdapter = false,
        PollInterval = TimeSpan.FromSeconds(1),
    };

    internal static void AssertUiThread() => Dispatcher.UIThread.VerifyAccess();
}
