// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Ble;

/// <summary>
/// Shares one CCCD subscription per characteristic between several listeners. Used by link implementations:
/// enable is called for the first listener, disable after the last one leaves.
/// </summary>
public sealed class GattSubscriptionHub
{
    private readonly Func<GattCharacteristicId, GattSubscriptionKind, CancellationToken, Task> _enable;
    private readonly Func<GattCharacteristicId, Task> _disable;
    private readonly Dictionary<GattCharacteristicId, List<Listener>> _listeners = [];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _generation;

    public GattSubscriptionHub(
        Func<GattCharacteristicId, GattSubscriptionKind, CancellationToken, Task> enable,
        Func<GattCharacteristicId, Task> disable)
    {
        _enable = enable;
        _disable = disable;
    }

    public async Task<IAsyncDisposable> AddAsync(GattCharacteristicId id, GattSubscriptionKind kind, Action<byte[]> onValue, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(onValue);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            bool needEnable;
            lock (_listeners) needEnable = !_listeners.TryGetValue(id, out var existing) || existing.Count == 0;
            if (needEnable) await _enable(id, kind, cancellationToken).ConfigureAwait(false);
            lock (_listeners)
            {
                var listener = new Listener(this, id, onValue, _generation);
                if (!_listeners.TryGetValue(id, out var list))
                {
                    list = [];
                    _listeners[id] = list;
                }
                lock (list) list.Add(listener);
                return listener;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public bool HasListeners(GattCharacteristicId id)
    {
        lock (_listeners) return _listeners.TryGetValue(id, out var l) && l.Count > 0;
    }

    public void Dispatch(GattCharacteristicId id, byte[] value)
    {
        Listener[] targets;
        lock (_listeners)
        {
            if (!_listeners.TryGetValue(id, out var list)) return;
            lock (list) targets = list.ToArray();
        }
        foreach (var t in targets)
        {
            try { t.OnValue(value); }
            catch { }
        }
    }

    /// <summary>Forget all listeners without touching the device, for example after the link was lost.</summary>
    public void Clear()
    {
        lock (_listeners)
        {
            _listeners.Clear();
            _generation++;
        }
    }

    private async ValueTask RemoveAsync(Listener listener)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            lock (_listeners)
            {
                if (listener.Generation != _generation) return;
                if (!_listeners.TryGetValue(listener.Id, out var list)) return;
                lock (list)
                {
                    list.Remove(listener);
                    if (list.Count > 0) return;
                }
                _listeners.Remove(listener.Id);
            }
            try { await _disable(listener.Id).ConfigureAwait(false); }
            catch { }
        }
        finally
        {
            _gate.Release();
        }
    }

    private sealed class Listener(GattSubscriptionHub hub, GattCharacteristicId id, Action<byte[]> onValue, int generation) : IAsyncDisposable
    {
        private int _disposed;
        public GattCharacteristicId Id { get; } = id;
        public Action<byte[]> OnValue { get; } = onValue;
        public int Generation { get; } = generation;

        public ValueTask DisposeAsync() =>
            Interlocked.Exchange(ref _disposed, 1) == 0 ? hub.RemoveAsync(this) : ValueTask.CompletedTask;
    }
}
