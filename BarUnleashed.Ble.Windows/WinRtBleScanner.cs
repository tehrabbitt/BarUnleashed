// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Threading.Channels;
using Windows.Devices.Bluetooth.Advertisement;

namespace BarUnleashed.Ble.Windows;

/// <summary>Active scanning (needed for the scan response that carries the name). No filter: the tracker filters, because scan responses lack the company id.</summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WinRtBleScanner : IBleScanner
{
    public async IAsyncEnumerable<BleAdvertisement> ScanAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var channel = Channel.CreateBounded<BleAdvertisement>(new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        void OnReceived(BluetoothLEAdvertisementWatcher w, BluetoothLEAdvertisementReceivedEventArgs a)
        {
            try { channel.Writer.TryWrite(Map(a)); }
            catch (Exception ex) when (WinRtInterop.IsWinRtFailure(ex)) { }
        }
        void OnStopped(BluetoothLEAdvertisementWatcher w, BluetoothLEAdvertisementWatcherStoppedEventArgs a)
        {
            var kind = BlePlatformErrors.FromWatcherError(a.Error.ToString());
            channel.Writer.TryComplete(kind is { } k && !cancellationToken.IsCancellationRequested
                ? new BleTransportException(k, $"Bluetooth scan stopped: {a.Error}.")
                : null);
        }
        watcher.Received += OnReceived;
        watcher.Stopped += OnStopped;
        try
        {
            try
            {
                watcher.Start();
            }
            catch (Exception ex) when (WinRtInterop.IsWinRtFailure(ex))
            {
                throw WinRtInterop.Map(ex, "Scan");
            }
            using var reg = cancellationToken.Register(() =>
            {
                try { watcher.Stop(); } catch { }
                channel.Writer.TryComplete();
            });
            await foreach (var ad in channel.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
                yield return ad;
        }
        finally
        {
            watcher.Received -= OnReceived;
            watcher.Stopped -= OnStopped;
            try { watcher.Stop(); } catch { }
        }
    }

    internal static BleAdvertisement Map(BluetoothLEAdvertisementReceivedEventArgs a)
    {
        var adv = a.Advertisement;
        return new BleAdvertisement
        {
            Address = a.BluetoothAddress,
            Name = string.IsNullOrEmpty(adv.LocalName) ? null : adv.LocalName,
            CompanyIds = adv.ManufacturerData.Select(m => m.CompanyId).Distinct().ToList(),
            ServiceUuids = adv.ServiceUuids.ToList(),
            Rssi = a.RawSignalStrengthInDBm,
            IsConnectable = a.IsConnectable,
            IsScanResponse = a.AdvertisementType == BluetoothLEAdvertisementType.ScanResponse || a.IsScanResponse,
            Timestamp = a.Timestamp,
        };
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
