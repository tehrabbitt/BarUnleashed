// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Ble;

public sealed record DiscoveredBar(ulong Address, string? Name, short Rssi, bool IsPairingMode, DateTimeOffset LastSeen)
{
    public string AddressText => BleAddress.Format(Address);
}

/// <summary>
/// Merges advertisements and scan responses by address into a list of bars and expires silent ones.
/// Only advertisements that look like a BUSY Bar start an entry; a later scan response with the same address adds the name.
/// Thread safe; events are raised on the caller of Observe or Expire unless an event context is given.
/// </summary>
public sealed class BleDeviceTracker
{
    private readonly object _gate = new();
    private readonly Dictionary<ulong, DiscoveredBar> _bars = [];
    private readonly SynchronizationContext? _context;
    private readonly TimeProvider _time;

    public BleDeviceTracker(SynchronizationContext? eventContext = null, TimeProvider? timeProvider = null)
    {
        _context = eventContext;
        _time = timeProvider ?? TimeProvider.System;
    }

    public TimeSpan ExpireAfter { get; init; } = TimeSpan.FromSeconds(15);

    public event EventHandler<IReadOnlyList<DiscoveredBar>>? Changed;

    public IReadOnlyList<DiscoveredBar> Bars
    {
        get { lock (_gate) return Sorted(); }
    }

    public void Observe(BleAdvertisement ad)
    {
        IReadOnlyList<DiscoveredBar>? snapshot = null;
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            if (_bars.TryGetValue(ad.Address, out var bar))
            {
                var next = bar with
                {
                    Name = string.IsNullOrEmpty(ad.Name) ? bar.Name : ad.Name,
                    Rssi = ad.Rssi,
                    IsPairingMode = ad.IsScanResponse ? bar.IsPairingMode : ad.IsPairingMode,
                    LastSeen = now,
                };
                var visible = next.Name != bar.Name || next.IsPairingMode != bar.IsPairingMode || Math.Abs(next.Rssi - bar.Rssi) >= 6;
                _bars[ad.Address] = visible ? next : next with { Rssi = bar.Rssi };
                if (visible) snapshot = Sorted();
            }
            else if (ad.LooksLikeBusyBar)
            {
                _bars[ad.Address] = new DiscoveredBar(ad.Address, string.IsNullOrEmpty(ad.Name) ? null : ad.Name, ad.Rssi, ad.IsPairingMode, now);
                snapshot = Sorted();
            }
        }
        if (snapshot is not null) Raise(snapshot);
    }

    /// <summary>Drops entries not seen for ExpireAfter. Call periodically, for example once per second while scanning.</summary>
    public void Expire()
    {
        IReadOnlyList<DiscoveredBar>? snapshot = null;
        lock (_gate)
        {
            var cutoff = _time.GetUtcNow() - ExpireAfter;
            var stale = _bars.Values.Where(b => b.LastSeen < cutoff).Select(b => b.Address).ToList();
            foreach (var a in stale) _bars.Remove(a);
            if (stale.Count > 0) snapshot = Sorted();
        }
        if (snapshot is not null) Raise(snapshot);
    }

    public void Clear()
    {
        lock (_gate) _bars.Clear();
        Raise([]);
    }

    /// <summary>Scans until cancelled, feeding the tracker and expiring entries once per second.</summary>
    public async Task RunAsync(IBleScanner scanner, CancellationToken cancellationToken)
    {
        using var expiry = new PeriodicTimer(TimeSpan.FromSeconds(1), _time);
        var expiryTask = Task.Run(async () =>
        {
            try
            {
                while (await expiry.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false)) Expire();
            }
            catch (OperationCanceledException) { }
        }, CancellationToken.None);
        try
        {
            await foreach (var ad in scanner.ScanAsync(cancellationToken).ConfigureAwait(false)) Observe(ad);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        finally
        {
            expiry.Dispose();
            await expiryTask.ConfigureAwait(false);
        }
    }

    private List<DiscoveredBar> Sorted() =>
        _bars.Values.OrderByDescending(b => b.IsPairingMode).ThenByDescending(b => b.Rssi).ThenBy(b => b.Address).ToList();

    private void Raise(IReadOnlyList<DiscoveredBar> snapshot)
    {
        var h = Changed;
        if (h is null) return;
        if (_context is null)
        {
            try { h(this, snapshot); } catch { }
        }
        else
        {
            _context.Post(_ => { try { h(this, snapshot); } catch { } }, null);
        }
    }
}
