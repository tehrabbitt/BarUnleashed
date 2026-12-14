# 01. Transports and discovery

Scope: how a Windows PC can reach a BUSY Bar, with exact parameters, the firmware files that implement each link, the client library files that use it, and a .NET feasibility verdict.

Conventions: paths starting with `repo/` are in the firmware tree `the busybar-firmware repository`, `kmp/` is `the busylib-kmp repository`, `ts/` is `busylib-ts`, `py/` is `busylib-py`. "INFERRED" marks a conclusion that is not stated literally in a source file.

Firmware revision analysed: git 8c8b00d5 (2026-12-11), HTTP API version 29.1.0 (`repo/applications/services/web_server/http_api/http_api.h:6`). This is the head of the public repository, not necessarily what is installed on the owner's device. See "Versioning" in 02-http-api.md.

## Summary table

| Transport | What travels over it | Auth | Windows .NET feasibility | Recommended for v1 |
|---|---|---|---|---|
| USB (CDC-NCM virtual Ethernet) | Plain HTTP on port 80, WebSocket state stream, telnet CLI on port 23 | None needed on USB | High: `HttpClient` and `ClientWebSocket` to `http://10.0.4.20` | Yes, primary |
| Wi-Fi LAN | Same HTTP and WebSocket server | Off by default. Owner must enable "HTTP API access" (open or key). Key or minted token in `X-API-Token` | High: same code, discovery by mDNS | Yes, secondary |
| BLE | Raw HTTP/1.1 bytes tunnelled over a Nordic UART style GATT service, plus a protobuf state stream over an HM-10 style GATT service | BLE bonding (Just Works), single bonded central | Medium: WinRT GATT works, but needs pairing, MTU handling, a hand-written HTTP framer | No, later |
| Cloud relay | HTTPS proxy to the device HTTP API (device side is MQTT), cloud WebSocket for state | BUSY account bearer token | Technically easy (HTTPS) but needs a vendor account and vendor token | No, out of scope for a local-only client |

## 1. USB

### 1.1 Device side facts (verified)

- USB device descriptor: VID 0x37C1, PID 0x6213, manufacturer "Flipper FZCO", product "BUSY Bar USB Ethernet" (`repo/applications/services/usb_network/usb_descriptors.c:83`, `:84`, `:167`, `:168`).
- Function: a single CDC-NCM network interface (interface association, CDC control with NCM functional descriptor, CDC data with two alternate settings). See the descriptor macro at `repo/applications/services/usb_network/usb_descriptors.c:22-40`. There is no RNDIS and no CDC-ECM function, despite a stale comment "CDC-ECM Descriptor Template" at line 19.
- Microsoft OS 2.0 descriptor with compatible ID `WINNCM` on the NCM function (`usb_descriptors.c:287`). This is what lets Windows bind its in-box NCM host driver without an INF file. A BOS descriptor and a WebUSB landing page `http://busybar.local` are also present (`usb_descriptors.c:316-336`).
- The device runs a DHCP server on the USB interface: domain `usb`, at most 3 leases, no router option, no DNS option (`repo/applications/services/usb_network/usb_network.c:77-86`). Leases start at device address + 1 (`repo/lib/network/dhserver/dhserver.c:333`).
- Default device address 10.0.4.20, netmask 255.255.255.0, gateway 0.0.0.0 (`repo/applications/services/usb_network/settings/usb_network_settings_interface_v1.c:78`, and the two following defaults). The address is stored in a settings file, so a device could in theory be reconfigured, but no HTTP endpoint changes it.
- Host therefore receives 10.0.4.21, .22 or .23. The firmware itself prints "http://10.0.4.20" on its screens (`repo/applications/main/apps_menu/scenes/apps_menu_scene_empty.c:23`).
- The interface MAC used by the device network stack is the factory USB MAC with the lowest bit of the last byte flipped (`usb_network.c:111-115`). The factory USB MAC is what `/api/status/device` reports as `usb_mac` and what the mDNS instance name is built from.

### 1.2 Services reachable over USB

| Port | Service | Source |
|---|---|---|
| TCP 80 | HTTP API under `/api`, static web UI under `/`, WebSocket `/api/status/ws` | `repo/applications/services/web_server/web_server.c:25-45`, listen call `mg_http_listen(... "http://0.0.0.0" ...)` in `web_srv_start` |
| TCP 23 | Text CLI ("telnet"). A connection arriving on the Wi-Fi interface is rejected unless a developer system setting (`sysctl_get_cli_wifi_enabled`) allows it | `repo/applications/services/cli_socket/cli_socket.c:11`, `:15-23`, `:26-39` |
| UDP 5353 | mDNS responder: host `busybar.local`, service `_http._tcp` | `repo/applications/services/discovery/discovery.c` |
| UDP 67 | DHCP server | `usb_network.c:82` |

The CLI on port 23 is a developer shell. The Python library drives it for USB-only commands (`py/src/busylib/client/usb.py:121-150`). A Windows client does not need it. Treat it as out of scope, and never expose it.

### 1.3 Authentication over USB

A request whose TCP connection terminates on the USB interface is granted without any credential (`repo/applications/services/web_server/http_api/api_root.c:415`, `:459-462`). One trap: if a client does send an `X-API-Token` header over USB, the token is checked, and a wrong value produces 403 (`api_root.c:444-465`). Rule for the port: do not send `X-API-Token` on USB.

### 1.4 How the vendor library uses USB

The vendor library calls this transport "LAN". It is USB only:

- Fixed host and port: `BB_HOST = "10.0.4.20"`, `BB_PORT = 80` (`kmp/components/bridge/lanmonitor/api/src/commonMain/kotlin/net/flipper/bridge/lanmonitor/api/LanMonitorApi.kt:6-7`).
- Presence detection on desktop: a TCP connect probe to 10.0.4.20:80 every 2 s with a 2 s connect timeout (`kmp/components/bridge/lanmonitor/impl/src/jvmMain/kotlin/net/flipper/bridge/lanmonitor/impl/platform/LanAvailableDesktopListener.kt`, `TcpSocketLanReachabilityProbe.kt:34`).
- Identification: `GET http://10.0.4.20:80/api/status/device`, field `serial_number` is the hardware id (`kmp/components/bridge/lanmonitor/impl/src/commonMain/kotlin/net/flipper/bridge/lanmonitor/impl/utils/DeviceMetaInfoRequesterImpl.kt:25-36`). A known serial switches the active device, an unknown one creates a device named "BUSY Bar via LAN" (`LanMonitorApiImpl.kt:92-115`).
- HTTP engine: every request URL host is rewritten to 10.0.4.20 (`kmp/components/bridge/transport/tcp/lan/impl/src/commonMain/kotlin/net/flipper/bridge/connection/transport/tcp/lan/impl/engine/BUSYBarHttpEngine.kt:34`).
- State stream: WebSocket `/api/status/ws`, first frame text `{"enable":true}` (`.../lan/impl/streaming/FLanStreamingApiImpl.kt:49-53`).
- The TypeScript and Python libraries default to the same address (`ts/src/Global/constants.ts`, `py/src/busylib/usb.py:39`).

### 1.5 Windows feasibility

- Driver: Windows 11 ships `UsbNcm.sys` and binds it by the `WINNCM` compatible ID. INFERRED from platform knowledge, not from the sources: Windows 10 version 2004 and later also has this driver, older Windows 10 builds do not and would show an unknown device. The app must detect "no 10.0.4.x adapter" and show a driver hint instead of failing silently.
- The adapter appears as an Ethernet NIC named after the product string, gets 10.0.4.21 by DHCP, has no gateway and no DNS. Windows classifies it as an unidentified (public) network. Outbound TCP to 10.0.4.20 is not blocked by the default firewall profile.
- .NET: `HttpClient` (set `Expect100Continue = false`, see uploads in 02-http-api.md) and `ClientWebSocket` work unchanged. No administrator rights are needed.
- Detection recipe for the port: (1) enumerate `NetworkInterface.GetAllNetworkInterfaces()` for an operational adapter with a unicast address in 10.0.4.0/24, (2) TCP connect to 10.0.4.20:80 with a 2 s timeout, (3) `GET /api/version` then `GET /api/status/device`. Poll every 2 s, like the vendor library, or subscribe to `NetworkChange.NetworkAddressChanged` and probe on change.
- Only one bar can be attached by USB at a time from the client's point of view, because every bar uses the same address 10.0.4.20. INFERRED: two bars on one PC would conflict. The vendor library has the same limit.

## 2. Wi-Fi LAN

### 2.1 Discovery (verified)

The only discovery mechanism in the firmware is mDNS with DNS-SD. There is no SSDP, no UDP broadcast beacon, and no custom service type.

- Service type: `_http._tcp`, port 80 (`repo/applications/services/web_server/web_server.c:585-590`).
- Service instance name: `busybar-` followed by the 6 bytes of the factory USB MAC as 12 lowercase hex digits, for example `busybar-0cfa22212a31` (`web_server.c:578-583`).
- TXT records: `path=/` and `name=<device name>` (`web_server.c:554-570`).
- Host name: the device name reduced to lowercase ASCII letters and digits, default name "BUSY Bar" gives `busybar.local` (`repo/applications/services/discovery/discovery.c:122-148`, default name at `repo/applications/services/device_name/device_name_common.h:10`). On a name conflict the firmware appends `-` plus the interface MAC in uppercase hex (`discovery.c:110-120`, `:361-368`).
- The responder is bound to both the USB and the Wi-Fi interface (`discovery.c:342`, `:352`).
- Because `_http._tcp` is generic, a client must filter on the instance name prefix `busybar-`. The Python library does exactly this and classifies an address in 10.0.4.x as USB and anything else as Wi-Fi (`py/src/busylib/devices.py:20-25`, `:107-140`).

The vendor Kotlin library has no Wi-Fi LAN discovery and no Wi-Fi LAN transport at all. Its transports are BLE, USB ("LAN"), cloud and mock (`kmp/components/bridge/transport/`). The iOS Info.plist has no `NSLocalNetworkUsageDescription` and no `NSBonjourServices` key (`BUSY.app/Info.plist`, full key list in an internal note), so INFERRED: the iOS app never talks to the bar over the local network. Direct Wi-Fi LAN control is a capability the firmware offers and the official app does not use.

### 2.2 Authentication over Wi-Fi

Decision logic, `repo/applications/services/web_server/http_api/api_root.c:370-469`:

1. `GET /api/version`, `GET /api/access`, `GET /api/transport` are always allowed (`api_root.c:144-148`).
2. Loopback (127.0.0.1) is always allowed (`:406-413`).
3. USB interface without a token is allowed (`:459-462`).
4. Otherwise the access mode decides (`:417-426`):
   - `disabled` (factory default, `:855-869`): every other request gets 403 `{"error":"Forbidden"}`.
   - `enabled`: every request is allowed with no credential at all.
   - `key`: the request must carry `X-API-Token: <value>` where the value is either the access key (4 to 32 alphanumeric characters from API 29 on, digits only and 4 to 10 on older firmware, `:129-130`, `:233-245`) or a minted 32 character API token (`:446-457`).
5. WebSocket upgrades carry the same value as query parameter `x-api-token` because browsers cannot set headers on WebSocket (`:430-432`).

Consequences for the Windows client:

- First contact over Wi-Fi: `GET /api/access`. If `mode` is `disabled`, explain to the user that access must be enabled by plugging in USB once and calling `POST /api/access?mode=key&key=...` (the on-device web UI does exactly this in its Network tab, `repo/assets/frontend/components/Tab/Network/CardHttpApi.vue:44-181`). The access mode is read and written only in `api_root.c`; a search of `repo/applications/settings` and `repo/applications/main` found no on-device menu for it, so USB (or BLE, or the cloud proxy) is the only way to turn Wi-Fi access on.
- Best practice for a paired client: over USB mint a token with `POST /api/access/tokens {"name":"<PC name>"}`, store it with Windows DPAPI, and use it over Wi-Fi. Minting needs mode `key` or `enabled` to be useful over Wi-Fi, because in mode `disabled` even valid tokens are rejected (`:417-421`).
- Traffic is plain HTTP. The key or token crosses the LAN in clear text. See docs/SECURITY-ANALYSIS.md.

### 2.3 Windows feasibility

- mDNS browse: use a managed library (for example the MIT licensed `Zeroconf` or `Makaretu.Dns.Multicast` NuGet packages) or the Win32 `DnsServiceBrowse` API. Windows Defender Firewall asks for inbound UDP 5353 permission on first use for some libraries. Provide a manual "enter IP address or host name" fallback.
- After discovery the client is identical to USB.

## 3. BLE

BLE is off by default (`repo/applications/services/ble/settings/interface_v1.c:7`). It is enabled from the bar's settings or with `POST /api/ble/enable`.

### 3.1 Advertising and pairing (verified)

- Advertising payload when not bonded: flags 0x06, incomplete 16 bit service list with 0x308A, appearance 0x0880, manufacturer specific data with company id 0x0E29 and no payload (`repo/applications/services/ble/worker/device/ble_advertise.c:89-114`). The scan response carries the local name, which is the device name (`ble_advertise.c:188-200`, `repo/applications/services/ble/worker/ble_worker.h:92`).
- When a bond exists the bar advertises only to the bonded peer (filter policy "allow paired", `ble_advertise.c:240-250`) and uses a resolvable private address (`repo/applications/services/ble/worker/device/ble_security.c:20-23`). The vendor library treats presence of company id 0x0E29 as "pairing mode" (`kmp/components/bridge/transport/ble/impl/src/commonMain/kotlin/net/flipper/bridge/connection/transport/ble/impl/BleConstants.kt:11`).
- Pairing: SMP with IO capability 0x03 (NoInputNoOutput) and the MITM flag set (`repo/applications/services/ble/worker/device/ble_device.c:15-16`, `:322-344`). With that IO capability the result is Just Works pairing: no PIN, no passkey. INFERRED: the user confirms on the bar by putting it into pairing mode, there is no numeric comparison.
- Exactly one bond is kept. A second central is refused until the bond is removed (`repo/applications/services/ble/worker/event_processor/ble_event_handlers.h:157-162`). Removal: on the bar, or `DELETE /api/ble/pairing`.
- Maximum ATT MTU 240, so 237 bytes of attribute value (`repo/applications/services/ble/worker/device/ble_device.c:12`, `repo/applications/services/ble/ble.h:18`).

### 3.2 GATT layout (verified)

Service registration table: `repo/applications/services/ble/service/ble_service_config.c:7-14`.

| Service | UUID | Characteristic | UUID | Properties | Use |
|---|---|---|---|---|---|
| Generic Access | 0x1800 | Device Name | 0x2A00 | read | device name |
| Device Information | 0x180A | Serial Number | 0x2A25 | read | |
| | | Hardware Revision | 0x2A27 | read | |
| | | Software Revision | 0x2A26 | read | |
| Battery | 0x180F | Battery Level | 0x2A19 | read, notify | percent |
| | | Battery Status | 0x2BED | read, notify | |
| "Nordic UART" | 6E400001-B5A3-F393-E0A9-E50E24DCCA9E | RX | 6E400002-... | write | host to device: raw HTTP request bytes |
| | | TX | 6E400003-... | read, indicate | device to host: raw HTTP response bytes |
| | | Session counter | 6E400004-... | read, write | uint32 LE request counter, write 0 to reset |
| "HM-10 UART" | 0000FFE0-0000-1000-8000-00805F9B34FB | TX | 0000FFE1-... | read, notify | device to host: chunked protobuf state stream |
| | | RX | 0000FFE2-... | read, write | declared, no consumer found in firmware |

Sources: `repo/applications/services/ble/service/uart/ble_service_uart.c:9-130`, `repo/applications/services/ble/service/battery/ble_service_battery.c:9-33`, `repo/applications/services/ble/service/device_info/ble_service_device_info.c:86-117`.

Byte level framing of both channels is in 03-realtime-and-ble.md.

### 3.3 What travels over BLE

It is an HTTP-over-BLE tunnel plus a one-way state stream, not a provisioning-only link and not a protobuf RPC:

- The firmware opens a TCP connection to its own web server at 127.0.0.1:80 and copies bytes between that socket and the Nordic UART characteristics (`repo/applications/services/ble/http/ble_http_repeater.c:9`, `:79-83`, `:95-130`).
- Because the web server sees the request coming from 127.0.0.1, it is always authorised, whatever the Wi-Fi access mode is (`api_root.c:406-413`). The BLE bond is the only gate.
- Every endpoint is reachable, including the ones marked local-only (Wi-Fi provisioning, account link). WebSocket upgrade is not usable through the tunnel (the library disables it by capability: BLE transport does not list `BB_WEBSOCKET_SUPPORTED`). State arrives over the HM-10 channel instead (`repo/applications/services/ble/streaming/ble_streaming.c`).
- Throughput is low: 237 byte chunks, each device-to-host chunk is an ATT indication that must be confirmed. The state stream is limited to 1 message per 1 to 5 s and 1 screen frame per second (`ble_streaming.c:8-12`). A firmware upload over BLE is not offered by the vendor library (`BB_DOWNLOAD_UPDATE_SUPPORTED` is listed only for the USB transport, `kmp/.../lan/impl/FLanApiImpl.kt:43-49`).

### 3.4 Vendor library use of BLE

- UUID table: `kmp/components/bridge/transportconfigbuilder/impl/src/commonMain/kotlin/net/flipper/bridge/connection/configbuilder/impl/builders/BUSYBarBLEBuilderConfig.kt:12-66`.
- HTTP engine over the serial channel: `kmp/components/bridge/transport/ble/impl/src/commonMain/kotlin/net/flipper/bridge/connection/transport/ble/impl/FHttpBLEEngine.kt`.
- State stream reassembly: `.../ble/impl/streaming/BleStatusStreamingPacketParser.kt`.
- Mismatches between library and firmware (details in the hook comparison (not published)): the library maps a Manufacturer Name characteristic 0x2A29 and an "events indication" service AF569D00-716A-452D-BE64-66E465766C29 that the firmware tree does not register.

### 3.5 Windows feasibility

- API: `Windows.Devices.Bluetooth` and `Windows.Devices.Bluetooth.GenericAttributeProfile` (WinRT), usable from .NET 10 with a Windows target framework such as `net10.0-windows10.0.19041.0`. No administrator rights.
- Scan with `BluetoothLEAdvertisementWatcher`, filter on manufacturer company id 0x0E29 (3625) or service 0x308A.
- Pair with `DeviceInformationCustomPairing` and `DevicePairingKinds.ConfirmOnly`, protection level Encryption. Windows keeps the bond in the system, so the bar shows up in Settings as a paired device.
- Subscribe to TX with `GattClientCharacteristicConfigurationDescriptorValue.Indicate` and to FFE1 with `Notify`. Write RX with `GattWriteOption.WriteWithResponse`.
- Risks: Windows BLE stack reliability with indications at 237 bytes, MTU negotiation (use `GattSession.MaxPduSize`, chunk to `MaxPduSize - 3`), reconnect behaviour with resolvable private addresses, and the need for a hand-written HTTP/1.1 request serialiser and response parser. Portable deployment is fine, but BLE cannot be tested without hardware.
- Verdict: feasible, moderate effort, not needed for a PC that has a USB cable. Recommended as a later milestone.

## 4. Cloud relay

### 4.1 Device side (verified)

- The bar keeps an MQTT session to the vendor broker when Wi-Fi is up (`repo/applications/services/mqtt/`). Broker URL and certificate mode are readable and writable with `/api/account/backend`.
- HTTP proxy: the bar subscribes to topic `http-request`, replays each request against `http://127.0.0.1/api/...` and publishes the response to the MQTT 5 response topic with the correlation data (`repo/applications/services/mqtt/modules/mqtt_http_proxy.c:9-16`, `:76-100`). Because the replay comes from loopback it bypasses the access mode.
- A fixed blocklist stops the operations that the OpenAPI files mark `x-local-only` (`mqtt_http_proxy.c:25-62`): `POST update`, `DELETE account`, `POST account/link`, `PUT account/backend`, `POST wifi/connect`, `POST wifi/disconnect`, `GET wifi/networks`, `POST apps/stage`, `POST apps/install`.
- State stream over MQTT: `repo/applications/services/mqtt/modules/mqtt_streaming.c` (same protobuf messages).
- Timer snapshot and profiles are also published and received on MQTT topics `busy/snapshot`, `busy/profiles/busy`, `busy/profiles/custom` (`repo/applications/services/busy_timer/busy_timer.c:14-18`). This is how the phone app and the bar stay in sync through the cloud.
- Account link: `POST /api/account/link` returns a short code that the user types into the app (`repo/applications/services/web_server/http_api/api_account.c:157-204`).

### 4.2 Client side hosts (verified in open sources)

| Purpose | Host and path | Source |
|---|---|---|
| Device HTTP proxy used by the Kotlin library | `https://cloud.busy.app/device` + original path (so `/device/api/...`), header `Authorization: Bearer <device access token>` | `kmp/components/bridge/transport/tcp/cloud/impl/src/commonMain/kotlin/net/flipper/bridge/connection/transport/tcp/lan/impl/engine/BUSYCloudHttpEngine.kt:65-69`, default host `kmp/entrypoint/src/jvmMain/kotlin/net/flipper/busylib/BUSYLibDesktop.kt:57` |
| Device access token | `POST https://cloud.busy.app/api/v0/bars/{deviceId}/access-token` with the account bearer token | `kmp/components/cloud/rest/impl/src/commonMain/kotlin/net/flipper/bsb/cloud/rest/api/BusyCloudAccessTokenApiImpl.kt:42-46` |
| Bars list, link by PIN, unlink | `/api/v0/bars/list`, `/api/v0/bars/link`, `/api/v0/bars/{uuid}` | `.../BusyCloudBarsApiImpl.kt:49`, `:70`, `:87` |
| Cloud WebSocket for state of all bars | `wss://cloud.busy.app/api/v1/bars/ws`, first message is an authorization with a ticket from `/api/v0/auth/ticket` | `kmp/components/cloud/barsws/impl/src/commonMain/kotlin/net/flipper/bsb/cloud/barsws/api/utils/BSBWebSocket.kt:116`, `:131`, `.../BusyCloudWebSocketTicketApiImpl.kt:39` |
| Public developer proxy used by the TypeScript and Python libraries | `https://api.busy.app/busybar/...` with `Authorization: Bearer <API token>` | `ts/src/Global/constants.ts`, `ts/src/BusyBar/client/config.ts:15-16`, `py/src/busylib/cloud.py:14-22` |
| Firmware directory | `https://update.busy.app/busybar-firmware/directory.json` (no auth) | `kmp/components/cloud/rest/impl/src/commonMain/kotlin/net/flipper/bsb/cloud/rest/api/BusyFirmwareDirectoryApiImpl.kt:33`, `repo/applications/system/updater/settings/interface_v2.h:10` |

The Kotlin library and the two scripting libraries use different hosts and path prefixes for the same idea (`cloud.busy.app/device` versus `api.busy.app/busybar`). Both are recorded as a client disagreement in the hook comparison (not published). How the account bearer token itself is obtained (login by email code, password, passkey, Apple, Google) is inside the encrypted app binary and is not documented in the open sources. It cannot be determined from the material on disk.

### 4.3 Windows feasibility and recommendation

Technically trivial (HTTPS and WSS), but it requires a BUSY account, vendor issued tokens and reliance on a vendor service with unpublished terms. A local-only Windows client should leave the cloud relay out. An optional later feature that is clean: let the user paste an API token created in the vendor app ("API tokens" screen, strings `api_tokens_*`) and talk to `https://api.busy.app/busybar`.

## 5. What a local-only client loses without the cloud

- Remote control when the bar is not on the same LAN or cable.
- Sync of timer state with the phone app while the PC is away (the bar itself still syncs with the phone through the cloud; the PC simply reads the bar).
- Calendar and other account integrations (they run in the vendor cloud and draw on the bar through the proxy).
- Nothing else. Firmware update, Wi-Fi provisioning, Matter pairing, drawing, apps and timer control all work locally.

## 6. Checklist for the transport layer of the port

1. One `IBusyBarTransport` abstraction with: base URI, optional token, capability flags (`WebSocket`, `LocalUpload`, `IsUsb`).
2. USB probe loop (2 s), mDNS browser, manual address entry.
3. First call on any transport: `GET /api/version`. Second: `GET /api/access` (Wi-Fi only) or `GET /api/status/device`.
4. Identify a device by `serial_number`, never by IP or name, so the same bar seen over USB and Wi-Fi is one device.
5. Do not send `X-API-Token` on USB. Send it on Wi-Fi only when `GET /api/access` says `key`.
6. Keep request rate low: the vendor library limits itself to 2 requests per second per device (`kmp/components/bridge/feature/rpc/impl/src/commonMain/kotlin/net/flipper/bridge/connection/feature/rpc/impl/util/HttpClientFactory.kt`, constant `MAX_RPS = 2`), and the firmware answers 508 `{"error":"Resource Limit Reached"}` when its network buffers are over 85 % used (`repo/applications/services/web_server/web_server.c:260-263`, `repo/lib/netstat/netstat.c:7`). Use the WebSocket for live state instead of polling.
