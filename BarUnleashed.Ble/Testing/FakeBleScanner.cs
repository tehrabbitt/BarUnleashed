// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.CompilerServices;

namespace BarUnleashed.Ble.Testing;

/// <summary>Replays a fixed set of advertisements in a loop. For tests and the simulator mode.</summary>
public sealed class FakeBleScanner : IBleScanner
{
    private readonly IReadOnlyList<BleAdvertisement> _ads;

    public FakeBleScanner(IEnumerable<BleAdvertisement> advertisements, TimeSpan? interval = null)
    {
        _ads = advertisements.ToList();
        Interval = interval ?? TimeSpan.FromMilliseconds(500);
    }

    public TimeSpan Interval { get; }

    /// <summary>One simulated bar in pairing mode with the fake address used by FakeGattLink.</summary>
    public static FakeBleScanner ForSimulator(string name = "BUSY Bar SIM", ulong address = 0x020000000003, TimeSpan? interval = null) => new(
    [
        new BleAdvertisement
        {
            Address = address,
            CompanyIds = [BleConstants.CompanyId],
            ServiceUuids = [BleUuids.AdvertisedService],
            Rssi = -55,
        },
        new BleAdvertisement { Address = address, Name = name, Rssi = -55, IsScanResponse = true },
    ], interval);

    public async IAsyncEnumerable<BleAdvertisement> ScanAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            foreach (var ad in _ads) yield return ad with { Timestamp = DateTimeOffset.UtcNow };
            try
            {
                await Task.Delay(Interval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                yield break;
            }
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
