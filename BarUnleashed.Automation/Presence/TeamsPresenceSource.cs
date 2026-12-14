// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.RegularExpressions;

namespace BarUnleashed.Automation.Presence;

/// <summary>
/// Microsoft Teams (new client) without cloud access: the Teams process, the microphone consent store, and the client's own
/// log files. The log lines are undocumented and may change with any Teams update; see NOTES.md.
/// </summary>
public sealed partial class TeamsPresenceSource : PollingPresenceSource
{
    public const string SourceName = "teams";
    public static readonly string[] ProcessNames = ["ms-teams", "msteams", "teams"];

    private readonly PresenceEnvironment _env;
    private readonly LogTailer? _mainLog;
    private readonly LogTailer? _mediaLog;
    private string? _availability;
    private bool _logCall;

    public TeamsPresenceSource(PresenceEnvironment env, TimeSpan? interval = null, string? logFolder = null, bool readLogs = true)
        : base(SourceName, interval ?? TimeSpan.FromSeconds(2))
    {
        _env = env;
        LogFolder = logFolder ?? DefaultLogFolder();
        if (readLogs && LogFolder is not null)
        {
            _mainLog = new LogTailer(env.Logs, LogFolder, "MSTeams_*.log");
            _mediaLog = new LogTailer(env.Logs, LogFolder, "MSTeamsNM_SlimCore_*.log");
        }
    }

    public string? LogFolder { get; }

    /// <summary>Last availability text seen in the log ("Busy", "Do not disturb", "InACall" and so on).</summary>
    public string? Availability => _availability;

    public static string? DefaultLogFolder()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrEmpty(local) ? null
            : Path.Combine(local, "Packages", "MSTeams_8wekyb3d8bbwe", "LocalCache", "Microsoft", "MSTeams", "Logs");
    }

    [GeneratedRegex(@"overlay(?: description)?:\s*(?:No|\d+) items?, status ([A-Za-z][A-Za-z ]*)", RegexOptions.CultureInvariant)]
    private static partial Regex TaskbarStatus();

    [GeneratedRegex(@"\bavailability:\s*([A-Za-z]+)", RegexOptions.CultureInvariant)]
    private static partial Regex AvailabilityField();

    private const string CallStartMarker = "WindowContentProtectionProvider: SetWindowContentProtection";
    private const string CallEndMarker = "WindowContentProtectionProvider: UnregisterCall";

    public static PresenceState MapAvailability(string? raw)
    {
        var key = new string((raw ?? "").Where(char.IsAsciiLetter).ToArray()).ToLowerInvariant();
        return key switch
        {
            "inacall" or "inaconferencecall" or "onthephone" or "incall" => PresenceState.InCall,
            "inameeting" or "inmeeting" => PresenceState.InMeeting,
            "presenting" => PresenceState.Presenting,
            "" or "unknown" or "presenceunknown" => PresenceState.Unknown,
            _ => PresenceState.Idle,
        };
    }

    internal void ParseLine(string line, bool mediaLog)
    {
        if (mediaLog)
        {
            if (line.Contains(CallStartMarker, StringComparison.Ordinal)) _logCall = true;
            else if (line.Contains(CallEndMarker, StringComparison.Ordinal)) _logCall = false;
            return;
        }
        var m = TaskbarStatus().Match(line);
        if (!m.Success) m = AvailabilityField().Match(line);
        if (!m.Success) return;
        var value = m.Groups[1].Value.Trim();
        if (MapAvailability(value) != PresenceState.Unknown) _availability = value;
    }

    protected override PresenceReading Poll()
    {
        if (!_env.Supported)
        {
            LastError = "Teams detection needs Windows.";
            return PresenceReading.Unknown(Name, LastError);
        }
        var running = _env.Processes.List().Any(p => ProcessNames.Contains(p.Name, StringComparer.OrdinalIgnoreCase));
        if (!running)
        {
            _logCall = false;
            _availability = null;
            return new PresenceReading(PresenceState.Idle, Name, "Teams is not running");
        }

        string? logNote = null;
        if (_mainLog is not null && _mediaLog is not null)
        {
            if (!_env.Logs.FolderExists(_mainLog.Folder)) logNote = "Teams log folder not found";
            else
            {
                foreach (var line in _mainLog.ReadNewLines(out _)) ParseLine(line, mediaLog: false);
                var media = _mediaLog.ReadNewLines(out var switched);
                if (switched) _logCall = false;
                foreach (var line in media) ParseLine(line, mediaLog: true);
            }
        }

        var mic = MicrophoneConsentStore.ReadActiveUsers(_env.Registry)
            .Any(u => u.Matches("MSTeams") || u.Matches("ms-teams.exe") || u.ExecutableName.Equals("Teams", StringComparison.OrdinalIgnoreCase));
        var avail = MapAvailability(_availability);

        var reasons = new List<string>();
        if (_availability is not null) reasons.Add("status " + _availability);
        if (mic) reasons.Add("microphone in use");
        if (_logCall) reasons.Add("call in log");
        if (logNote is not null) reasons.Add(logNote);
        var detail = reasons.Count == 0 ? null : string.Join("; ", reasons);

        var state = avail == PresenceState.Presenting ? PresenceState.Presenting
            : mic || _logCall || avail == PresenceState.InCall ? PresenceState.InCall
            : avail == PresenceState.InMeeting ? PresenceState.InMeeting
            : PresenceState.Idle;
        return new PresenceReading(state, Name, detail, "ms-teams");
    }
}
