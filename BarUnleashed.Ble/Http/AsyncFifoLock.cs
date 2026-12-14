// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Ble.Http;

/// <summary>Async mutual exclusion that grants waiters strictly in arrival order.</summary>
internal sealed class AsyncFifoLock
{
    private readonly object _gate = new();
    private readonly LinkedList<TaskCompletionSource<IDisposable>> _waiters = new();
    private bool _held;

    public int Waiting
    {
        get { lock (_gate) return _waiters.Count; }
    }

    public Task<IDisposable> AcquireAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_held)
            {
                _held = true;
                return Task.FromResult<IDisposable>(new Releaser(this));
            }
            var tcs = new TaskCompletionSource<IDisposable>(TaskCreationOptions.RunContinuationsAsynchronously);
            var node = _waiters.AddLast(tcs);
            if (cancellationToken.CanBeCanceled)
            {
                var reg = cancellationToken.Register(() =>
                {
                    bool removed;
                    lock (_gate)
                    {
                        removed = node.List is not null;
                        if (removed) _waiters.Remove(node);
                    }
                    if (removed) tcs.TrySetCanceled(cancellationToken);
                });
                tcs.Task.ContinueWith(_ => reg.Dispose(), TaskScheduler.Default);
            }
            return tcs.Task;
        }
    }

    private void Release()
    {
        TaskCompletionSource<IDisposable>? next;
        lock (_gate)
        {
            if (_waiters.First is null)
            {
                _held = false;
                return;
            }
            next = _waiters.First.Value;
            _waiters.RemoveFirst();
        }
        next.TrySetResult(new Releaser(this));
    }

    private sealed class Releaser(AsyncFifoLock owner) : IDisposable
    {
        private int _done;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0) owner.Release();
        }
    }
}
