// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Automation.Presence;

/// <summary>
/// Cisco Webex App from local signals only: the meeting and sharing helper executables Cisco documents for the Windows app,
/// the classic meetings manager, and the microphone consent store. Webex has no documented local status API; see NOTES.md.
/// </summary>
public sealed class WebexPresenceSource(PresenceEnvironment env, TimeSpan? interval = null)
    : PollingPresenceSource(SourceName, interval ?? TimeSpan.FromSeconds(2))
{
    public const string SourceName = "webex";
    public static readonly string[] AppProcessNames = ["CiscoCollabHost"];
    public static readonly string[] MeetingProcessNames = ["webexhost", "CiscoWebExStart", "atmgr"];
    public static readonly string[] SharingProcessNames = ["washost"];
    public static readonly string[] MicExecutables = ["CiscoCollabHost", "webexhost", "atmgr", "CiscoWebExStart"];

    protected override PresenceReading Poll()
    {
        if (!env.Supported)
        {
            LastError = "Webex detection needs Windows.";
            return PresenceReading.Unknown(Name, LastError);
        }
        var names = env.Processes.List().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var app = AppProcessNames.Any(names.Contains);
        var meeting = MeetingProcessNames.Any(names.Contains);
        if (!app && !meeting) return new PresenceReading(PresenceState.Idle, Name, "Webex is not running");

        var sharing = SharingProcessNames.Any(names.Contains);
        var mic = MicrophoneConsentStore.ReadActiveUsers(env.Registry)
            .Any(u => MicExecutables.Contains(u.ExecutableName, StringComparer.OrdinalIgnoreCase));

        var reasons = new List<string>();
        if (meeting) reasons.Add("meeting process running");
        if (sharing) reasons.Add("sharing process running");
        if (mic) reasons.Add("microphone in use");
        var detail = reasons.Count == 0 ? null : string.Join("; ", reasons);

        var state = sharing && (meeting || mic) ? PresenceState.Presenting
            : mic ? PresenceState.InCall
            : meeting ? PresenceState.InMeeting
            : PresenceState.Idle;
        return new PresenceReading(state, Name, detail, "Webex");
    }
}
