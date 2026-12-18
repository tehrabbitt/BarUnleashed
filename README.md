<p align="center">
  <img src="BarUnleashed.App/Assets/Icons/app-256.png" width="96" alt="BarUnleashed icon">
</p>

<h1 align="center">BarUnleashed</h1>

<p align="center">
  The first Windows companion app for the BUSY Bar by Flipper Devices.<br>
  Made by <a href="https://rabbit-labs.com">Rabbit-Labs</a>. Free and open source.
</p>

<p align="center">
  <a href="https://github.com/tehrabbitt/BarUnleashed/releases"><b>Download</b></a> ·
  <a href="#status">Status</a> ·
  <a href="#features">Features</a> ·
  <a href="docs/TROUBLESHOOTING.md">Troubleshooting</a> ·
  <a href="docs/protocol/README.md">Protocol docs</a>
</p>

![BarUnleashed home screen](docs/screenshots/home.png)

> **Unofficial.** BarUnleashed is not affiliated with, endorsed by, or supported by Flipper Devices or BUSY App. Please do not send them support requests about it.

## Why

The BUSY Bar ships with companion apps for iPhone, Android and Mac. An official Windows app has been announced but, as of December 2026, is still listed as coming soon. BarUnleashed is the first companion app for the bar on Windows: one portable exe, no account, no cloud, no telemetry.

It was written from Flipper's published firmware and client library source, which document the bar's local HTTP API. Nothing was taken from the official apps.

## Status

**Alpha. Read this before you download.**

Version 0.9.x works with a real BUSY Bar over USB and over Wi-Fi (tested on firmware 1.5.1). Bluetooth has only been tested against a simulated bar so far, so expect bugs there, and please report what you find.

| Area | State |
|---|---|
| USB on real hardware | Confirmed on a real bar: live mirror, timer, settings, Wi-Fi setup, firmware, apps and notifications. The bar needs firmware 1.2.4 or newer, see the known issue below |
| Libraries and app logic | Over 600 automated tests pass against a built-in simulated bar |
| Wi-Fi control on real hardware | Confirmed on a real bar: Pair this PC, then unplug USB and the app carries on over Wi-Fi by itself |
| Bluetooth on real hardware | Never run. Checklist in [HARDWARE-TEST.md](BarUnleashed.Ble.Windows/HARDWARE-TEST.md) |
| Tray icon, single instance, token storage on Windows | Written, not confirmed on Windows |
| Call status for Teams, Zoom, Webex | Heuristic and unverified on real installs |

You can try the whole app without a bar: run `BarUnleashed.exe --sim`.

### Known issue: the bar does not connect by USB on current Windows 11

A Windows update from September 2026 (KB5124008) made the built-in USB network driver reject devices running older BUSY Bar firmware. Device Manager shows "Flipper FZCO Network Interface" with Code 10. This is between Windows and the bar, and no app can work around it.

The fix is bar firmware **1.2.4 or newer**, confirmed on a real bar: after the firmware update it connects. Details and ways to update without a Mac or iPhone are in [Troubleshooting](docs/TROUBLESHOOTING.md#the-bar-is-not-found-over-usb).

## Features

| | |
|---|---|
| **USB** | Plug in and go. The bar appears as a network device at `10.0.4.20`, no credentials needed |
| **Live mirror** | The front display, mirrored live in the app |
| **Timer** | Simple, Interval and Infinite timers, the BUSY and CUSTOM positions, pause, skip, add time, stop |
| **Device settings** | Name, brightness, sound, time zone, clock, Bluetooth radio, Matter pairing with QR code |
| **Wi-Fi setup** | Put the bar on your network: scan, join, hidden networks, forget |
| **Wi-Fi control** | Pair the PC once over USB, then control the bar over your network |
| **Bluetooth** | Control the bar over Bluetooth LE on Windows 10 2004 or later |
| **Firmware** | Check for updates, self-update, or update from a file with SHA-256 and battery checks |
| **Apps** | List, install from `.tgz`, start, stop, delete, and edit app settings |
| **Notification API** | A local webhook endpoint that shows notifications on the bar |
| **Call status** | Show "on a call" on the bar while your microphone is in use |
| **Advanced mode** | Remote control, file manager, API console, logs, access tokens |
| **Tray icon** | Remaining time, start, pause, skip, stop |

<table>
  <tr>
    <td><img src="docs/screenshots/timer.png" alt="Running timer"></td>
    <td><img src="docs/screenshots/settings.png" alt="Settings"></td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/notifications.png" alt="Notification composer"></td>
    <td><img src="docs/screenshots/apps.png" alt="Apps"></td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/wifi-control.png" alt="Wi-Fi control"></td>
    <td><img src="docs/screenshots/call-status.png" alt="Call status"></td>
  </tr>
</table>

## Download and run

1. Get the latest `BarUnleashed-x.y.z-win-x64.zip` from [Releases](https://github.com/tehrabbitt/BarUnleashed/releases).
2. Unzip it anywhere. There is no installer.
3. Run `BarUnleashed.exe`.

Requirements: Windows 10 version 2004 or later, or Windows 11, 64-bit. The .NET runtime is bundled.

Settings are kept in a file next to the exe. To remove the app, delete the folder.

Windows SmartScreen may warn about an unrecognised app, because the exe is not code signed. Each release lists a SHA-256 checksum you can compare against.

```
BarUnleashed.exe                              normal start
BarUnleashed.exe --sim                        demo with a simulated bar, no hardware
BarUnleashed.exe --sim timer-running --advanced
```

## Notification API

Turn it on under Notifications, then post to it from anything on your PC:

```powershell
Invoke-RestMethod -Method Post -Uri http://127.0.0.1:8737/v1/notify `
  -ContentType 'application/json' `
  -Body '{"title":"Build","text":"Deploy finished","icon":"check","duration":8}'
```

```bash
curl -X POST http://127.0.0.1:8737/v1/notify \
  -H 'Content-Type: application/json' \
  -d '{"text":"Coffee is ready","icon":"bell"}'
```

It is off by default and listens on this PC only. Ready-made webhook adapters exist for GitHub, Home Assistant, Uptime Kuma, Grafana and Alertmanager. Full reference: [BarUnleashed.Automation/README.md](BarUnleashed.Automation/README.md). Threat model: [SECURITY.md](BarUnleashed.Automation/SECURITY.md).

## Privacy

- No account, no sign-in, no analytics, no crash reporting.
- The app talks to your bar, and to mDNS on your local network when Wi-Fi discovery is on.
- The only request to a vendor server is the optional "Look for firmware online" button, which downloads the public firmware list from `update.busy.app` when you click it.
- Wi-Fi control uses plain HTTP on your LAN, because that is all the bar offers. The app says so before you turn it on.

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download). Builds on Windows and Linux.

```
dotnet build BarUnleashed.slnx
dotnet test BarUnleashed.slnx
dotnet run --project BarUnleashed.App -- --sim
```

Portable Windows build:

```
dotnet publish BarUnleashed.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none
```

### Projects

| Project | Role |
|---|---|
| `BarUnleashed.Core` | Typed HTTP client for all 85 firmware endpoints, timer logic, firmware update, settings |
| `BarUnleashed.Link` | USB probe, mDNS discovery, connection manager, live state stream, screen decoding |
| `BarUnleashed.Ble`, `BarUnleashed.Ble.Windows` | Bluetooth transport: portable protocol logic and the WinRT glue |
| `BarUnleashed.Automation` | Notification webhook server, notification presenter, call status |
| `BarUnleashed.Simulator` | A fake bar: every endpoint, the state stream, scenarios. Used by tests and `--sim` |
| `BarUnleashed.App` | The Avalonia desktop app |
| `tests/` | xunit suites per library, plus integration tests against the simulator |

The bar's local API, state stream, Bluetooth framing and device model are written up in [docs/protocol](docs/protocol/README.md), in case you want to build your own client.

## Contributing

Bug reports from real hardware are the most useful thing right now. See [CONTRIBUTING.md](CONTRIBUTING.md).

## Licence

BarUnleashed is free software under the [GNU General Public License v3.0 or later](LICENSE). It builds on Flipper's GPL firmware and MIT client libraries: see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

**Trademarks.** RABBIT-LABS is a trademark and the rabbit head logo is a registered trademark of Rabbit-Labs LLC. Neither is covered by the GPL. Forks and modified versions must replace them with their own branding: see [Assets/Brand](BarUnleashed.App/Assets/Brand/README.md). BUSY Bar, BUSY and Flipper are trademarks of their respective owners and are used here only to describe compatibility. Microsoft Teams, Zoom and Webex are trademarks of their respective owners.
