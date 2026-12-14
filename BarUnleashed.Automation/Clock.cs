// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Automation;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public static readonly SystemClock Instance = new();
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

/// <summary>Token bucket used for rate limits.</summary>
internal sealed class TokenBucket(int capacity, TimeSpan refillPeriod, IClock clock)
{
    private readonly object _gate = new();
    private double _tokens = capacity;
    private DateTimeOffset _last = clock.UtcNow;

    public bool TryTake()
    {
        lock (_gate)
        {
            var now = clock.UtcNow;
            var elapsed = (now - _last).TotalSeconds;
            if (elapsed > 0)
            {
                _tokens = Math.Min(capacity, _tokens + elapsed * capacity / refillPeriod.TotalSeconds);
                _last = now;
            }
            if (_tokens < 1) return false;
            _tokens -= 1;
            return true;
        }
    }
}
