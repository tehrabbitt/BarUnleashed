# BUSY Bar protocol notes

Reference notes on how a client talks to a BUSY Bar, written while building BarUnleashed. They were derived from Flipper's published sources: the GPL firmware ([busy-app/busybar-firmware](https://github.com/busy-app/busybar-firmware)) and the MIT client libraries (busylib-kmp, busylib-ts, busylib-py, busybar-protobuf). File and line references point into those repositories as they stood in December 2026 (firmware API version 29.1.0) and will drift.

| Document | Contents |
|---|---|
| [01-transports-and-discovery.md](01-transports-and-discovery.md) | USB network link, Wi-Fi discovery by mDNS, Bluetooth, authentication |
| [02-http-api.md](02-http-api.md) | Every HTTP endpoint: parameters, bodies, errors, versioning |
| [02-api.json](02-api.json) | The same list in machine readable form |
| [03-realtime-and-ble.md](03-realtime-and-ble.md) | WebSocket state stream, screen frames, Bluetooth framing |
| [06-device-model.md](06-device-model.md) | Displays, timer state machine, draw model, firmware and app package formats |

These are unofficial and may contain mistakes. Items marked INFERRED were not confirmed in source. Nothing here was checked against real hardware.
