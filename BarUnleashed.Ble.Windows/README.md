# BarUnleashed.Ble.Windows

WinRT implementation of the BarUnleashed.Ble abstractions. Target `net10.0-windows10.0.19041.0` (Windows 10 2004 or later), no admin rights, no package identity needed. All protocol logic is in the portable project; this assembly only adapts WinRT.

Unofficial. Not affiliated with, endorsed by, or supported by Flipper Devices or BUSY App.

## Public surface

| Member | Purpose |
|---|---|
| `WindowsBle.IsSupported` | True on Windows 10.0.19041 or later. Check before touching anything else |
| `WindowsBle.Platform` | `IBlePlatform`: adapter state, scanner, link factory, paired bars, pair, unpair |
| `WindowsBle.CreateScanner()` | `WinRtBleScanner`: `BluetoothLEAdvertisementWatcher`, active scanning, no filter (scan responses carry the name but not the company id; `BleDeviceTracker` filters) |
| `WindowsBle.CreateLink(ulong address)`, `CreateLink(PairedBar)` | `WinRtGattLink`. The `PairedBar` overload opens by Windows device id, which follows the bonded bar across resolvable private addresses |
| `WindowsBle.GetAdapterStateAsync()` | `Ready`, `NoAdapter`, `NoLowEnergy`, `RadioOff`, `AccessDenied`, `Unknown` |
| `WinRtGattLink` | `BluetoothLEDevice` + `GattSession` (`MaintainConnection = true`, `MaxPduSize`, `MaxPduSizeChanged`), uncached service and characteristic discovery, CCCD Notify or Indicate, `WriteValueWithResultAsync` with response, `ConnectionStatusChanged` to `LinkLost` |

## App wiring

```csharp
if (WindowsBle.IsSupported)
{
    var ble = WindowsBle.Platform;
    switch (await ble.GetAdapterStateAsync())
    {
        case BleAdapterState.Ready: break;
        case var s: ShowHint(BleErrorText.For(BlePlatformErrors.FromAdapterState(s))); return;
    }
    var link = ble.CreateLink(address);              // or WindowsBle.CreateLink(pairedBar)
    var connection = new BleConnection(link, new BleConnectionOptions { EventContext = ui });
    await connection.ConnectAsync(ct);
    var transport = new BleDeviceTransport(connection);
}
```

Pairing: `await ble.PairAsync(address, advertisedPairingMode)` uses `DeviceInformationCustomPairing` with `DevicePairingKinds.ConfirmOnly` and `DevicePairingProtectionLevel.Encryption`, accepting the request in code (the bar uses Just Works). Pass `DiscoveredBar.IsPairingMode` so a bar bonded to a phone reports `BondedToAnotherHost` instead of a generic rejection. `UnpairAsync` removes the Windows bond; the bar keeps its own bond until it is removed on the bar or with `DELETE /api/ble/pairing` (call that through the tunnel before unpairing if the user wants a clean state).

## Threading

WinRT events (`Received`, `ValueChanged`, `ConnectionStatusChanged`, `MaxPduSizeChanged`) arrive on thread pool threads. `ValueChanged` dispatch is serialised per link. `BluetoothLEDevice.FromIdAsync` may show a consent prompt on first use in some configurations; call `ConnectAsync` from the UI thread the first time if that happens (see NOTES.md).

Hardware checklist: HARDWARE-TEST.md.
