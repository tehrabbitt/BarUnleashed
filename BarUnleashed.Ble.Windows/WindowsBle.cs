// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.Versioning;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace BarUnleashed.Ble.Windows;

/// <summary>Single entry point for the app: WindowsBle.IsSupported, then WindowsBle.Platform (or the static helpers).</summary>
public static class WindowsBle
{
    public static bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041);

    [SupportedOSPlatform("windows10.0.19041.0")]
    public static IBlePlatform Platform { get; } = new WindowsBlePlatform();

    [SupportedOSPlatform("windows10.0.19041.0")]
    public static IBleScanner CreateScanner() => new WinRtBleScanner();

    [SupportedOSPlatform("windows10.0.19041.0")]
    public static IGattLink CreateLink(ulong address) => new WinRtGattLink(address);

    [SupportedOSPlatform("windows10.0.19041.0")]
    public static IGattLink CreateLink(PairedBar bar) => new WinRtGattLink(bar.PlatformId, bar.Address);

    [SupportedOSPlatform("windows10.0.19041.0")]
    public static Task<BleAdapterState> GetAdapterStateAsync(CancellationToken cancellationToken = default) => Platform.GetAdapterStateAsync(cancellationToken);
}

[SupportedOSPlatform("windows10.0.19041.0")]
internal sealed class WindowsBlePlatform : IBlePlatform
{
    public bool IsSupported => WindowsBle.IsSupported;

    public async Task<BleAdapterState> GetAdapterStateAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var adapter = await BluetoothAdapter.GetDefaultAsync().AsTask(cancellationToken).ConfigureAwait(false);
            if (adapter is null) return BleAdapterState.NoAdapter;
            if (!adapter.IsLowEnergySupported || !adapter.IsCentralRoleSupported) return BleAdapterState.NoLowEnergy;
            var radio = await adapter.GetRadioAsync().AsTask(cancellationToken).ConfigureAwait(false);
            if (radio is null) return BleAdapterState.Unknown;
            return radio.State switch
            {
                RadioState.On => BleAdapterState.Ready,
                RadioState.Off or RadioState.Disabled => BleAdapterState.RadioOff,
                _ => BleAdapterState.Unknown,
            };
        }
        catch (UnauthorizedAccessException)
        {
            return BleAdapterState.AccessDenied;
        }
        catch (Exception ex) when (WinRtInterop.IsWinRtFailure(ex))
        {
            return ex.HResult == BlePlatformErrors.EAccessDenied ? BleAdapterState.AccessDenied : BleAdapterState.Unknown;
        }
    }

    public IBleScanner CreateScanner() => new WinRtBleScanner();

    public IGattLink CreateLink(ulong address) => new WinRtGattLink(address);

    public async Task<IReadOnlyList<PairedBar>> ListPairedBarsAsync(CancellationToken cancellationToken = default)
    {
        var result = new List<PairedBar>();
        try
        {
            var selector = BluetoothLEDevice.GetDeviceSelectorFromPairingState(true);
            var infos = await DeviceInformation.FindAllAsync(selector).AsTask(cancellationToken).ConfigureAwait(false);
            foreach (var info in infos)
            {
                using var device = await BluetoothLEDevice.FromIdAsync(info.Id).AsTask(cancellationToken).ConfigureAwait(false);
                if (device is null) continue;
                var services = await device.GetGattServicesForUuidAsync(BleUuids.TunnelService, BluetoothCacheMode.Cached).AsTask(cancellationToken).ConfigureAwait(false);
                var hasTunnel = services.Status == global::Windows.Devices.Bluetooth.GenericAttributeProfile.GattCommunicationStatus.Success && services.Services.Count > 0;
                foreach (var s in services.Services) s.Dispose();
                if (!hasTunnel) continue;
                result.Add(new PairedBar(info.Id, device.BluetoothAddress, string.IsNullOrEmpty(device.Name) ? info.Name : device.Name, true));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException && WinRtInterop.IsWinRtFailure(ex))
        {
            throw WinRtInterop.Map(ex, "Listing paired devices");
        }
        return result;
    }

    public async Task PairAsync(ulong address, bool? advertisedPairingMode = null, CancellationToken cancellationToken = default)
    {
        BluetoothLEDevice? device = null;
        try
        {
            device = await BluetoothLEDevice.FromBluetoothAddressAsync(address).AsTask(cancellationToken).ConfigureAwait(false)
                ?? throw new BleTransportException(BleErrorKind.Unreachable);
            var pairing = device.DeviceInformation.Pairing;
            if (pairing.IsPaired) return;
            if (!pairing.CanPair) throw new BleTransportException(advertisedPairingMode == false ? BleErrorKind.BondedToAnotherHost : BleErrorKind.PairingRejected, "Windows reports that the bar cannot be paired now.");
            var custom = pairing.Custom;
            void OnRequested(DeviceInformationCustomPairing s, DevicePairingRequestedEventArgs a) => a.Accept();
            custom.PairingRequested += OnRequested;
            try
            {
                var r = await custom.PairAsync(DevicePairingKinds.ConfirmOnly, DevicePairingProtectionLevel.Encryption).AsTask(cancellationToken).ConfigureAwait(false);
                if (BlePlatformErrors.FromPairingStatus(r.Status.ToString(), advertisedPairingMode) is { } kind)
                    throw new BleTransportException(kind, $"Pairing failed: {r.Status}.");
            }
            finally
            {
                custom.PairingRequested -= OnRequested;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not BleTransportException && WinRtInterop.IsWinRtFailure(ex))
        {
            throw WinRtInterop.Map(ex, "Pairing");
        }
        finally
        {
            device?.Dispose();
        }
    }

    public async Task UnpairAsync(ulong address, CancellationToken cancellationToken = default)
    {
        BluetoothLEDevice? device = null;
        try
        {
            device = await BluetoothLEDevice.FromBluetoothAddressAsync(address).AsTask(cancellationToken).ConfigureAwait(false);
            if (device is null || !device.DeviceInformation.Pairing.IsPaired) return;
            var r = await device.DeviceInformation.Pairing.UnpairAsync().AsTask(cancellationToken).ConfigureAwait(false);
            if (r.Status is not (DeviceUnpairingResultStatus.Unpaired or DeviceUnpairingResultStatus.AlreadyUnpaired))
                throw new BleTransportException(r.Status == DeviceUnpairingResultStatus.AccessDenied ? BleErrorKind.AccessDenied : BleErrorKind.Unknown, $"Removing the pairing failed: {r.Status}.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not BleTransportException && WinRtInterop.IsWinRtFailure(ex))
        {
            throw WinRtInterop.Map(ex, "Unpairing");
        }
        finally
        {
            device?.Dispose();
        }
    }
}
