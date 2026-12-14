# BarUnleashed.Ble

Portable Bluetooth LE transport for the BUSY Bar: the HTTP tunnel over the Nordic UART characteristics, the chunked state stream on FFE1, connection lifecycle, scanning model, and a loopback fake bar for tests and the simulator mode. net10.0, no Windows dependency, references only BarUnleashed.Link. The WinRT implementation lives in BarUnleashed.Ble.Windows.

Unofficial. Not affiliated with, endorsed by, or supported by Flipper Devices or BUSY App.

## Public surface

| Type | Purpose |
|---|---|
| `IGattLink` | One GATT connection: `ConnectAsync`, `DiscoverAsync` (uncached, returns the characteristics found), `ReadAsync`, `WriteAsync` (with response), `SubscribeAsync` (notify or indicate, dispose to unsubscribe), `DisconnectAsync`, `MaxPduSize`, `LinkLost`, `MaxPduSizeChanged` |
| `IBleScanner`, `BleAdvertisement` | Advertisement stream: address, name, company ids, service UUIDs, RSSI, `IsPairingMode` (company id 0x0E29 present), `LooksLikeBusyBar` |
| `BleDeviceTracker`, `DiscoveredBar` | Merges advertisements and scan responses by address, expires silent bars, raises `Changed` with a sorted list. `RunAsync(scanner, ct)` drives it |
| `IBlePlatform`, `BleAdapterState`, `PairedBar` | Everything platform specific: adapter state, scanner, link factory, list paired bars, pair, unpair |
| `BleConstants`, `BleUuids`, `BleCharacteristics` | UUIDs and limits from the spec (MTU 240, 237 byte values, 6 byte stream header, company id 0x0E29, service 0x308A) |
| `BleHttpTunnel`, `BleHttpTunnelOptions` | HTTP/1.1 over GATT: FIFO request queue, MTU sized writes, indication reassembly, Session counter check and reset, timeouts, one retry, progress |
| `BleHttpHandler` | `HttpMessageHandler` over a tunnel. Request options `NoTimeoutOption` and `ProgressOption` |
| `HttpRequestSerializer`, `HttpResponseParser` | The raw HTTP pieces (Content-Length, chunked and close delimited bodies, 1xx skipped) |
| `StateStreamReassembler`, `StateStreamChunker` | Record format of FFE1 (client and device side) |
| `BleStateStreamTransport` | `IStateStreamTransport` for `StateStreamClient` |
| `BleSnapshotPrimer` | Builds one synthetic full `State` message from GET requests when the client asks for "send all" (BLE has no such command) |
| `BleConnection`, `BleConnectionOptions`, `BleDeviceInfo` | Connect, discover, verify, subscribe, identify, reconnect with back-off |
| `BleDeviceTransport`, `BleCapabilities` | `IDeviceTransport` for the app: `CreateHttpClient`, `CreateStateStreamClient`, `Endpoint`, capability flags |
| `BleTransportException`, `BleErrorKind`, `BleErrorText`, `BlePlatformErrors` | Errors with a `FriendlyMessage`; status and HRESULT mapping shared with the Windows project |
| `Testing.FakeGattLink`, `Testing.FakeBleScanner`, `Testing.SimulatedBlePlatform` | Loopback bar: tunnelled bytes go to a real HTTP server (the simulator), state messages are chunked onto FFE1 |

## Typical use

```csharp
IBlePlatform ble = WindowsBle.IsSupported ? WindowsBle.Platform : new SimulatedBlePlatform(simUri);

// Discover
var tracker = new BleDeviceTracker(eventContext: ui);
tracker.Changed += (_, bars) => ShowBars(bars);
await using var scanner = ble.CreateScanner();
var scan = tracker.RunAsync(scanner, scanCts.Token);

// Pair (once) and connect
await ble.PairAsync(bar.Address, bar.IsPairingMode);
var link = ble.CreateLink(bar.Address);
var connection = new BleConnection(link, new BleConnectionOptions { EventContext = ui });
connection.StateChanged += (_, e) => ShowState(e.Current, e.RetryIn, e.Error?.FriendlyMessage);
await connection.ConnectAsync(ct);                  // throws BleTransportException

// Use it exactly like USB
var transport = new BleDeviceTransport(connection);
var http = transport.CreateHttpClient();            // BaseAddress http://ble-<address>.invalid/, 60 s timeout
var client = new BusyBarClient(http, transport.BaseAddress);
await using var stream = transport.CreateStateStreamClient(o => o.EventContext = ui);
stream.StateUpdated += (_, s) => Render(s);
stream.FrameReceived += (_, f) => DrawMirror(f.Image);
stream.Start();

// Shutdown
await stream.DisposeAsync();
http.Dispose();
await connection.DisposeAsync();
await link.DisposeAsync();
```

## Behaviour summary

- Requests: one at a time in arrival order. `Connection: close` always, `Content-Length` for bodies (0 for POST, PUT, PATCH without body), never chunked, `X-API-Token` and `Expect` removed (the bar treats the tunnel as loopback).
- Before each request the Session counter is read. If it is ahead of the local count the session is reset (write 0, wait for 0). If it is behind, the tunnel waits up to `PreviousCloseWait` (1 s) for the bar to close the previous loopback connection, then resets. After a timeout, cancellation, unreadable response, link loss or stray bytes the next request starts with a reset.
- Timeout: 10 s of silence after the request was written or since the last response bytes, one retry after a reset. `/api/wifi/connect` and requests with `NoTimeoutOption` wait without it (HttpClient.Timeout still applies).
- `POST /api/update` (firmware upload) is refused with `UnsupportedOverBle`; requests above `MaxRequestBytes` (1 MiB) with `TooLarge`. `BleCapabilities.SupportsFirmwareUpload` and `SupportsWebSocket` are false so the UI can hide those features.
- Errors from `HttpClient` are `HttpRequestException` with a `BleTransportException` inner exception. Use `FriendlyMessage` for the UI.
- State stream: `BleStateStreamTransport` returns each reassembled message; `ReceiveAsync` returns null on link loss, so `StateStreamClient` reconnects (it waits for `BleConnection` to be connected again). The silence timeout is 15 s because the bar sends every 1 to 5 s. When `RequestFullSnapshot` is on (default), the primer fetches name, brightness, volume, power, time zone, timer snapshot, both profiles and the front screen through the tunnel and injects them as one message, so `Current` fills like over WebSocket. This costs about 10 requests at start; turn it off with `RequestFullSnapshot = false` or `IncludeScreenInSnapshot = false`.
- `BleDeviceTransport.Endpoint.Transport` is `BleDeviceTransport.TransportKindBle`, which is `(TransportKind)2`: BarUnleashed.Link has no `Ble` member yet. Proposed change for the Link owner: add `Ble = 2` to `TransportKind` and rank it after USB and LAN in `ConnectionManager`. Code that switches on `TransportKind` must treat unknown values as "no token".

## Wiring as an app module

`IAppModule` lives in BarUnleashed.App, so the module class belongs there (this library must not reference the app). Sketch:

```csharp
public sealed class BleModule : IAppModule
{
    public string Id => "ble";
    private IBlePlatform? _ble;

    public void Initialize(AppServices services)
    {
        _ble = simulatorUri is { } sim ? new SimulatedBlePlatform(sim)        // the app's --sim URL
             : OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) ? WindowsBle.Platform : null;
        if (_ble is not null) services.Add(_ble);
    }

    public IEnumerable<PageDescriptor> Pages => [/* Bluetooth page: adapter state, scan list, pair, connect, forget */];

    public async Task StartAsync(CancellationToken ct)
    {
        // Optional: reconnect to the last paired bar from settings, then hand
        // new BleDeviceTransport(connection) to the session like a USB endpoint.
    }
}
```

Add `() => new BleModule()` to `ModuleCatalog.All` and reference BarUnleashed.Ble.Windows from the app project (it targets net10.0-windows10.0.19041.0; guard its use with `OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)`).

## Threading

- GATT value callbacks run on link threads; the tunnel and stream transport only enqueue there.
- `BleConnection` events go to `BleConnectionOptions.EventContext` when set, else to the raising thread. Handler exceptions are swallowed.
- `BleDeviceTracker` events go to its event context when set.
- `BleHttpTunnel.TransferProgress` and `Diagnostic` are raised on the request thread; per request `IProgress<T>` is called directly (use `Progress<T>` created on the UI thread for marshalling).
- All public members are safe to call from any thread. The tunnel object survives reconnects, so `HttpClient`s built on it stay valid for the life of the `BleConnection`.

## Simulator mode

`SimulatedBlePlatform(simulatorUrl)` offers one bar (`02:00:00:00:00:03`, pairing mode) whose `FakeGattLink` holds a raw TCP connection to the simulator like the firmware holds one to its own web server, emulates the Session counter, chunks responses to the MTU and forwards the simulator's `/api/status/ws` messages as 237 byte records. `FakeGattLink` also offers `SimulateLinkLoss`, `SetSessionCounter`, `InjectIndicationAsync`, `PushStateMessageAsync`, `PushStateRecordAsync`, `IndicationFilter` and `SetMaxPduSize` for tests.
