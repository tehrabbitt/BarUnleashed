# Contributing

Thanks for helping. The most valuable contributions right now are reports from real hardware.

## Reporting bugs

Use the bug report form. Include the BarUnleashed version, your Windows build (`winver`), the bar's firmware version (on the bar: Settings, Firmware, Version info), and how the bar is connected. Check [docs/TROUBLESHOOTING.md](docs/TROUBLESHOOTING.md) first, especially for USB problems.

Never paste access keys or API tokens into an issue.

## Building

    dotnet build BarUnleashed.slnx
    dotnet test BarUnleashed.slnx
    dotnet run --project BarUnleashed.App -- --sim

You need the .NET 10 SDK. Everything except the WinRT Bluetooth glue builds and runs on Linux, and the simulator means you can work on most of the app without a bar.

## Pull requests

- Keep changes focused. Add or update tests for behaviour you change.
- Every source file starts with `// SPDX-License-Identifier: GPL-3.0-or-later`.
- Contributions are accepted under GPL-3.0-or-later.
- No telemetry, analytics or new outbound network calls.
- Do not add material from the official BUSY apps (text, icons, images, sounds). Flipper's public GPL and MIT repositories are fine if you record what you used in THIRD-PARTY-NOTICES.md.
- Do not commit secrets, tokens, real serial numbers or real MAC addresses.
- New pages follow the contract in [BarUnleashed.App/README.md](BarUnleashed.App/README.md).

## Branding

The Rabbit-Labs name and logo are trademarks and are not part of the GPL grant. If you publish a fork, replace them. See [BarUnleashed.App/Assets/Brand/README.md](BarUnleashed.App/Assets/Brand/README.md).
