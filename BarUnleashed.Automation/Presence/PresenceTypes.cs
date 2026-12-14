// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json.Serialization;

namespace BarUnleashed.Automation.Presence;

[JsonConverter(typeof(JsonStringEnumConverter<PresenceState>))]
public enum PresenceState
{
    Unknown,
    Idle,
    InMeeting,
    InCall,
    Presenting,
    Muted,
}

public static class PresenceStates
{
    /// <summary>Strength used when several sources disagree: the most specific busy state wins.</summary>
    public static int Rank(PresenceState s) => s switch
    {
        PresenceState.Presenting => 5,
        PresenceState.InCall => 4,
        PresenceState.Muted => 3,
        PresenceState.InMeeting => 2,
        PresenceState.Idle => 1,
        _ => 0,
    };

    public static bool IsBusy(PresenceState s) => s is PresenceState.InMeeting or PresenceState.InCall or PresenceState.Presenting or PresenceState.Muted;
}

/// <summary>What one source observed. <see cref="Detail"/> is a short human readable reason, for example the process holding the microphone.</summary>
public sealed record PresenceReading(PresenceState State, string Source, string? Detail = null, string? Application = null)
{
    public static PresenceReading Unknown(string source, string? detail = null) => new(PresenceState.Unknown, source, detail);
}

public interface IPresenceSource : IDisposable
{
    string Name { get; }
    PresenceReading Current { get; }
    /// <summary>Raised when <see cref="Current"/> changes. May fire on a background thread.</summary>
    event EventHandler<PresenceReading>? Changed;
    void Start();
    void Stop();
    /// <summary>Last error, for the settings page (for example "not supported on this OS" or a log folder that does not exist).</summary>
    string? LastError { get; }
}
