// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Automation.Presence;

/// <summary>Base for sources that sample local signals on an interval. <see cref="PollNow"/> runs one sample synchronously (tests).</summary>
public abstract class PollingPresenceSource : IPresenceSource
{
    private readonly object _gate = new();
    private Timer? _timer;
    private PresenceReading _current;
    private int _polling;

    protected PollingPresenceSource(string name, TimeSpan interval)
    {
        Name = name;
        Interval = interval < TimeSpan.FromMilliseconds(250) ? TimeSpan.FromMilliseconds(250) : interval;
        _current = PresenceReading.Unknown(name);
    }

    public string Name { get; }
    public TimeSpan Interval { get; }
    public string? LastError { get; protected set; }

    public PresenceReading Current
    {
        get { lock (_gate) return _current; }
    }

    public event EventHandler<PresenceReading>? Changed;

    public void Start()
    {
        lock (_gate)
        {
            if (_timer is not null) return;
            _timer = new Timer(_ => PollNow(), null, TimeSpan.Zero, Interval);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            _current = PresenceReading.Unknown(Name);
        }
    }

    public PresenceReading PollNow()
    {
        if (Interlocked.Exchange(ref _polling, 1) == 1) return Current;
        try
        {
            PresenceReading reading;
            try
            {
                LastError = null;
                reading = Poll();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                           or System.Security.SecurityException or System.ComponentModel.Win32Exception)
            {
                LastError = ex.Message;
                reading = PresenceReading.Unknown(Name, ex.Message);
            }
            bool changed;
            lock (_gate)
            {
                changed = reading != _current;
                _current = reading;
            }
            if (changed) Changed?.Invoke(this, reading);
            return reading;
        }
        finally { Volatile.Write(ref _polling, 0); }
    }

    protected abstract PresenceReading Poll();

    public void Dispose()
    {
        Stop();
        GC.SuppressFinalize(this);
    }
}
