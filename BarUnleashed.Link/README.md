# BarUnleashed.Link

Device link library for the BUSY Bar Windows client: discovery, the live state stream, screen frame decoding and HTTP plumbing. No UI, no dependency on BarUnleashed.Core, runs on any .NET 10 platform. MIT licensed; the vendored `.proto` files keep their own MIT notice in `Protos/LICENSE.md`.

## Namespaces

| Namespace | What it contains |
|---|---|
| `BarUnleashed.Link.Discovery` | `UsbProbe`, `MdnsBrowser`, `EndpointValidator`, `ConnectionManager`, `DeviceEndpoint`, `DeviceIdentity` |
| `BarUnleashed.Link.Stream` | `StateStreamClient`, the immutable update records, `DeviceLiveState`, `StateMessageDecoder` |
| `BarUnleashed.Link.Screen` | `ScreenImage`, `FrameDecoder`, `FrameEncoder`, `RunLength`, `ScreenSnapshotDecoder` |
| `BarUnleashed.Link.Http` | `DeviceRateLimitingHandler`, `AsyncRateLimiter`, `ApiTokenHandler` |
| `BarUnleashed.Link` | `IDeviceTransport`, `NetworkDeviceTransport` (builds HttpClient and stream client for an endpoint) |
| `BarUnleashed.Link.Proto.*` | Generated protobuf types. The UI should not need them; the simulator uses them to build messages |

## Typical lifecycle

```csharp
var ui = SynchronizationContext.Current;            // capture on the UI thread

var manager = new ConnectionManager(eventContext: ui);
var usb = new UsbProbe(new UsbProbeOptions { EventContext = ui });
var mdns = new MdnsBrowser(options: new MdnsBrowserOptions { EventContext = ui });   // optional, LAN only
manager.Attach(usb);
manager.Attach(mdns, info => tokenStore.Find(info.UsbMac));                         // token lookup is the app's job
usb.Start();
mdns.Start();

manager.DeviceConnected += (_, e) => Open(e.Device.Preferred);
manager.EndpointSwitched += (_, e) => Reopen(e.Current);    // for example USB unplugged, LAN still there
manager.DeviceDisconnected += (_, e) => Close();

void Open(DeviceEndpoint ep)
{
    var transport = new NetworkDeviceTransport(ep);           // token only applied on LAN
    http = transport.CreateHttpClient();                       // rate limited to 2 req/s, Expect: 100-continue off
    stream = transport.CreateStateStreamClient(o => o.EventContext = ui);
    stream.StateUpdated += (_, s) => Render(s);                // s is a DeviceLiveState
    stream.FrameReceived += (_, f) => DrawMirror(f.Image);     // 72 x 16 BGRA
    stream.Error += (_, e) => ShowBanner(e);
    stream.Start();
}

// Shutdown, in this order:
await stream.DisposeAsync();
http.Dispose();
manager.Dispose();
await usb.DisposeAsync();
await mdns.DisposeAsync();
```

## Discovery

`UsbProbe` checks for an adapter in 10.0.4.0/24, TCP connects to 10.0.4.20:80 (2 s timeout), then reads `/api/version`, `/api/status/device` and `/api/name`. It polls every 2 s and also wakes on `NetworkChange.NetworkAddressChanged`. `State` and `StateChanged` give a `UsbProbeState`:

| `Status` | Meaning | Suggested UI |
|---|---|---|
| `Unknown` | Not probed yet | spinner |
| `NoAdapter` | No USB network adapter. `DriverMayBeMissing` is true on Windows builds older than 10 2004 | "Plug in the bar", or the driver hint when the flag is set |
| `AdapterButNoDevice` | Adapter present, bar not answering. `Detail` has the reason | "Bar is starting or not responding" |
| `Connected` | `Device` (serial, API version, USB MAC, model, name) and `Endpoint` are set | connected |

`StateChanged` fires only when the outcome changes. `ProbeOnceAsync()` runs one probe without the loop. `Trigger()` probes now. For the simulator set `DeviceAddress`, `Port` and `RequireAdapter = false`.

`MdnsBrowser` browses `_http._tcp`, keeps instances named `busybar-*`, and raises `DeviceFound`, `DeviceUpdated`, `DeviceLost` with `MdnsDeviceInfo` (instance name, TXT `name` as `DisplayName`, addresses, `Transport` = `Usb` for 10.0.4.x else `Lan`, `UsbMac` parsed from the instance name). `ScanFailed` reports socket problems; browsing continues. `ScanOnceAsync()` is a manual refresh. It sits behind `IMdnsBrowser` and `IMdnsResolver` so tests can fake it.

`EndpointValidator.Parse(text)` validates what the user types ("192.168.1.40", "busybar.local", "http://host:8080") and returns `IsValid`, `BaseUri`, `Transport` and a user readable `Error`. `ConnectionManager.AddManualEndpointAsync(text, token)` validates, identifies (throws `DeviceIdentificationException`, with `IsUnauthorized` for 403) and adds it.

`ConnectionManager` merges endpoints of the same bar by serial number (or USB MAC before the serial is known), so a bar seen over USB and LAN is one `KnownDevice`. `KnownDevice.Preferred` is USB first. Events: `DeviceConnected`, `DeviceDisconnected`, `EndpointSwitched` (previous and current endpoint), `DevicesChanged` (whole list). `Devices` and `FindBySerial` give the current view.

`DeviceEndpoint`: `BaseUri`, `Transport` (`Usb` or `Lan`), `Token`, `SerialNumber`, `Name`, `ApiVersion`, `UsbMac`, `LastSeen`. Its `ToString()` masks the token.

## Live state stream

`StateStreamClient` connects to `ws://host/api/status/ws` (token as `x-api-token` query parameter only when one is given), sends `{"enable":true,"send":"all"}`, decodes each binary message and reconnects with back-off 1 s, 2 s, 5 s. 5 s without any message counts as link down. `Start()` once; `StopAsync()` or `DisposeAsync()` to end.

Events:

| Event | Payload |
|---|---|
| `ConnectionStateChanged` | `Previous`, `Current` (`Idle`, `Connecting`, `Connected`, `WaitingToReconnect`, `Stopped`), `RetryIn` |
| `StateUpdated` | `DeviceLiveState` after a message with changes was applied |
| `ChangeReceived` | each `StateChange` record |
| `FrameReceived` | `ScreenFrame` (display, `ScreenImage`, encoding, bar time) |
| `InputReceived` | `ButtonInput`, `SwitchInput` or `EncoderInput` |
| `Heartbeat` | bar clock (`DateTimeOffset`) of every message, including empty ones |
| `Error` | `StreamError` with `Kind`: `ClientLimit`, `Unauthorized`, `ConnectFailed`, `ConnectionLost`, `Silence`, `DecodeFailed`, `DeviceError` |

`ClientLimit` means the bar already has 4 live clients; show `StateStreamClient.ClientLimitMessage`. The client keeps retrying every 5 s and recovers on its own when a slot frees up.

`Current` is a `DeviceLiveState` with the latest value of everything (null until first seen): `Name`, `Power` (`PowerKnown` false means the bar reports unknown), `Brightness`, `Volume`, `Wifi`, `FirmwareUpdate`, `FirmwareCheck`, `AutoUpdate`, `Timezone`, `Matter`, `TimerJson` (BusySnapshot JSON text, parse it in Core), `TimerProfiles` (slot `busy` and `custom` with BusyProfile JSON), `Ble`, `AppQueue`, `FrontFrame`, `DeviceTime`. It survives reconnects and is reset by `Start()`.

`StateChange` subclasses: `NameChanged`, `PowerChanged`, `BrightnessChanged`, `VolumeChanged`, `WifiChanged`, `FirmwareUpdateChanged`, `FirmwareCheckChanged`, `AutoUpdateChanged`, `TimezoneChanged`, `MatterChanged`, `TimerChanged`, `TimerProfilesChanged`, `BleChanged`, `AppQueueProgressChanged`, `AppQueueCompleted`, `InputReceived`, `FrameReceived`. Each carries `DeviceTime`.

Pull style alternative: `await foreach (var c in stream.ReadChangesAsync(ct))`. Each enumeration has its own 256 item buffer that drops the oldest items when the consumer is slow.

`RequestFullSnapshotAsync()` asks the bar for all values again. Update progress byte counters are not in the stream; read `GET /api/update/status`.

`StateMessageDecoder.Decode(bytes)` is the pure decoder, usable without a connection.

## Screen

`ScreenImage`: `Width`, `Height`, `Bgra` (4 bytes per pixel, B G R A, rows top to bottom, `Stride` = width * 4). Copies straight into a WPF `WriteableBitmap` (`PixelFormats.Bgra32`) or WinUI `SoftwareBitmap` (`Bgra8`). `ToRgba()`, `GetPixel`, `SetPixel`, `CreateBlank`.

- `FrameDecoder.Decode(encoding, pixelFormat, width, height, data)`: PLAIN, RUN_LENGTH, DEFLATE, DEFLATE_RUN_LENGTH; RGB888 (stored B, G, R), L8, L4.
- `FrameEncoder.Encode(image)` picks RUN_LENGTH when smaller, like the bar; `Encode(image, encoding)` forces one. `ToBgr24`, `ToL4`.
- `RunLength.Decode/Encode(data, blockSize)`: the raw block scheme.
- `ScreenSnapshotDecoder.Decode(body, DisplayKind.Front | Back)`: body of `GET /api/screen?display=0|1` (base64 raw pixels, not a real BMP). Front 72 x 16, back 160 x 80.
- `DisplayGeometry` has the sizes.

## HTTP helpers

- `NetworkDeviceTransport(endpoint).CreateHttpClient()`: base address set, rate limited, token header on LAN only. Pass one shared `AsyncRateLimiter` to every transport for the same bar if the app creates several clients.
- `DeviceRateLimitingHandler`: `DelegatingHandler`, default 2 requests per second per host and port, retries GET on HTTP 508 (bar overloaded).
- `ApiTokenHandler`: adds `X-API-Token`. Never use it on USB.

## Threading

- Without an event context, all events are raised on thread pool threads (the receive or polling loop). Handlers must not block and must marshal to the UI thread themselves.
- With `EventContext` (stream, probe, mDNS options) or the `eventContext` constructor argument (`ConnectionManager`), events are posted to that `SynchronizationContext`. Pass the UI context to get every event on the UI thread.
- A throwing event handler is caught and ignored, so it cannot stop a loop.
- `Current`, `State`, `Devices` and `ConnectionState` are safe to read from any thread and return immutable snapshots.
- All types are safe to dispose from the UI thread. `DisposeAsync` on the stream client waits for the loop to finish (normally well under a second) and closes the socket.

## Not in this library

BLE (see `BLE.md`), timer logic, JSON models of the HTTP API, token storage (DPAPI belongs in the app), cloud access.
