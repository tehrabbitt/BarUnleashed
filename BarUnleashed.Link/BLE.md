# BLE transport: v2 plan

Not implemented in v1. USB and LAN cover a PC with a cable or Wi-Fi. This note records what a BLE transport needs so it can be added behind the existing seam without touching the app.

## Seam

`IDeviceTransport` (in `Transport.cs`) is what the app consumes:

- `CreateHttpHandler()`: an `HttpMessageHandler`. A BLE implementation is a `BleHttpTunnelHandler : HttpMessageHandler` that serialises each request as HTTP/1.1 text and parses the response from GATT indications. Everything built on `HttpClient` keeps working.
- `CreateStateStream()`: an `IStateStreamTransport`. A BLE implementation subscribes to the state characteristic and returns each reassembled `State` message from `ReceiveAsync`. `SendTextAsync` is a no-op (the bar streams as soon as a central connects). `StateStreamClient` is reused unchanged, with `StateStreamOptions.TransportFactory` and a longer `SilenceTimeout` (BLE sends a state message every 1 to 5 s).
- Add `TransportKind.Ble` and rank it below USB and LAN in `ConnectionManager.Group`. Identify by the Device Information serial characteristic so the bar merges with its USB and LAN endpoints.

The BLE code would live in a separate Windows-only assembly (`net10.0-windows10.0.19041.0`, WinRT `Windows.Devices.Bluetooth`), so this library stays cross-platform.

## GATT layout

| Service | UUID | Characteristic | UUID | Properties | Use |
|---|---|---|---|---|---|
| Generic Access | 0x1800 | Device Name | 0x2A00 | read | device name |
| Device Information | 0x180A | Serial Number | 0x2A25 | read | identity |
| | | Hardware Revision | 0x2A27 | read | |
| | | Software Revision | 0x2A26 | read | |
| Battery | 0x180F | Battery Level | 0x2A19 | read, notify | percent |
| | | Battery Status | 0x2BED | read, notify | |
| HTTP tunnel | 6E400001-B5A3-F393-E0A9-E50E24DCCA9E | RX | 6E400002-B5A3-F393-E0A9-E50E24DCCA9E | write | request bytes, host to bar |
| | | TX | 6E400003-B5A3-F393-E0A9-E50E24DCCA9E | read, indicate | response bytes, bar to host |
| | | Session | 6E400004-B5A3-F393-E0A9-E50E24DCCA9E | read, write | uint32 LE request counter, write 0 to reset |
| State stream | 0000FFE0-0000-1000-8000-00805F9B34FB | TX | 0000FFE1-0000-1000-8000-00805F9B34FB | read, notify | chunked State messages |
| | | RX | 0000FFE2-0000-1000-8000-00805F9B34FB | read, write | no known consumer |

Advertising: company id 0x0E29 in manufacturer data and 16 bit service 0x308A while not bonded. Pairing is Just Works (NoInputNoOutput), one bond only. Max ATT MTU 240, so 237 byte values.

## HTTP tunnel framing

1. Serialise: request line, `Host:`, `Connection: close` (mandatory), `Content-Type` and `Content-Length` when there is a body, blank line, body. No `X-API-Token` (the bar sees the tunnel as loopback and authorises everything).
2. One request at a time under a lock.
3. Before each request compare the local request count with the Session counter. If the local count is lower, write `00 00 00 00` to Session, wait until it reads zero, reset the local count. Then increment the local count.
4. Write the request to RX in chunks of at most `MaxPduSize - 3` bytes, never more than 237, write with response.
5. Collect TX indications. Parse status line and headers up to the blank line, require `Content-Length`, read exactly that many body bytes.
6. 10 s timeout per request (not for Wi-Fi connect). On timeout or parse error reset the session and retry once.

No WebSocket and no large uploads over this channel.

## State stream framing

Each notification is a 237 byte record:

| Offset | Type | Field |
|---|---|---|
| 0 | uint16 LE | chunk index, 0 based |
| 2 | uint16 LE | chunk count, at least 1 |
| 4 | uint16 LE | valid payload bytes in this chunk, 0..231 |
| 6 | byte[231] | payload, zero padded |

Reassembly: start on index 0 and remember the count; accept the next chunk only with the same count and the expected index, else drop the partial message (and restart if the chunk has index 0). Reject chunks shorter than 6 bytes, with count 0, with index at or above count, or with a size larger than the bytes present. On the last chunk concatenate the valid bytes: that is one serialized `State`, decoded by `StateMessageDecoder`.

Frames arrive at most once per second, state every 1 to 5 s.

## Windows notes

`BluetoothLEAdvertisementWatcher` filtered on company id 3625, pair with `DeviceInformationCustomPairing` and `DevicePairingKinds.ConfirmOnly`, subscribe TX with Indicate and FFE1 with Notify. Risks: indication reliability at 237 bytes, resolvable private addresses on reconnect, no hardware in CI.
