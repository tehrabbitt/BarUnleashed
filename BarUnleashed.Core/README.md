# BarUnleashed.Core

Device logic for the unofficial Windows companion of the BUSY Bar: a typed HTTP client for all 85 firmware endpoints, DTOs, the timer domain, capability detection, firmware update flows, draw helpers and a portable settings store. Class library, `net10.0`, no UI, no Windows-only APIs except the optional DPAPI protector. MIT.

Assumptions about unclear spec points are listed in [NOTES.md](NOTES.md).

## Namespaces

| Namespace | Contents |
|---|---|
| `BarUnleashed.Core.Api` | `IBusyBarClient`, `BusyBarClient`, sub-client interfaces, `BusyBarClientOptions`, exceptions, `StoragePaths`, `AccessKeys`, `DeviceTimeFormat`, `ScreenFrameDecoder`, `ProgressStreamContent` |
| `BarUnleashed.Core.Models` | Request and response records (snake_case on the wire), tolerant enums (`Unknown = 0` for values the client does not know), `Brightness`, `ScreenFrame` |
| `BarUnleashed.Core.Timer` | `TimerController`, `TimerService`, `TimerStateMachine`, `TimerCountdown`/`TimerView`, `DeviceClock`, `ClockSync`, `TimerValidation`, `TimerLimits` |
| `BarUnleashed.Core.Capabilities` | `DeviceCapabilities`, `CapabilityProbe`, `ApiVersion`, `ApiEndpoints` (table of all endpoints with minimum versions) |
| `BarUnleashed.Core.Firmware` | `FirmwareUpdater`, `UpdatePreflight`, `FirmwareFile` (SHA-256), `RebootDetector`, `FirmwareDirectory` (parse only) |
| `BarUnleashed.Core.Draw` | `DrawRequest` and element records, `DrawRules`, `DisplayGeometry`, `PixelBuffer`, `PngEncoder`, `XpmEncoder`, `StatusImagePublisher` |
| `BarUnleashed.Core.Settings` | `SettingsStore`, `AppSettings`, `KnownDevice`, `ISecretProtector`, `DpapiSecretProtector`, `PlaintextRefusingSecretProtector` |
| `BarUnleashed.Core.Json` | `BusyBarJsonContext` (source generated), converters |

## Creating the client

```csharp
var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan }; // per-request timeouts come from the options
IBusyBarClient bar = new BusyBarClient(http, BusyBarClient.UsbBaseUri);              // USB: never pass a token
IBusyBarClient lan = new BusyBarClient(http, new Uri("http://192.0.2.50/"), token);  // Wi-Fi with key or minted token
```

- `X-API-Token` is sent only when `ApiToken` is non-empty. It is settable at runtime. On USB keep it `null`: a wrong token over USB gives 403.
- `X-API-Sem-Ver` is not sent unless `BusyBarClientOptions.ApiSemVer` is set.
- Options (`BusyBarClientOptions`, record with defaults): `RequestTimeout` 15 s, `LongRequestTimeout` 120 s (Wi-Fi connect and similar), `UploadTimeout` infinite, `MinRequestInterval` 250 ms, `OverloadRetryCount` 2, `OverloadRetryDelay` 1 s, `MaxUploadBytes` 100 MiB, `UploadBufferSize`, `TimeProvider`.
- Thread safe; use one instance per device. All methods are async and take a `CancellationToken`.
- Uploads take `(Stream content, long length, IProgress<long>? progress)`. The body is sent with an explicit `Content-Length`, no chunking, no `Expect: 100-continue`. Do not pause the source stream: the device aborts after 3 to 5 s idle.

### Errors

| Exception | When |
|---|---|
| `BusyBarApiException` | Any non-2xx reply. `StatusCode`, `Error` (device text), `ErrorCode` (when sent), `Method`, `Path`, `ErrorIs(text)`, `LooksLikeUnsupportedEndpoint` |
| `BusyBarForbiddenException` | 403: missing or wrong token, Wi-Fi access disabled, minted token used for an owner-only call |
| `BusyBarIncompatibleVersionException` | 405 `Incompatible API version` (only when `ApiSemVer` is set) |
| `BusyBarResourceLimitException` | 508. `IsOverload` true for `Resource Limit Reached` (already retried), false for storage errors |
| `BusyBarTimeoutException` | Per-request timeout elapsed (caller cancellation stays `OperationCanceledException`) |
| `BusyBarConnectionException` | Device unreachable or connection dropped |

Many causes are distinguishable only by the error text, for example `ex.ErrorIs("Name is too long")`, `ex.ErrorIs("Scan not possible when connected")`, `ex.ErrorIs("Not drawn due to low priority")`.

## Sub-clients

| Property | Method | Endpoint |
|---|---|---|
| `System` | `GetVersionAsync` | GET /api/version |
| | `GetTransportAsync` | GET /api/transport |
| | `GetStatusAsync` | GET /api/status |
| | `GetDeviceAsync` / `GetFirmwareAsync` / `GetSystemAsync` / `GetPowerAsync` | GET /api/status/{device,firmware,system,power} |
| | `DumpLogAsync(fileName?)` | POST /api/log_dump |
| | `GetStateStreamUri()` | builds `ws://.../api/status/ws` with token and version in the query (no request) |
| `Access` | `GetAsync` | GET /api/access |
| | `SetAsync(AccessMode, key?)` | POST /api/access |
| | `ListTokensAsync` / `CreateTokenAsync(name)` / `RevokeAllTokensAsync` / `RevokeTokenAsync(shortId)` | /api/access/tokens |
| `Name` | `GetAsync` / `SetAsync(name)` | GET, POST /api/name |
| `Time` | `GetAsync` (raw) / `GetDeviceTimeAsync` (parsed `DateTimeOffset`) | GET /api/time |
| | `SetAsync(DateTimeOffset)` | POST /api/time/timestamp |
| | `GetTimezoneAsync` / `SetTimezoneAsync(name)` / `GetTimezoneListAsync` | /api/time/timezone, /api/time/tzlist |
| `Display` | `GetBrightnessAsync` / `SetBrightnessAsync(Brightness)` | /api/display/brightness (`Brightness.Auto`, `Brightness.Fixed(0..100)`) |
| `Audio` | `GetVolumeAsync` / `SetVolumeAsync(volume, silent)` | /api/audio/volume (use `silent: true` while dragging a slider) |
| | `PlayAsync(PlayAudioRequest)` / `StopAsync` (false when nothing played) | /api/audio/play |
| `Assets` | `UploadAsync(app, file, stream, length, progress)` / `DeleteAllAsync(app)` | /api/assets/upload |
| | `DrawAsync(DrawRequest)` / `ClearDrawAsync(app?, elementIds?)` | /api/display/draw |
| `Screen` | `GetFrameAsync(DisplayId)` returns `ScreenFrame` (`ToRgba()`) | GET /api/screen |
| `Input` | `SendKeyAsync(InputKey)` | POST /api/input |
| `Timer` | `GetSnapshotAsync` / `SetSnapshotAsync` | /api/busy/snapshot |
| | `GetProfileAsync(ProfileSlot)` / `SetProfileAsync(ProfileSlot, BusyProfile)` | /api/busy/profiles/{busy,custom} |
| `Wifi` | `GetStatusAsync` / `ScanAsync` / `ConnectAsync(WifiConnectRequest)` / `DisconnectAsync` | /api/wifi/* |
| `Ble` | `GetStatusAsync` (503 becomes `BleState.Error`) / `EnableAsync` / `DisableAsync` / `ForgetPairingAsync` | /api/ble/* |
| `SmartHome` | `GetPairingAsync` / `StartPairingAsync` (QR and manual code) / `EraseAllPairingsAsync` (device reboots) | /api/smart_home/pairing |
| | `GetSwitchAsync` / `SetSwitchAsync` | /api/smart_home/switch |
| `Storage` | `ListAsync` / `ReadAsync` / `ReadToAsync(path, destination, progress)` / `WriteAsync(path, stream, length, append, progress)` / `RemoveAsync` / `MakeDirectoryAsync` / `RenameAsync` / `GetStatusAsync` | /api/storage/* |
| `Update` | `UploadAsync(stream, length, progress)` returns `FirmwareUploadResult` (`Accepted` or `ProbablyAccepted`) | POST /api/update |
| | `CheckAsync` / `GetStatusAsync` / `GetChangelogAsync(version)` / `InstallAsync(version)` / `AbortDownloadAsync` | /api/update/* |
| | `GetAutoUpdateAsync` / `SetAutoUpdateAsync` | /api/update/autoupdate |
| `Account` | `GetInfoAsync` / `GetStatusAsync` / `LinkAsync` / `UnlinkAsync` / `GetBackendAsync` / `SetBackendAsync` | /api/account/* |
| `Apps` | `ListAsync` / `StageAsync(stream, length, progress)` / `InstallAsync(installKey)` / `LaunchAsync` / `QuitAsync` / `DeleteAsync` | /api/apps/* |
| | `GetSettingsAsync` / `SetSettingsAsync` / `ResetSettingsAsync` | /api/apps/settings |
| | `GetRunningAsync` (null when none) / `GetQueueAsync` / `EnqueueAsync` / `CancelQueueItemAsync` / `CancelAllQueuedAsync` | newer firmware, check `DeviceCapabilities.AppQueue` |

Helpers: `StoragePaths.IsValid`, `StoragePaths.IsUserWritable` (only `/ext/user_assets` should be writable in a file manager by default), `AccessKeys.IsValidKey`, `DeviceTimeFormat`.

App settings schemas are not served by the API; read `/ext/user_assets/<app id>/appmeta/settings.json` with `Storage.ReadAsync`.

## Connect sequence

```csharp
var caps = await CapabilityProbe.DetectAsync(bar);          // GET /api/version (+ app queue probe if needed)
var status = await bar.System.GetStatusAsync();             // identity: status.Device.SerialNumber
var clock = new DeviceClock();
var sample = await ClockSync.MeasureAsync(bar.Time);        // device minus PC
clock.Apply(sample);
if (!sample.IsWithin(ClockSync.DefaultTolerance)) { /* offer ClockSync.SetDeviceTimeToPcAsync(bar.Time), then offset = 0 */ }
```

`DeviceCapabilities`: `Version`, `Support(method, pathTemplate)` returns `Supported`, `Unsupported` or `Unknown`; `IsSupported`, `MayBeSupported`; flags `Transport`, `AccessTokens`, `LogDump`, `DetailedStatus`, `TimezoneList`, `TimerSnapshot`, `TimerProfiles`, `SmartHome`, `BleForgetPairing`, `StorageRename`, `StorageStatus`, `SelfUpdate`, `AutoUpdate`, `AccountInfo`, `AccountBackend`, `AppQueue`, `IsNewerMajorThanAnalysed`. Path templates are those in `ApiEndpoints.All` (for example `/api/busy/profiles/{slot}`).

## Driving the timer

There are no start or stop endpoints: every action writes a whole snapshot. The device ignores a snapshot whose timestamp is not newer than its last one (still HTTP 200) and rejects one more than 60 s ahead of its clock. `TimerController` handles both rules; `TimerService` adds the I/O and a read back.

```csharp
var controller = new TimerController(clock);                // clock: IDeviceClock, e.g. DeviceClock with measured offset
var timer = new TimerService(bar, controller);

await timer.StartProfileAsync(ProfileSlot.Busy);            // runs the profile behind the BUSY switch position
await timer.StartSimpleAsync(TimeSpan.FromMinutes(25));
await timer.StartIntervalAsync(TimerSettings.Interval(TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5), cycles: 4, autostart: true));
await timer.StartInfiniteAsync();
TimerCommandResult r = await timer.PauseAsync();            // also ResumeAsync, TogglePauseAsync, SkipAsync,
                                                            // RestartPhaseAsync, AddTimeAsync, StopAsync
if (!r.Confirmed) { /* the device did not adopt it: check the clock */ }
await timer.SaveProfileAsync(ProfileSlot.Custom, profile);  // stamps, writes, returns what the device stored
```

Each command reads the current snapshot first, so it is correct even if the UI state is stale. When the state stream is used for confirmation, create the service with `VerifyByReadBack = false` and feed stream snapshots to `controller.Observe(doc)`.

Without I/O, `TimerController` builds documents: `StartSimple`, `StartInterval`, `StartInfinite`, `StartProfile`, `Pause`, `Resume`, `TogglePause`, `Skip`, `RestartPhase(current, simpleTotal?)`, `AddTime`, `Stop`, `StampProfile(slot, profile)`; `Observe`/`ObserveProfile` record device timestamps. `TimerTimestampException` means no acceptable timestamp exists (device clock far off).

Display countdown (the device publishes snapshots only on changes):

```csharp
TimerView v = TimerCountdown.Compute(lastSnapshot, clock);   // call on a UI timer, e.g. every 250 ms
// v.Type, v.Phase (Idle, Work, Rest), v.IsActive, v.IsPaused, v.Remaining, v.RemainingText ("12:34" or "1:02:03"),
// v.PhaseTotal, v.PhaseEndsAt (device clock), v.Progress (0..1), v.WorkCycle / v.TotalCycles, v.IsLastPhase,
// v.FinishedSinceSnapshot, v.Projected (snapshot advanced to now)
```

`TimerStateMachine.Project(doc, nowMs)` applies the firmware rules: phases end by time, autostart off waits paused at full length, the session ends after the last work phase (index `2N-2`). `TimerValidation` mirrors the firmware checks for snapshots and profiles; `TimerLimits` has bounds, defaults and the stock theme names.

## Firmware update

```csharp
var updater = new FirmwareUpdater(bar);
UpdatePreflightResult pre = await updater.PreflightAsync();                   // battery >= 40 %, is_allowed
await updater.PushFileAsync(path, expectedSha256, progress);                   // path C: local file, SHA-256 checked first
await updater.PushAsync(stream, length, expectedSha256, progress);              // path B
await updater.SelfUpdateAsync(version: null, progress);                        // path A: device downloads itself
UpdateCheckState check = await updater.CheckForUpdateAsync();
```

Progress is `FirmwareUpdateProgress(Stage, Done, Total, DeviceStatus)` with stages `Verifying`, `Preflight`, `Uploading`, `Checking`, `Downloading`, `Installing`, `WaitingForReboot`, `Completed`. Completion is detected by a changed `boot_time` (`RebootDetector`). Failures throw `FirmwareUpdateException`. Block other UI requests while uploading and show a "do not unplug" state. `FirmwareDirectory.Parse(json).SelectLatest(target)` implements the vendor file selection rule; this library never downloads anything.

## Drawing

- `DisplayGeometry`: front 72 x 16 RGB (frame B, G, R), back 160 x 80 with 16 grey levels; `FontHeight(DrawFont)`.
- `DrawRequest { ApplicationName, Priority, LedNotificationColor, Elements }` with `TextElement`, `ImageElement`, `AnimationElement`, `CountdownElement`, `RectangleElement`, `XpmBitmapElement`. `Validate()` returns client side errors. Drawing is refused (409) during a timer session. The element enums (`DrawFont`, `DrawAlign`, `DisplayTarget`, `RectangleFill`, `CountdownDirection`, `ShowHours`) live in `BarUnleashed.Core.Models`.
- `PixelBuffer` (RGBA), `PngEncoder.Encode(buffer, ColorMode)`, `XpmEncoder.Encode(buffer)` (max 32 colours, for small inline bitmaps without upload).
- `StatusImagePublisher.ShowAsync(bar, buffer, options)` uploads a PNG and draws it (application `busybar_win`, file `status.png`); `HideAsync` removes it.
- `PixelBuffer.FromFrame(await bar.Screen.GetFrameAsync(DisplayId.Front))` for a snapshot preview.

## Settings

```csharp
var store = new SettingsStore();                // file BusyBarSettings.json next to the exe; path and ISecretProtector injectable
store.Load();
var dev = store.GetOrAddDevice(status.Device.SerialNumber);
dev.Name = "..."; dev.LastHost = "10.0.4.20"; dev.LastTransport = TransportType.Usb;
if (store.CanStoreSecrets) store.SetApiToken(serial, token, shortId);   // DPAPI on Windows
string? token = store.GetApiToken(serial);       // null when absent or not decryptable here
store.Save();                                    // atomic write
```

`AppSettings`: `LastDeviceSerial`, `Devices` (`KnownDevice`: serial, name, last host and transport, versions, last seen, protected token, token short id), `Preferences` (`AdvancedMode`, `AutoSetDeviceClock`, `StartWithWindows`, `Extra`). Without DPAPI, `SetApiToken` throws `SecretProtectionUnavailableException`; tokens are never written in clear text.

## Testing

`dotnet test tests/BarUnleashed.Core.Tests` (xunit, fake `HttpMessageHandler`, one loopback socket test for upload framing).
