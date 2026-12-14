# 03. Real time state, screen streaming and BLE

One binary message format, a protobuf `BSB_State.State`, carries live state, screen frames and input events on every transport: WebSocket (USB and Wi-Fi), BLE and the cloud (`the busybar-protobuf repository/README.md`). This document specifies that message, the WebSocket endpoint, and the two BLE channels at byte level.

Citation prefixes: `repo/` firmware, `proto/` = `the busybar-protobuf repository`, `sp/` = `repo/applications/services/state_publisher`, `ble/` = `repo/applications/services/ble`, `kmp/`, `ts/` as before.

## 1. The state message

### 1.1 Schema (proto3, MIT licensed, `proto/`)

The .NET port should generate C# classes from these files with `Grpc.Tools` or `protoc` (add a `csharp_namespace` option in a local copy or use the default namespaces derived from the package names). The `.options` files are nanopb size hints for the firmware and are not needed by a client, but they give useful upper bounds.

`proto/state.proto`:

```
message State {
  fixed64 timestamp = 1;              // Unix milliseconds, device clock
  repeated StateUpdate updates = 2;   // zero or more
  optional BSB_Error.Error error = 3; // only on fatal conditions
}
message StateUpdate {
  oneof state {
    BSB_State.DeviceName        device_name       = 1;
    BSB_State.Power             power             = 2;
    BSB_State.Brightness        brightness        = 3;
    BSB_State.AudioVolume       audio_volume      = 4;
    BSB_State.Wifi              wifi              = 5;
    BSB_Update.UpdateState      update_state      = 6;
    BSB_Update.CheckState       update_check      = 7;
    BSB_State.Timezone          timezone          = 8;
    BSB_State.Matter            matter            = 9;
    BSB_Frame.Frame             frame             = 10;
    BSB_Input.InputEvent        input             = 11;
    BSB_Timer.Timer             timer             = 12;
    BSB_State.Ble.Ble           ble               = 13;
    BSB_Update.AutoUpdateState  auto_update_state = 14;
    BSB_Timer.Profiles          timer_profiles    = 15;
    BSB_State.Apps.State        apps_state        = 16;
    BSB_State.Apps.Event        apps_event        = 17;
  }
}
```

Sub-messages (field numbers in brackets):

| Message | Fields | File |
|---|---|---|
| `BSB_State.DeviceName` | `name` [1] string, max 63 | `proto/state/device_name.proto` |
| `BSB_State.Power` | oneof: `unknown` [1] empty, `known` [2] = `PowerState{battery_status [1] enum DISCHARGING=0, CHARGING=1, CHARGED=2; battery_charge_percent [2]; battery_voltage_mv [3]; battery_current_ma [4] sint32; usb_voltage_mv [5]}` | `proto/state/power.proto` |
| `BSB_State.Brightness` | oneof `automatic` [1] empty, `manual` [2] `{brightness [1]}`; `actual_brightness` [3] | `proto/state/brightness.proto` |
| `BSB_State.AudioVolume` | `volume` [1] 0..100 | `proto/state/audio.proto` |
| `BSB_State.Wifi` | oneof `unknown` [1], `inactive` [2], `active` [3] = `{status [1] enum CONNECTED=0, CONNECTING=1, DISCONNECTING=2, RECONNECTING=3; ssid [2]; bssid [3]; channel [4]; rssi [5] sint32; security [6] enum UNKNOWN=0, OPEN, WPA, WPA2, WEP, WPA_WPA2, WPA3, WPA2_WPA3}`; `ip_addresses` [4] repeated (max 4) `{protocol [1] IPV4=0, IPV6=1; method [2] DHCP=0, STATIC=1; address [3]; gateway [4]; netmask [5]}` | `proto/state/wifi.proto` |
| `BSB_Update.UpdateState` | `event` [1], `action` [2], `status` [3] (enums below) | `proto/state/update.proto` |
| `BSB_Update.CheckState` | `event` [3] enum START=0, STOP=1, NONE=2; oneof `available` [1] `{version [1]}`, `unavailable` [2] `{reason [1] enum NOT_AVAILABLE=0, FAILURE=1, IDLE=2}` | same |
| `BSB_Update.AutoUpdateState` | `enabled` [1] bool; `interval` [2] `{start [1], end [2]}` minutes since midnight | same |
| `BSB_State.Timezone` | `name` [1]; `offset` [2] sint32 minutes from UTC; `abbr` [3] | `proto/state/timezone.proto` |
| `BSB_State.Matter` | `fabric_count` [1]; `state` [2] `{status [1] enum NEVER_STARTED=0, STARTED, COMPLETED_SUCCESSFULLY, FAILED; timestamp [2] fixed64}` | `proto/state/matter.proto` |
| `BSB_Frame.Frame` | `screen` [1] FRONT=0, BACK=1; `width` [2]; `height` [3]; `encoding` [4] PLAIN=0, RUN_LENGTH=1, DEFLATE=2, DEFLATE_RUN_LENGTH=3; `pixel_format` [5] RGB888=0, L8=1, L4=2; `data` [6] bytes (max 16384) | `proto/frame.proto`, `proto/frame.options` |
| `BSB_Input.InputEvent` | oneof `button_event` [1] `{button [1] OK=0, BACK=1, START=2; action [2] PRESS=0, RELEASE=1}`, `switch_event` [2] `{position [1] BUSY=0, CUSTOM=1, OFF=2, APPS=3, SETTINGS=4}`, `encoder_event` [3] `{delta [1] sint32}` | `proto/input.proto` |
| `BSB_Timer.Timer` | `json` [1] = `BSB_Util.Json{compression [1] PLAIN=0, GZIP=1; data [2] bytes}` | `proto/timer.proto`, `proto/util/json.proto` |
| `BSB_Timer.Profiles` | `profiles` [1] repeated `{name [1] string max 15; json [2] Json}` | `proto/timer.proto` |
| `BSB_State.Ble.Ble` | `status` [1] enum RESET=0, INITIALIZATION, READY, ADVERTISING, CONNECTABLE, CONNECTED, ERROR; `remote_address` [2] optional | `proto/state/ble.proto` |
| `BSB_State.Apps.State` | oneof `queue_operation_detail` [1] `{item_id [1]; step [2] string max 32; progress [3] optional 0..100}` | `proto/state/apps.proto` |
| `BSB_State.Apps.Event` | oneof `queue_operation_result` [1] `{item_id [1]; error [2] enum QUEUE_ERROR_NONE=0 .. QUEUE_ERROR_INTERNAL=12}` | same |
| `BSB_Error.Error` | `cause` [1] enum RESOURCE_LIMIT=0; `severity` [2] enum FATAL=0, ERROR=1, WARNING=2 | `proto/error.proto` |

Update enums (`proto/state/update.proto`): `UpdateEvent` SESSION_START=0, SESSION_STOP, ACTION_BEGIN, ACTION_DONE, DETAIL_CHANGE, ACTION_PROGRESS, EVENT_NONE=6. `UpdateAction` DOWNLOAD=0, SHA_VERIFICATION, UNPACK, INSTALLATION_PREPARE, INSTALLATION_APPLY, ACTION_NONE=5. `UpdateStatus` OK=0, BATTERY_LOW, BUSY, DOWNLOAD_FAILURE, DOWNLOAD_ABORT, SHA_MISMATCH, UNPACK_CREATE_STAGING_DIRECTORY_FAILURE, UNPACK_ARCHIVE_OPEN_FAILURE, UNPACK_ARCHIVE_UNPACK_FAILURE, INSTALLATION_PREPARE_MANIFEST_NOT_FOUND, INSTALLATION_PREPARE_MANIFEST_INVALID, INSTALLATION_PREPARE_SESSION_CONFIG_SETUP_FAILURE, INSTALLATION_PREPARE_POINTER_SETUP_FAILURE, UNKNOWN_FAILURE=13. Note: the stream carries no download byte counters; those are only in `GET /api/update/status`.

### 1.2 Semantics (verified in `sp/state_publisher.c` and `sp/subscriptions.c`)

- One `State` message may carry several updates. Updates are of two kinds (`sp/state_publisher.c:261-273`):
  - State-like (everything except `input` and `apps_event`): only the latest value per kind is kept between sends. A slow client sees the newest value, never a backlog.
  - Sequential (`input`, `apps_event`): queued in order, up to 128 per transport, then the queue is dropped as a whole (`sp/state_publisher_i.h:40`, `sp/state_publisher.c:375-388`).
- Heartbeat: about once per second (991 ms) every transport is flushed, and a `State` with a timestamp and zero updates is sent if nothing changed (`sp/state_publisher.c:15`, `:291-327`, `:491-502`). A client can use "no message for 5 s" as a link-down signal. The Kotlin cloud path treats empty or all-zero payloads as keepalives (`kmp/components/bridge/transport/tcp/cloud/impl/src/commonMain/kotlin/net/flipper/bridge/connection/transport/tcp/lan/impl/metainfo/FCloudStreamingApi.kt:25-41`).
- `timer.json.data` is the UTF-8 text of the same `BusySnapshot` JSON document that `GET /api/busy/snapshot` returns. `timer_profiles` carries one entry per slot, `name` = `busy` or `custom`, with the `BusyProfile` JSON. The firmware always sets `compression = PLAIN` (`sp/subscriptions.c:275-281`). The Kotlin library ignores the compression field and decodes the bytes as text (`kmp/components/bridge/feature/events/impl/src/commonMain/kotlin/net/flipper/bridge/connection/feature/events/proto/protomapper/delegates/TimerProtobufMapper.kt`). The port should honour `GZIP` anyway in case a later firmware uses it.
- Input events mirror the physical controls: button press and release for OK, BACK, START; a switch event when the mode switch moves; an encoder event with delta +1 or -1 per detent (`sp/subscriptions.c:423-494`). Keys injected with `POST /api/input` produce the same events.
- Full snapshot (`{"send":"all"}` on WebSocket): brightness, power, audio volume, Matter, auto update, timer, timer profiles, BLE, device name, timezone, Wi-Fi and one front display frame (`sp/subscriptions.c:871-931`). It does not include update state or update check; read `GET /api/update/status` for those.

### 1.3 Screen frames

Only the front display is streamed (`sp/state_publisher.c:106-107`, the only streamer is `screen_streamer_front`). The back display is available only through `GET /api/screen?display=1`.

- `width` 72, `height` 16, `pixel_format` RGB888, 3 bytes per pixel in the order blue, green, red (`repo/applications/services/gui/gui_i.h:19`; conversion in `ts/src/Global/utils/frameData.ts`, function `bgrToRgba`). Rows top to bottom.
- A frame is sent only when its content changed since the last frame sent to that transport class, and not more often than the transport's frame interval: 100 ms on WebSocket, 1000 ms on BLE (`sp/screen_streamer.c:171-216`, `repo/applications/services/web_server/http_api/api_status_streaming.c:21`, `ble/streaming/ble_streaming.c:8`).
- `encoding` is `RUN_LENGTH` when run-length coding made the frame smaller, else `PLAIN` (`sp/screen_streamer.c:234-253`). The firmware never produces the two DEFLATE encodings; the TypeScript library implements them, so the port should too (zlib "deflate" via `System.IO.Compression.ZLibStream`).

Run-length format (`repo/lib/toolbox/rle_encode.c`, comment block at the top), block size B = 3 bytes for the front display:

```
stream  := { opcode block* }
opcode  := 1 byte
  bit 7 = 1: literal run.  n = opcode & 0x7F blocks follow verbatim (n * B bytes)
  bit 7 = 0: repeat run.   1 block follows (B bytes), repeated n = opcode & 0x7F times
n is 1..127. Decoded length must equal width * height * 3 = 3456.
```

Decoder pseudocode:

```
i = 0; out = []
while i < len(src):
    op = src[i]; i += 1; n = op & 0x7F
    if op & 0x80: out += src[i : i + n*B]; i += n*B
    else:         out += src[i : i + B] * n; i += B
```

Known disagreement: for an L4 back-display frame the firmware would use B = 2 (`sp/screen_streamer.c:234`) while the TypeScript decoder assumes B = 1 for L4 and L8 (`ts/src/StateStream/utils/frame.ts`, `processFrame`). No back frames are streamed today, so this is latent. If a `BACK` frame ever appears, use B = 2 for L4.

L4 pixel packing (for `/api/screen?display=1` and any future back frames): each byte holds two pixels, low nibble first. Grey level 0..15, scale by 17 for 8 bit (`repo/lib/toolbox/color.c:122-130`, `ts/src/Global/utils/frameData.ts`, `convertL4toRGBA`).

## 2. WebSocket endpoint

`GET /api/status/ws` with a WebSocket upgrade, handler `repo/applications/services/web_server/http_api/api_status_streaming.c`.

| Item | Value | Source |
|---|---|---|
| URL | `ws://<host>/api/status/ws` | `api_root.c:736-743` |
| Auth | same rules as HTTP; token as query `x-api-token=<value>`, optional `x-api-sem-ver=<v>` | `api_root.c:430-432`, `:479-485` |
| Max clients | 4 | `api_status_streaming.c:15` |
| Sub-protocol | none | |
| Server to client | binary frames, each exactly one serialized `BSB_State.State` | `api_status_streaming.c:203-216` |
| Client to server | text frames with JSON commands | `api_status_streaming.c:264-309` |
| Rate limit | at most 11 messages per 1000 ms; screen frames at most every 100 ms | `api_status_streaming.c:21`, `:29-32` |
| Keepalive | server sends a WebSocket PING every 10 s and closes the connection if no PONG arrives before the next tick | `api_status_streaming.c:22`, `:73-94`, `:223-229` |
| Back pressure | per client queue of 8 messages; the publisher is paused at 6 and resumed at 2 | `api_status_streaming.c:16-18`, `:96-115`, `:217-222` |

Client commands (JSON text frames):

| Command | Effect |
|---|---|
| `{"enable": true}` | Start receiving updates. Nothing is sent before this |
| `{"enable": false}` | Stop |
| `{"send": "all"}` | Send one complete snapshot now. Only valid while enabled |

Both keys may be combined in one object: `{"enable":true,"send":"all"}` is processed in that order (`api_status_streaming.c:288-300`). Invalid commands are logged and ignored, there is no error reply.

Rejection: if 4 clients are already connected (or the publisher service is not up yet), the upgrade still succeeds, then the server sends one binary `State` whose `error` is `{cause: RESOURCE_LIMIT, severity: FATAL}` and closes (`api_status_streaming.c:311-322`, `:348-355`). The OpenAPI text says "400 Exceed max clients count", which is not what the code does. The web UI shows a banner for this case (`repo/assets/frontend/components/DefaultLayout/StateStreamResourceLimitBanner.vue`). The port must surface it: "Too many live connections to this BUSY Bar. Close the web interface or another app."

.NET notes: `ClientWebSocket` answers PINGs automatically. Read with a buffer of at least 8 KiB and assemble until `EndOfMessage`. Leave `KeepAliveInterval` at its default or zero; the server does not need client pings. Reconnect with back-off (1 s, 2 s, 5 s). After reconnect send enable and send-all again.

How the vendor library uses it: sends only `{"enable":true}` and obtains initial values with ordinary GET calls (`kmp/components/bridge/transport/tcp/lan/impl/src/commonMain/kotlin/net/flipper/bridge/connection/transport/tcp/lan/impl/streaming/FLanStreamingApiImpl.kt:48-59`). The web UI and TypeScript library also send only the enable command (`ts/src/StateStream/worker/index.worker.ts:139`). `{"send":"all"}` is therefore a firmware capability that no official client uses.

## 3. BLE channel A: HTTP tunnel (Nordic UART service)

Service `6E400001-B5A3-F393-E0A9-E50E24DCCA9E` (`ble/service/uart/ble_service_uart.c:9-20`).

| Characteristic | UUID | Direction | Properties | Content |
|---|---|---|---|---|
| RX | `6E400002-...` | host to bar | write (with response) | bytes of an HTTP/1.1 request |
| TX | `6E400003-...` | bar to host | read, indicate | bytes of the HTTP/1.1 response |
| Session | `6E400004-...` | both | read, write | 4 byte little endian unsigned counter |

Device behaviour (`ble/http/ble_http_repeater.c`):

1. While BLE is enabled the bar holds one TCP connection to its own web server at 127.0.0.1:80 (`:9`, `:140-141`).
2. Every value written to RX is appended to that TCP stream as is (`:79-84`, `:95-98`). There is no framing, no length prefix and no header. Consecutive writes are concatenated.
3. Everything the web server sends back is cut into chunks of at most 237 bytes and sent as indications on TX, waiting for the indication confirmation of each chunk (4 s timeout, then the session is reset) (`:102-120`, `:11`).
4. When the web server closes the TCP connection, the bar reconnects to it and writes its request counter to the Session characteristic (`:68-77`, `:121-123`). The counter increases by one for each TCP connection that was opened after a completed one (`:60-66`).
5. Writing the 4 bytes `00 00 00 00` to Session resets the counter and drops the current TCP connection (`:41-58`, `:33-39`). Any non-zero value is ignored.

Client procedure (mirrors `kmp/components/bridge/transport/ble/impl/src/commonMain/kotlin/net/flipper/bridge/connection/transport/ble/impl/FHttpBLEEngine.kt`):

1. Serialise the request as text:
   ```
   <METHOD> <path>?<query> HTTP/1.1\r\n
   Host: <any>\r\n
   Connection: close\r\n          (mandatory: makes the bar end the response and bump the counter)
   Content-Type: ...\r\n          (when there is a body)
   Content-Length: <n>\r\n        (when there is a body)
   \r\n
   <body bytes>
   ```
   (`kmp/components/bridge/transport/common/impl/src/commonMain/kotlin/net/flipper/bridge/connection/transport/common/utils/HttpRequestRawKtx.kt`, `FHttpBLEEngine.kt:150-155`).
2. One request at a time. Hold a lock for the whole exchange (`FHttpBLEEngine.kt:55`, `:68`).
3. Before sending, compare the local request count with the device counter (read Session, the library polls it every 5 s, `.../ios/serial/FIOSResetSerialBleApiImpl.kt` and `BleConstants.kt`). If the local count is lower than the device count, write zero to Session, wait until a read returns zero, and set the local count to zero. Then increment the local count (`FHttpBLEEngine.kt:141-148`).
4. Write the request bytes to RX in chunks of at most (negotiated ATT MTU minus 3), never more than 237 bytes, each as a write with response (`kmp/components/bridge/transport/ble/api/src/commonMain/kotlin/net/flipper/bridge/connection/transport/ble/api/Constants.kt:5-8`, write acknowledgement timeout 10 s).
5. Collect TX indications into a byte buffer. Parse the status line and headers up to the blank line, read `Content-Length`, then wait for exactly that many body bytes. A response without `Content-Length` is an error (`FHttpBLEEngine.kt:172-178`).
6. Timeout 10 s per request (`FHttpBLEEngine.kt:46`). On timeout or on a parse error: reset the session (step 3 reset) and retry the request once (`:84-95`, `:164-168`). The Wi-Fi connect call is exempt from the timeout.

Authorisation: the web server sees 127.0.0.1 and grants everything (`repo/applications/services/web_server/http_api/api_root.c:406-413`). Do not send `X-API-Token`.

Limits: no WebSocket upgrade, no pipelining, practical body size limited by speed (roughly a few kB per second, INFERRED from 237 byte indications with per-chunk confirmation). Do not upload firmware or large assets this way.

## 4. BLE channel B: state stream (HM-10 style service)

Service `0000FFE0-0000-1000-8000-00805F9B34FB`, characteristic `0000FFE1-...` (read, notify). The bar starts streaming as soon as a central is connected (`ble/streaming/ble_streaming.c:290-298`); the client only needs to enable notifications.

Each notification is a fixed 237 byte record (`ble/streaming/ble_streaming.c:16-27`, `:65-92`):

```
offset 0  uint16 LE  num     index of this chunk, 0 based
offset 2  uint16 LE  count   total chunks of this message, >= 1
offset 4  uint16 LE  size    number of valid payload bytes in this chunk, 0..231
offset 6  byte[231]  data    payload, zero padded after `size`
```

Reassembly (as in `kmp/components/bridge/transport/ble/impl/src/commonMain/kotlin/net/flipper/bridge/connection/transport/ble/impl/streaming/BleStatusStreamingPacketParser.kt`):

- Start a message on a chunk with `num == 0`; remember `count`.
- Accept the next chunk only if `count` is unchanged and `num` is the expected next index; otherwise discard the partial message, and start again if this chunk has `num == 0`.
- Reject a chunk if it is shorter than 6 bytes, `count == 0`, `num >= count`, or `size` exceeds the bytes present.
- When `num == count - 1`, concatenate the `size` bytes of every chunk: the result is one serialized `BSB_State.State`.

Rates: one state message per period, period adapts between 1000 and 5000 ms in 500 ms steps depending on whether notifications get through (10 good sends shorten it, a failure lengthens it); screen frames at most one per second (`ble_streaming.c:8-14`, `:133-178`). A full 72 x 16 RGB frame is up to 3456 bytes, or 15 chunks.

Characteristic `0000FFE2-...` (read, write) is declared by the firmware and named as the "write" characteristic in the library configuration (`kmp/.../BUSYBarBLEBuilderConfig.kt:31-35`), but no firmware code consumes writes to it. Cannot be determined from the sources: any intended use.

## 5. Other GATT data

| What | Where | Notes |
|---|---|---|
| Battery level | service 0x180F, characteristic 0x2A19, read and notify | percent, 1 byte (standard) |
| Battery status | 0x180F / 0x2BED, read and notify | the library reads charging state from it (`kmp/components/bridge/feature/battery/impl/src/commonMain/kotlin/net/flipper/bridge/connection/feature/battery/impl/delegates/FGATTBatteryInfoDelegate.kt`) |
| Serial, hardware revision, software revision | 0x180A / 0x2A25, 0x2A27, 0x2A26, read | `ble/service/device_info/ble_service_device_info.c:86-117` |
| Device name | 0x1800 / 0x2A00 | |

Not present in the firmware although the library has entries for them: Manufacturer Name 0x2A29, and service `AF569D00-716A-452D-BE64-66E465766C29` with characteristic `AF569D01-...` ("events indication") (`kmp/.../BUSYBarBLEBuilderConfig.kt:15`, `:41-44`, `:61-64`; no match for these UUIDs anywhere under `repo/applications` or `repo/lib`).

## 6. Cloud stream (for completeness, out of scope)

The Kotlin library receives the same protobuf payloads through the vendor WebSocket `wss://cloud.busy.app/api/v1/bars/ws`, base64 encoded inside JSON events and keyed by device id (`kmp/components/cloud/barsws/impl/`, `FCloudStreamingApi.kt:29-43`). The TypeScript library has a "remote" stream mode that defaults to JSON instead of binary (`ts/src/StateStream/classes/RemoteStateStream.ts:27`).

## 7. Implementation checklist for the port

1. `StateStreamClient` with pluggable byte sources: WebSocket (v1), BLE reassembler (later).
2. Protobuf decode, then fan out typed events: `TimerChanged(json)`, `ProfilesChanged`, `FrameReceived(bitmap)`, `PowerChanged`, `WifiChanged`, `InputReceived`, and so on.
3. Frame decoder: PLAIN, RUN_LENGTH (block 3 for RGB888, 2 for L4, 1 for L8), DEFLATE variants; BGR to BGRA conversion (WPF and WinUI bitmaps are BGRA, so the data can be copied with an added alpha byte and no channel swap).
4. Liveness: expect at least one message every 2 s on WebSocket; treat 5 s of silence as disconnected.
5. Handle the fatal `RESOURCE_LIMIT` error message explicitly.
