// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Ble.Http;
using BarUnleashed.Ble.Stream;
using BarUnleashed.Link;
using BarUnleashed.Link.Discovery;
using BarUnleashed.Link.Stream;

namespace BarUnleashed.Ble;

/// <summary>What a BLE connected bar can and cannot do, for the UI to hide features.</summary>
public sealed record BleCapabilities
{
    public bool SupportsWebSocket { get; init; }
    public bool SupportsFirmwareUpload { get; init; }
    public bool SupportsStateStream { get; init; } = true;
    public bool SupportsScreenStream { get; init; } = true;
    public bool RequiresToken { get; init; }

    /// <summary>Uploads above this size are slow (a few kB per second) and should go over USB or Wi-Fi.</summary>
    public long RecommendedMaxUploadBytes { get; init; } = 64 * 1024;

    public TimeSpan MinFrameInterval { get; init; } = BleConstants.StreamFrameInterval;
    public TimeSpan MaxStateInterval { get; init; } = BleConstants.StreamMaxPeriod;
}

/// <summary>
/// IDeviceTransport for a bar reached over Bluetooth: HttpClient through the GATT tunnel and StateStreamClient fed by the
/// FFE1 stream. Create one per BleConnection.
/// </summary>
public sealed class BleDeviceTransport : IDeviceTransport
{
    /// <summary>
    /// TransportKind value used for BLE endpoints. BarUnleashed.Link has no Ble member yet; this value (2) is reserved for it.
    /// Code that switches on TransportKind must treat unknown values as "not USB, not LAN, no token".
    /// </summary>
    public const TransportKind TransportKindBle = (TransportKind)2;

    public static BleCapabilities DefaultCapabilities { get; } = new();

    private readonly BleConnection _connection;

    public BleDeviceTransport(BleConnection connection)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
    }

    public BleConnection Connection => _connection;

    public BleCapabilities Capabilities => DefaultCapabilities;

    public bool IncludeScreenInSnapshot { get; init; } = true;

    public DeviceEndpoint Endpoint
    {
        get
        {
            var d = _connection.Device;
            return new DeviceEndpoint(BaseAddress, TransportKindBle)
            {
                SerialNumber = d?.SerialNumber,
                Name = d?.Name,
                ApiVersion = d?.ApiVersion,
                UsbMac = d?.UsbMac,
            };
        }
    }

    public Uri BaseAddress => _connection.BaseAddress;

    public HttpMessageHandler CreateHttpHandler() => new BleHttpHandler(_connection.Tunnel);

    /// <summary>HttpClient over the tunnel. Default timeout 60 s because BLE is slow; Expect: 100-continue off.</summary>
    public HttpClient CreateHttpClient(TimeSpan? timeout = null)
    {
        var client = new HttpClient(CreateHttpHandler(), disposeHandler: true)
        {
            BaseAddress = BaseAddress,
            Timeout = timeout ?? TimeSpan.FromSeconds(60),
        };
        client.DefaultRequestHeaders.ExpectContinue = false;
        return client;
    }

    public IStateStreamTransport CreateStateStream() => new BleStateStreamTransport(_connection.Link, new BleStateStreamTransportOptions
    {
        WaitUntilReady = _connection.WaitUntilConnectedAsync,
        Primer = new BleSnapshotPrimer(new BleHttpHandler(_connection.Tunnel), BaseAddress) { IncludeScreen = IncludeScreenInSnapshot },
    });

    /// <summary>StateStreamClient with BLE timing: 15 s silence timeout (the bar sends every 1 to 5 s) and a long connect wait.</summary>
    public StateStreamClient CreateStateStreamClient(Action<StateStreamOptionsBuilder>? configure = null)
    {
        var b = new StateStreamOptionsBuilder();
        configure?.Invoke(b);
        return new StateStreamClient(new StateStreamOptions
        {
            BaseUri = BaseAddress,
            RequestFullSnapshot = b.RequestFullSnapshot,
            EventContext = b.EventContext,
            TransportFactory = CreateStateStream,
            SilenceTimeout = TimeSpan.FromSeconds(15),
            ConnectTimeout = TimeSpan.FromSeconds(60),
            ReconnectDelays = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)],
        });
    }
}
