# Implementation notes and assumptions

Where the specification is ambiguous, marked INFERRED, or silent, BarUnleashed.Link takes the lenient choice below.

## Protobuf

- The `.proto` files in `Protos/` are copies of the MIT licensed busybar-protobuf files (licence in `Protos/LICENSE.md`). The only change is one added `option csharp_namespace` line per file, so the generated types land in `BarUnleashed.Link.Proto`, `BarUnleashed.Link.Proto.Frames`, `.Inputs`, `.Timers`, `.Util`, `.Errors`, `.Updates`, `.Apps` and `.BleState`. The nanopb `.options` files are not vendored.
- The repeated field `BSB_Timer.Profiles.profiles` is generated as `Profiles_` (C# name clash with the class).
- Enum values unknown to this build are passed through as undefined values of the matching C# enum rather than rejected.

## State stream

- Handshake: one text frame `{"enable":true,"send":"all"}` (combined form, documented as processed in order). `RequestFullSnapshot = false` sends only `{"enable":true}` like the vendor libraries.
- `Connected` is raised on the first non-error message, not on the WebSocket upgrade, because a rejected client (4 client limit) is upgraded first and then receives an error.
- Client limit: on `RESOURCE_LIMIT` the client raises `StreamErrorKind.ClientLimit` and keeps retrying with the longest back-off delay (default 5 s), so it connects as soon as another client leaves. No `ConnectionLost` error is raised for the close that follows the limit message.
- Any error with severity `FATAL` ends the session and triggers a reconnect. Non-fatal device errors are only reported.
- Liveness: 5 s without any message (heartbeats arrive about once per second) is treated as link down; the client reconnects.
- Keepalive: the bar pings every 10 s and `ClientWebSocket` answers automatically. The client sends no pings (`KeepAliveInterval = 0`).
- Back-off: 1 s, 2 s, 5 s, then 5 s repeatedly; reset after a session that received data.
- Text frames from the server (not specified) are ignored.
- `Timer.json` with `GZIP` compression is honoured although current firmware always sends `PLAIN`. Data starting with the gzip magic bytes is also inflated.
- A single undecodable update (for example a corrupt frame) is skipped and counted in `DecodedStateMessage.SkippedUpdates`; the other updates of the message are kept and a `DecodeFailed` error is raised.

## Screen

- RLE block size: 3 for RGB888, 2 for L4 (firmware), 1 for L8. For L4 the decoder retries with block size 1 (the TypeScript library's assumption) when block size 2 does not give the expected length. No back display frames are streamed today, so this is untested against hardware.
- RLE opcodes with a count of 0 are skipped (as the TypeScript decoder does) instead of being rejected.
- `DEFLATE` encodings use zlib framing (`ZLibStream`), matching the browser `DecompressionStream("deflate")` used by the TypeScript library. The firmware never sends them.
- The encoder emits a repeat run for 2 or more equal blocks and literal runs otherwise, splitting at 127. Its output is valid for the decoder but is not guaranteed to be byte identical to the firmware encoder.
- `GET /api/screen`: whitespace and stray quotes are stripped before base64 decoding. Display 1 accepts 6400 bytes (L4, low nibble first) and, leniently, 12800 bytes as L8. If a future firmware ever adds a real BMP header (starts with `BM` and the size field matches), it is skipped; row order is not flipped in that case.
- `ScreenImage` is always BGRA with opaque alpha. The L4 to grey scale factor is 17.

## Discovery

- `UsbProbe.DriverMayBeMissing` is true only on Windows builds before 10.0.19041 (Windows 10 2004), which lack the in-box CDC-NCM driver (spec: INFERRED). Detecting an unbound USB device (VID 0x37C1, PID 0x6213) would need SetupAPI or WMI and is not done in v1.
- Adapter check: any adapter whose status is `Up` or `Unknown` with a unicast address in 10.0.4.0/24.
- The HTTP part of the probe sends no token (USB never needs one, and a stale token would cause 403).
- `/api/name` is read best effort during identification; failure does not fail the probe.
- mDNS uses the Zeroconf package (MIT, 3.7.16) through `IMdnsResolver`, polling every 10 s with a 3 s scan, and reports a device lost after 3 scans without an answer. On Windows the firewall may prompt for UDP 5353 on first use.
- An mDNS instance that answers on both a 10.0.4.x and a LAN address is reported as two `MdnsDeviceInfo` records, one per transport.
- `ConnectionManager` groups endpoints by serial number, or by factory USB MAC when a serial is not known (the mDNS instance name carries the MAC, and `/api/status/device` reports `usb_mac`). Two endpoints with different serials are never merged, even with the same MAC.
- Preferred endpoint order: USB, then identified LAN, then most recently seen.
- `EndpointValidator` rejects `https://` (the bar has no TLS), paths, queries, user info, multicast, broadcast and unspecified addresses. IPv6 zone ids are not supported.

## HTTP helpers

- Rate limit: requests are spaced at 1 / rate (default 500 ms) per scheme, host and port, in arrival order. This is stricter than a token bucket with burst.
- 508 responses are retried (default 2 times, 1 s apart) for GET and HEAD without a body only. 429 is not handled because the firmware never sends it.
- `NetworkDeviceTransport` adds `X-API-Token` only for `TransportKind.Lan`, never for USB, and disables `Expect: 100-continue`.
