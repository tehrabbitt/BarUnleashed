# Third-party notices

BarUnleashed is licensed under GPL-3.0-or-later. It includes or derives from the following works.

| Work | Licence | Copyright | Used for |
|---|---|---|---|
| busybar-protobuf (`.proto` files in `*/Protos`) | MIT | 2026 BUSY App | State stream message definitions |
| busylib-kmp, busylib-ts, busylib-py | MIT | Flipper FZCO, BUSY App | Reference for client behaviour |
| busybar-firmware | GPL-2.0-or-later | 2024-2026 Flipper FZCO | Reference for device behaviour. Adapted files are listed below |

## Adapted files


- `BarUnleashed.Ble/Stream/StateStreamReassembler.cs` (class `StateStreamReassembler`): reassembly rules adapted from busylib-kmp `components/bridge/transport/ble/impl/src/commonMain/kotlin/net/flipper/bridge/connection/transport/ble/impl/streaming/BleStatusStreamingPacketParser.kt` (MIT, Flipper FZCO, BUSY App). Taken: header validation and the in-order acceptance algorithm.
- `BarUnleashed.Ble/Http/BleHttpTunnel.cs`: request procedure (lock per exchange, Session counter comparison and reset, Connection: close, 10 s timeout with one retry after reset) adapted from busylib-kmp `components/bridge/transport/ble/impl/src/commonMain/kotlin/net/flipper/bridge/connection/transport/ble/impl/FHttpBLEEngine.kt` and `.../ios/serial/FIOSResetSerialBleApiImpl.kt` (MIT, Flipper FZCO, BUSY App). Taken: protocol behaviour only, no code.
- `BarUnleashed.Ble/Testing/FakeGattLink.cs` and `StateStreamChunker` in `BarUnleashed.Ble/Stream/StateStreamReassembler.cs`: device side emulation of busybar-firmware `applications/services/ble/http/ble_http_repeater.c` (counter on open and close, reset on written zero, 237 byte indication chunks) and `applications/services/ble/streaming/ble_streaming.c` (6 byte record header, 231 byte payload, zero padding) (GPL-2.0-or-later, Flipper FZCO). Taken: behaviour and record layout.
- `BarUnleashed.Automation/Notifications/FontMetrics.cs`: advance widths of the printable ASCII glyphs of busybar-firmware `assets/shared/fonts/ttf/*.ttf` (BUSY pixel fonts and LanaPixel, OFL-1.1) at the sizes in `assets/shared/fonts/ttf/convert_all.sh`. Taken: a numeric width table only, no glyph outlines.
- `BarUnleashed.App/Styles/Icons.axaml`: icon outlines converted by `BarUnleashed.App/Tools/make_icons.py` from busybar-firmware `assets/frontend/assets/icons/bi/*.svg` and `assets/frontend/assets/icons/bi-unused/*.svg` (GPL-2.0-or-later, Flipper FZCO). Taken: the SVG path data of the icons listed in the script (paths merged per icon, faded layers dropped).
- `BarUnleashed.App` layout: the information architecture of the on-device web UI in busybar-firmware `assets/frontend` (live preview with stream banners, connection and battery in the header) was used as a layout reference only (GPL-2.0-or-later, Flipper FZCO). No code taken.
- `BarUnleashed.Automation/Presence/MicrophoneInUseSource.cs` (`MicrophoneConsentStore`): approach from busylib-kmp `components/tools/oncall/impl/src/jvmMain/kotlin/net/flipper/tools/oncall/impl/watcher/JvmMicrophoneUsageDetector.kt` (MIT, Flipper FZCO). Taken: the registry key paths and the "LastUsedTimeStart set, LastUsedTimeStop zero" rule, reimplemented in C#.
- `BarUnleashed.App/Pages/Apps/SettingsSchema.cs`, `AppsPageViewModel.cs`, `AppInstallViewModel.cs`: behaviour adapted from busybar-firmware `assets/frontend/stores/appsStore.ts`, `assets/frontend/util/appSettings.ts` and `assets/frontend/components/Tab/Apps/*.vue` (GPL-2.0-or-later, Flipper FZCO), with limits from `lib/js_app/js_app_settings.c`. Taken: the settings schema shape, UTF-8 byte length rule and default limits, integer step snapping, the icon and schema storage paths, stage then install flow and the list of stage error codes. Reimplemented in C# with original wording.

## Fonts and assets

| Asset | Licence | Copyright | Where |
|---|---|---|---|
| Inter (Regular, Medium, SemiBold, Bold) via the Avalonia.Fonts.Inter package | OFL-1.1 | 2016 The Inter Project Authors | Interface text in BarUnleashed.App |
| JetBrains Mono Regular, Medium, Bold (`BarUnleashed.App/Assets/Fonts`, from github.com/JetBrains/JetBrainsMono, licence in `JetBrainsMono-OFL.txt`) | OFL-1.1 | 2020 The JetBrains Mono Project Authors | Numerals and technical values in BarUnleashed.App |
| Icon outlines in `BarUnleashed.App/Styles/Icons.axaml` | GPL-2.0-or-later | 2024-2026 Flipper FZCO | See adapted files above |

The BarUnleashed window and tray icons, the rabbit glyph, the bar outline in the live mirror and the connect illustration are original artwork of this project (GPL-3.0-or-later).

## Libraries used by the desktop app

| Library | Licence |
|---|---|
| Avalonia, Avalonia.Desktop, Avalonia.Skia, Avalonia.HarfBuzz, Avalonia.Headless, Avalonia.Themes.Fluent2, Avalonia.Fonts.Inter | MIT |
| CommunityToolkit.Mvvm | MIT |
| SkiaSharp, HarfBuzzSharp | MIT |

## Trademarks

RABBIT-LABS and the rabbit head logo are trademarks of Rabbit-Labs LLC. The logo files in `BarUnleashed.App/Assets/Brand` are not licensed under the GPL: forks and modified versions must replace them with their own branding.

BUSY Bar, BUSY and Flipper are trademarks of their respective owners and are used only to describe compatibility. Microsoft Teams, Zoom and Webex are trademarks of their respective owners.
