// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.App.Pages.Presence;

public static class PresenceStrings
{
    public const string Page = "Call status";
    public const string HomeTile = "Show when you are in a call";
    public const string Title = "Call status";
    public const string Subtitle = "Show a status on the bar while you are in a call or meeting, so people around you know.";

    public const string MasterTitle = "Detect calls and meetings";
    public const string MasterOff = "Off. Nothing on this PC is being watched.";
    public const string MasterIdle = "On. You are not in a call right now.";
    public const string MasterBusy = "On. {0}";
    public const string MasterUnsupported = "On, but detection only works on Windows.";

    public const string HonestTitle = "How reliable is this?";
    public const string HonestText = "None of these apps offers an official way to ask whether you are in a call, so BarUnleashed looks for clues: which app holds the microphone, which programs and windows are open, and what Teams writes to its log files. Microphone detection is dependable. The app specific checks are educated guesses that have not yet been tested on real installs, and an app update can break them. Nothing leaves this PC.";

    public const string SourcesTitle = "What to watch";
    public const string SourceMicName = "Microphone in use";
    public const string SourceMicNote = "Any app that has the microphone open, as shown by the Windows microphone icon. Dependable, but it cannot tell muted from talking.";
    public const string SourceTeamsName = "Microsoft Teams";
    public const string SourceTeamsNote = "New Teams: running app, microphone use and its log files. Calls are fairly reliable; meetings and presenting are a best guess.";
    public const string SourceZoomName = "Zoom";
    public const string SourceZoomNote = "Meeting window, screen sharing helper and microphone use. Window names can change with Zoom updates.";
    public const string SourceWebexName = "Webex";
    public const string SourceWebexNote = "Meeting helper programs and microphone use. The status may linger for a while after a meeting.";

    public const string StateUnknown = "Not checked";
    public const string StateIdle = "Not in a call";
    public const string StateInCall = "In a call";
    public const string StateInMeeting = "In a meeting";
    public const string StatePresenting = "Presenting";
    public const string StateMuted = "Muted";
    public const string StateOff = "Off";

    public const string RulesTitle = "What the bar shows";
    public const string RulesHelp = "The most specific rule wins. Changes apply when you save.";
    public const string MatchAny = "Any call or meeting";
    public const string MatchCall = "In a call";
    public const string MatchMeeting = "In a meeting";
    public const string MatchPresenting = "Presenting";
    public const string RuleWhen = "When";
    public const string RuleText = "Text";
    public const string RuleColor = "Colour";
    public const string RuleIcon = "Icon";
    public const string RulePause = "Pause my timer";
    public const string RulePauseHelp = "Pauses a running focus timer and resumes it after the call.";
    public const string AddRule = "Add rule";
    public const string RemoveRule = "Remove";
    public const string SaveRules = "Save";
    public const string Revert = "Undo changes";
    public const string RulesSaved = "Saved";
    public const string RemoveRuleTitle = "Remove this rule?";
    public const string RemoveRuleText = "The bar no longer shows this status.";
    public const string NewRuleText = "BUSY";

    public const string IgnoreTitle = "Ignore these apps";
    public const string IgnoreHelp = "Apps that keep the microphone open all the time, such as a voice assistant or a recording tool, would otherwise look like a call.";
    public const string IgnoreAdd = "Add";
    public const string IgnorePlaceholder = "Part of the app name, for example obs64";
    public const string IgnoreNone = "No apps are ignored.";
    public const string MicNow = "Using the microphone now:";
    public const string Ignore = "Ignore";

    public const string DiagTitle = "What is detected right now";
    public const string DiagRaw = "Raw";
    public const string DiagShown = "Shown";
    public const string DiagSince = "Since";
    public const string DiagRule = "Rule";
    public const string DiagNone = "none";
    public const string DiagMicUsers = "Microphone holders";
    public const string DiagLastError = "Last problem";

    public const string TrayOn = "Turn call status on";
    public const string TrayOff = "Turn call status off";
}
