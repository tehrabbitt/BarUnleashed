// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Threading;

namespace BarUnleashed.App.Pages.Settings;

/// <summary>
/// Sends slider values while the user drags: at most one request in flight, the latest value wins, and a final
/// "settled" send once the value has been still for a moment. <see cref="IsEditing"/> stays true a little longer
/// so live updates do not snap the slider back while the bar catches up.
/// </summary>
public sealed class ThrottledSender
{
    private readonly Func<int, bool, Task> _send;
    private readonly DispatcherTimer _settle;
    private int? _pending;
    private int _last;
    private bool _busy;
    private DateTime _lastPush = DateTime.MinValue;

    public ThrottledSender(Func<int, bool, Task> send, TimeSpan? settle = null)
    {
        _send = send;
        _settle = new DispatcherTimer { Interval = settle ?? TimeSpan.FromMilliseconds(450) };
        _settle.Tick += async (_, _) =>
        {
            _settle.Stop();
            await SendAsync(_last, true);
        };
    }

    public bool IsEditing => _busy || _settle.IsEnabled || DateTime.UtcNow - _lastPush < TimeSpan.FromSeconds(1.5);

    public void Push(int value)
    {
        _last = value;
        _lastPush = DateTime.UtcNow;
        _settle.Stop();
        _settle.Start();
        if (_busy) { _pending = value; return; }
        _ = SendAsync(value, false);
    }

    private async Task SendAsync(int value, bool settled)
    {
        if (_busy)
        {
            _pending = value;
            if (settled) _settle.Start();
            return;
        }
        _busy = true;
        try { await _send(value, settled); }
        finally { _busy = false; }
        if (_pending is { } p && !settled)
        {
            _pending = null;
            if (p != value) await SendAsync(p, false);
        }
    }
}
