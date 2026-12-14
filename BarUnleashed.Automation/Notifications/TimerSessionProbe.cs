// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Core.Api;

namespace BarUnleashed.Automation.Notifications;

/// <summary>Tells whether a BUSY or CUSTOM timer session is running, during which the bar refuses every draw.</summary>
public interface ITimerSessionProbe
{
    Task<bool> IsSessionActiveAsync(IBusyBarClient client, CancellationToken ct);
}

/// <summary>Reads GET /api/busy/snapshot, cached briefly per client.</summary>
public sealed class SnapshotTimerSessionProbe(IClock? clock = null, TimeSpan? cacheFor = null) : ITimerSessionProbe
{
    private readonly IClock _clock = clock ?? SystemClock.Instance;
    private readonly TimeSpan _cacheFor = cacheFor ?? TimeSpan.FromSeconds(2);
    private readonly object _gate = new();
    private IBusyBarClient? _client;
    private DateTimeOffset _at;
    private bool _active;

    public async Task<bool> IsSessionActiveAsync(IBusyBarClient client, CancellationToken ct)
    {
        lock (_gate)
            if (ReferenceEquals(client, _client) && _clock.UtcNow - _at < _cacheFor) return _active;
        var doc = await client.Timer.GetSnapshotAsync(ct).ConfigureAwait(false);
        var active = doc.Snapshot.IsActive;
        lock (_gate)
        {
            _client = client;
            _at = _clock.UtcNow;
            _active = active;
        }
        return active;
    }

    public void Invalidate()
    {
        lock (_gate) _client = null;
    }
}
