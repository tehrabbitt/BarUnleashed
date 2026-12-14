# BarUnleashed.Simulator

A fake BUSY Bar for development and testing of the unofficial Windows client. It implements the device side of the local HTTP API (all 85 endpoints of `docs/protocol/02-api.json`), the protobuf state stream on `/api/status/ws`, and a simple renderer for the 72 x 16 front display and the 160 x 80 back display. State lives in memory and is lost on exit.

It is an independent implementation built from the specs in `docs/protocol/`. It does not reference the client projects.

## Run

```
dotnet run --project BarUnleashed.Simulator -- --urls http://127.0.0.1:8480
dotnet run --project BarUnleashed.Simulator -- --urls http://127.0.0.1:8480 --scenario timer-running
dotnet run --project BarUnleashed.Simulator -- --transport wifi --access key --key abcd1234
dotnet run --project BarUnleashed.Simulator -- --selftest
```

The simulator binds to loopback by default. Stop it with Ctrl+C or SIGTERM.

| Option | Meaning |
|---|---|
| `--urls <url>` | Listen address, default `http://127.0.0.1:8480`. Port 0 picks a free port |
| `--scenario <name>` | Initial device state, see below |
| `--api-version <x.y.z>` | Reported API version (default 29.1.0). Endpoints with a higher `minApiSemver` answer 400 |
| `--access disabled\|enabled\|key` | Wi-Fi access mode |
| `--key <key>` | Access key, 4 to 32 letters and digits, required for `--access key` |
| `--transport usb\|wifi` | How connections are classified. `usb`: no credential needed, a wrong token gives 403. `wifi`: the access mode applies |
| `--max-package-mb <n>` | Limit for firmware and app packages, default 100 |
| `--max-storage-upload-kb <n>` | Optional limit for storage and asset uploads (the firmware has none) |
| `--storage-mb <n>` | Capacity of the fake `/ext` file system, default 32 |
| `--reboot-seconds <n>` | Downtime of a simulated reboot, default 2 |
| `--update-speed <factor>` | Speeds up simulated update steps |
| `--verbose` | ASP.NET Core console logging |
| `--selftest` | Starts on a free loopback port, runs about 45 checks over HTTP and WebSocket, prints PASS/FAIL and exits non-zero on failure |

## Scenarios

| Name | State |
|---|---|
| `default` | Idle, Wi-Fi connected to `SIM-Network`, charging at 85 %, API 29.1.0, transport usb, access disabled |
| `timer-running` | SIMPLE timer of 25 min started 5 min ago |
| `rest-phase` | INTERVAL session (25/5 min x4, autostart) in the first rest phase, 4 min left |
| `low-battery` | Discharging at 12 %; firmware upload and install are refused |
| `update-available` | Update check already done, version 1.2.0 available |
| `wifi-disconnected` | Wi-Fi disconnected (scan works, account status disconnected) |
| `old-api` | Reports API 18.3.0; newer endpoints (tokens, log dump, account backend, app queue) answer 400 `Bad Request` |
| `locked-wifi` | Transport wifi with access disabled: everything except version, access and transport gives 403 |

Command line options are applied after the scenario, so `--scenario locked-wifi --access enabled` works.

## Fake data

- Identity: serial `SIM0000000000001`, MACs `02:00:00:00:00:01` (USB), `:02` (Wi-Fi), `:03` (BLE), firmware 1.1.1 target 22.
- Wi-Fi networks (name, security, password): `SIM-Network` WPA2 `simulator`, `SIM-Office` WPA2/WPA3 `password123`, `SIM-Guest` Open (empty password), `SIM-Legacy` WEP `abcde`, `SIM-Modern` WPA3 `simulator3`. Any other SSID gives `Access point not found`.
- Apps: `sim.example.clock` (with settings `show_seconds`, `color`) and `sim.example.counter` (no settings schema, API 27.0.0).
- Storage: stock animations, sounds and theme files under `/ext/apps_assets`, apps under `/ext/user_assets`, `/ext/log.txt`.
- Matter pairing: QR `MT:SIM00000000000000000`, manual code `0000-000-0001`.
- Time zones: a fixed list of 15 entries without daylight saving.

## Hosting in-process (tests)

```csharp
await using var sim = await SimulatorHost.StartAsync(new SimulatorOptions
{
    Urls = "http://127.0.0.1:0",
    Scenario = "default",
    RebootDuration = TimeSpan.FromMilliseconds(500),
});
using var http = new HttpClient { BaseAddress = new Uri(sim.Url) };
var version = await http.GetStringAsync("/api/version");

lock (sim.State.Sync)
{
    Assert.Equal("SIMPLE", sim.State.Timer.Type);
    sim.State.Transport = "wifi";        // state can be changed between requests
    sim.State.AccessMode = "key";
    sim.State.AccessKey = "abcd1234";
}
```

- `SimulatorHost.StartAsync(SimulatorOptions)` starts Kestrel and returns the host with the bound `Url`, `State` (`DeviceState`), `Hub` and `Router`.
- `SimulatorHost.Build(string[] args)` returns an unstarted `WebApplication` for callers that want to own its lifetime. `DeviceState` is a singleton in its services.
- Hold `DeviceState.Sync` while reading or writing `DeviceState`. Useful members: `Timer`, `BusyProfile`, `CustomProfile`, `Draw`, `InputLog`, `Storage`, `Tokens`, `Wifi`, `Power`, `Update`, `Apps`, `Queue`, `BootTimeS`, `FirmwareVersion`, `ClockOffsetMs`.
- `Rle.Decode` and `Png.Encode` are public helpers for frame and asset assertions.

## Protobuf

The `.proto` files in `Protos/` are vendored unchanged from busybar-protobuf (MIT, see `Protos/LICENSE.md`) and compiled with Grpc.Tools into the namespaces `BSBState`, `BSBFrame`, `BSBTimer`, `BSBUpdate`, `BSBInput`, `BSBError`, `BSBUtil`.

## Known deviations from a real device

- Authentication by transport flag instead of the network interface; the loopback rule and the on-device app header are not emulated.
- No mDNS, no BLE, no cloud proxy, no telnet CLI, no `x-local-only` blocking.
- Firmware bundles and app packages are only inspected (tar or tar.gz, `update.json` or `appmeta/manifest.json`), never verified or executed. Queue installs from URL never download anything.
- Wi-Fi, BLE, Matter and the account link are state machines with fake data. Matter commissioning never completes.
- Audio is not played; playback state lasts for the PCM duration of the file.
- The renderer is a simple approximation: two built-in fonts, no text scrolling, animations and non-PNG images are placeholder boxes, no themes.
- Time zones have fixed offsets. The device clock is the host clock plus the offset set with `POST /api/time/timestamp`.
- 508 overload replies are never produced.
- Error texts that the spec does not give are invented; see NOTES.md for every choice made on ambiguous points.
