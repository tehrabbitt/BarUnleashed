# Implementation notes and assumptions (WinRT)

Compiles on Linux with `EnableWindowsTargeting`; never executed. Every item below needs confirmation on real hardware (HARDWARE-TEST.md).

## Design

- `ConnectAsync` only creates `BluetoothLEDevice` and `GattSession` and sets `MaintainConnection = true`; Windows connects on the first GATT operation (the uncached discovery). `IsConnected` is the link's own "open" flag. `LinkLost` is raised when `ConnectionStatus` turns `Disconnected` after it was seen `Connected`, to avoid a false loss before the first connection.
- Discovery calls `GetGattServicesForUuidAsync(uuid, Uncached)` for each service in `BleCharacteristics.All` and `GetCharacteristicsAsync(Uncached)`; missing optional services are skipped.
- `ValueChanged` handlers are attached at discovery; the CCCD is written when the first listener subscribes (`GattSubscriptionHub`) and set to None after the last leaves.
- `DisconnectAsync` disposes services, session and device. Microsoft documents that Windows disconnects a short time after the last reference is gone, not immediately.
- `MaxPduSize` falls back to 23 when the session is gone.
- Error mapping (`BlePlatformErrors`, unit tested): `GattCommunicationStatus` Unreachable, AccessDenied, ProtocolError (ATT 0x05, 0x08, 0x0F as NotPaired); HRESULTs E_ACCESSDENIED, RO_E_CLOSED, ERROR_DEVICE_NOT_CONNECTED, ERROR_NOT_FOUND, timeouts, ATT insufficient authentication or encryption; watcher `BluetoothError` values; `DevicePairingResultStatus` values.

## Assumptions, unverified

1. The bar negotiates ATT MTU 240 with Windows and `GattSession.MaxPduSize` reports 240, so writes and indications use 237 bytes and the 237 byte stream records fit.
2. Windows confirms each 237 byte indication fast enough that the firmware's 4 s confirmation timeout never fires.
3. `ValueChanged` events for one characteristic arrive in order. The link serialises dispatch but cannot reorder.
4. Just Works pairing through `ConfirmOnly` with `Encryption` succeeds and `PairingRequested` fires with `ConfirmOnly`. Whether the firmware requires pairing before GATT access at all (or only for some characteristics) is unknown; without a bond, writes may fail with ATT insufficient authentication (mapped to NotPaired).
5. Status returned when a bar already bonded to another central refuses pairing: guessed as ConnectionRejected, AuthenticationFailure or NotReadyToPair. The `advertisedPairingMode` hint turns these into BondedToAnotherHost.
6. A bonded bar advertises only to its bonded peer with a resolvable private address. Opening by device id (`CreateLink(PairedBar)`) is assumed to follow it; opening by the address seen while pairing may fail after the address rotates.
7. `ListPairedBarsAsync` keeps paired LE devices whose cached GATT database contains the tunnel service. A device that was paired but never connected may have no cache and would be missed.
8. Active scanning yields the scan response with the local name as a separate `Received` event; the tracker merges by address.
9. `BluetoothLEDevice.FromIdAsync` and `FromBluetoothAddressAsync` work from an unpackaged desktop app without the `bluetooth` capability declaration. Microsoft states the APIs work from Win32; consent prompts are possible on some systems.
10. Radio state via `BluetoothAdapter.GetRadioAsync()` works without `Radio.RequestAccessAsync`.
11. After `UnpairAsync`, Windows may keep the GATT cache; the next pairing uses uncached discovery anyway.
12. Reconnect after the bar reboots or after sleep and resume: relies on `ConnectionStatusChanged` firing. Not tested.

## Not implemented

- Battery level and status notifications (0x2A19, 0x2BED) are discovered but not exposed; the state stream and `/api/status/power` carry the same data.
- No use of FFE2 (no firmware consumer) or of the events service AF569D00 (absent in firmware).
- No extended advertisement or coded PHY handling.
