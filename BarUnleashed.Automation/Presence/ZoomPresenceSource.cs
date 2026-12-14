// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Automation.Presence;

/// <summary>
/// Zoom Workplace desktop client from local signals only: the meeting window (class or title), the screen share helper
/// process and the microphone consent store. Zoom publishes no local status API for third party apps; see NOTES.md.
/// </summary>
public sealed class ZoomPresenceSource(PresenceEnvironment env, TimeSpan? interval = null)
    : PollingPresenceSource(SourceName, interval ?? TimeSpan.FromSeconds(2))
{
    public const string SourceName = "zoom";
    public static readonly string[] ProcessNames = ["Zoom"];
    public static readonly string[] SharingProcessNames = ["CptHost"];
    public static readonly string[] MeetingWindowClasses = ["ZPContentViewWndClass", "ConfMultiTabContentWndClass"];
    public static readonly string[] MeetingWindowTitles = ["Zoom Meeting", "Zoom Webinar"];

    protected override PresenceReading Poll()
    {
        if (!env.Supported)
        {
            LastError = "Zoom detection needs Windows.";
            return PresenceReading.Unknown(Name, LastError);
        }
        var processes = env.Processes.List();
        var zoomPids = processes.Where(p => ProcessNames.Contains(p.Name, StringComparer.OrdinalIgnoreCase)).Select(p => p.Id).ToHashSet();
        if (zoomPids.Count == 0) return new PresenceReading(PresenceState.Idle, Name, "Zoom is not running");

        var meetingWindow = env.Windows.List().Any(w => zoomPids.Contains(w.ProcessId) &&
            (MeetingWindowClasses.Contains(w.ClassName, StringComparer.Ordinal) ||
             MeetingWindowTitles.Any(t => w.Title.StartsWith(t, StringComparison.OrdinalIgnoreCase))));
        var sharing = processes.Any(p => SharingProcessNames.Contains(p.Name, StringComparer.OrdinalIgnoreCase));
        var mic = MicrophoneConsentStore.ReadActiveUsers(env.Registry).Any(u => u.ExecutableName.Equals("Zoom", StringComparison.OrdinalIgnoreCase));

        var reasons = new List<string>();
        if (meetingWindow) reasons.Add("meeting window open");
        if (sharing) reasons.Add("screen share helper running");
        if (mic) reasons.Add("microphone in use");
        var detail = reasons.Count == 0 ? null : string.Join("; ", reasons);

        var state = sharing && (meetingWindow || mic) ? PresenceState.Presenting
            : mic ? PresenceState.InCall
            : meetingWindow ? PresenceState.InMeeting
            : PresenceState.Idle;
        return new PresenceReading(state, Name, detail, "Zoom");
    }
}
