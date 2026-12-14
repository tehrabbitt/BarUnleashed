# Implementation notes and assumptions

Everything here is built from docs/protocol 03, docs/protocol 01 section 3, the firmware sources (`applications/services/ble`) and the busylib-kmp BLE transport. Nothing was run against a real bar.

## HTTP tunnel

- Request format follows the spec: request line, `Host` (authority of the request URI, or `busybar` for relative URIs), user headers, content headers, `Content-Length`, `Connection: close`, blank line, body. `Content-Length: 0` is added for POST, PUT and PATCH without body (kmp omits it; Mongoose accepts both). Removed headers: Host (rewritten), Connection, Keep-Alive, Transfer-Encoding, TE, Trailer, Upgrade, Expect, Proxy-*, Content-Length (recomputed), X-API-Token. `User-Agent` values are joined with a space, others with ", ". CR or LF in a header is rejected.
- Writes: chunks of `min(237, MaxPduSize - 3)`, recomputed per chunk so an MTU change mid request is honoured. Each write has its own 10 s acknowledgement timeout.
- Response framing: Content-Length (normal case), chunked (defensive, firmware is not known to send it), and close delimited. Close is detected by polling the Session counter: the firmware writes the counter only when its loopback connection closes, after all response bytes were indicated. The body is completed when the counter reaches the local count, after a 300 ms grace for in flight indications. INFERRED from `ble_http_repeater.c`; kmp rejects such responses instead.
- 1xx interim responses are skipped. HEAD, 204 and 304 have no body. Bytes after the end of a response mark the session dirty and force a reset before the next request.
- Session counter rules (local count L, device counter D, read before every request):
  - `D > L`: reset (spec and kmp).
  - `D < L`: the previous loopback connection may not be closed yet, and bytes written now could reach the closing connection. Wait up to 1 s polling every 100 ms; if it stays behind, reset. Not in the spec or kmp; added because the firmware's RX path writes into whatever connection is current (`ble_uart_rx_callback`), and the loopback fake showed lost requests without it. On a real bar the counter normally catches up within one or two connection intervals.
  - Reset: write `00 00 00 00`, poll until the counter reads 0 (5 s limit), wait 250 ms (`ResetSettleDelay`) so the bar can reopen its loopback connection, discard any buffered indications, set L to 0. The settle delay is a guess.
  - kmp polls the counter every 5 s and uses the cached value; this implementation reads it fresh before each request (one extra GATT read per request).
- Timeout: 10 s since the request was written or the last response bytes arrived (inactivity), not 10 s for the whole exchange as in kmp, so slow but steady responses (screen snapshot, 4.6 kB) are not cut off. One retry after reset, for every method by default (spec); `RetryNonIdempotent = false` restricts POST and PATCH retries to attempts that received no byte.
- Cancellation by the caller leaves the exchange unfinished on the bar; the next request resets first and any late bytes are dropped.
- `MaxRequestBytes` 1 MiB and `MaxResponseBytes` 4 MiB are arbitrary safety limits. `RecommendedMaxUploadBytes` (64 KiB) is a UI hint only.
- Request queue is strictly FIFO (custom lock, SemaphoreSlim is not fair).

## State stream

- Reassembly is the kmp algorithm: start on index 0, accept only the expected next index with the same count, drop the partial message otherwise, reject records shorter than 6 bytes, with count 0, index at or above count, or size above the bytes present.
- The firmware always sends 237 byte records. With an ATT MTU below 240 they cannot fit in one notification. Assumed: Windows delivers them truncated (or not at all), so every multi chunk message fails and is counted in `ChunksRejected`. `BleDeviceInfo.StateStreamMayBeTruncated` flags MTU below 240 for the UI. The firmware requests MTU 240 (`ble_device.c:12`), so this should not happen on Windows 10 2004 and later, which supports large MTUs. Unverified.
- The stream has no "send all" command and the firmware adds a BLE transport to the state publisher without an initial snapshot (`state_publisher_add_transport`). The snapshot primer fills that gap from HTTP. Primer specifics: timestamp is the PC clock, brightness `actual_brightness` is the manual level (0 for auto), power is always "known", Wi-Fi, BLE, Matter and update state are not primed (fetch them over HTTP if a page needs them before the first change arrives).
- Messages buffered between transport and client: 64, oldest dropped.
- `StateStreamClient` options for BLE: silence 15 s, connect wait 60 s (waits for `BleConnection` to reconnect), back-off 1, 2, 5 s.

## Connection

- `ConnectAsync`: link connect, uncached discovery of the services in `BleCharacteristics.All`, tunnel characteristics required (`ServiceMissing` otherwise), FFE1 optional (`HasStateStream`), DIS strings read best effort, then identification through the tunnel with Link's `HttpDeviceIdentifier` (GET /api/version, /api/status/device, /api/name). Overall limit 30 s.
- Reconnect after `LinkLost`: delays 1, 2, 5, 10, 30 s, then 30 s forever. Stops on AccessDenied, BondedToAnotherHost, NotPaired, ServiceMissing, NoAdapter, NotSupported (state `Failed`). A different serial on reconnect is treated as an error.
- Base address `http://ble-<12 hex digits>.invalid/`: the `.invalid` top level domain can never resolve, so a misrouted request fails instead of leaving the PC.

## Fake bar

- Holds one TCP connection to the target, increments its counter on open when previous equals current, writes the counter on close and reconnects, resets on a written zero by dropping the connection: the same rules as `ble_http_repeater.c`. If response bytes arrive while no central is subscribed it resets the session, like the firmware does after its 4 s indication timeout.
- Indications are dispatched synchronously (no confirmation delay); `ValueDelay` adds latency. Notifications are truncated to MTU - 3 by default.
- The forwarded state stream sends only `{"enable":true}` to the simulator, so like the real BLE stream it carries changes, heartbeats and frames but no initial snapshot. It does not emulate the BLE rate limiter (1 to 5 s per message, 1 frame per second).
- Kestrel closes idle keep-alive connections after about two minutes; each such close bumps the fake counter, which costs one extra reset on the next request. Harmless.

## Not verified without hardware

See BarUnleashed.Ble.Windows/NOTES.md and HARDWARE-TEST.md for the list.
