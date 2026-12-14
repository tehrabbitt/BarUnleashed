// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.App.Pages.Notifications;

public static class NotificationsStrings
{
    public const string Page = "Notifications";
    public const string HomeTile = "Messages from scripts and services";
    public const string Title = "Notifications";
    public const string Subtitle = "Let scripts, build servers and home automation put short messages on your bar through a small web address on this PC.";

    public const string MasterTitle = "Notification API";
    public const string MasterOff = "Off. Nothing on this PC is listening.";
    public const string MasterOn = "Listening on {0}";
    public const string MasterLan = "Listening on {0} and on your network";
    public const string MasterError = "Could not start: {0}";
    public const string Paused = "Paused from the tray. New messages wait until you resume.";
    public const string Resume = "Resume";

    public const string AccessTitle = "Who can send";
    public const string AccessLocal = "This PC only";
    public const string AccessLan = "My whole network";
    public const string AccessLocalHelp = "Only programs on this PC can reach the address. This is the safe default.";
    public const string LanWarningTitle = "Anyone on your network who has the token can use your bar";
    public const string LanWarningText = "Every request then needs the token. Messages and the token travel unencrypted, so someone who can watch your network traffic could read them. Use this only on a home or office network you trust. Windows will ask once whether to allow BarUnleashed through the firewall.";
    public const string LanAddress = "Other devices use {0}";
    public const string Port = "Port";
    public const string PortHelp = "Between 1024 and 65535. Change it only if another program already uses {0}.";
    public const string Apply = "Apply";
    public const string RequireTokenTitle = "Require the token on this PC too";
    public const string RequireTokenHelp = "Recommended on a shared PC: other users and sandboxed programs then cannot send without it.";

    public const string TokenTitle = "Access token";
    public const string TokenHelp = "Send it as the header Authorization: Bearer followed by the token.";
    public const string TokenHelpEphemeral = "This system cannot encrypt the token, so it is kept only until BarUnleashed closes.";
    public const string TokenNone = "A token is created when you turn the API on.";
    public const string Reveal = "Show";
    public const string Hide = "Hide";
    public const string Copy = "Copy";
    public const string Regenerate = "New token";
    public const string RegenerateTitle = "Create a new token?";
    public const string RegenerateText = "Scripts and devices that use the current token stop working until you give them the new one.";
    public const string TokenCopied = "Token copied";

    public const string BehaviourTitle = "Showing messages";
    public const string TimerPolicyTitle = "While a timer runs";
    public const string TimerPolicyHelp = "The bar does not accept drawings during a focus session.";
    public const string PolicyHold = "Hold until it ends";
    public const string PolicyDrop = "Drop them";
    public const string DurationTitle = "Default time on screen";
    public const string DurationHelp = "Seconds, for messages that do not say how long.";
    public const string PriorityTitle = "Priority on the bar";
    public const string PriorityHelp = "Higher wins over other apps that draw on the bar.";

    public const string TestTitle = "Send a test";
    public const string TestHelp = "Try how a message looks before you script it.";
    public const string TestFieldTitle = "Title";
    public const string TestFieldText = "Text";
    public const string TestFieldIcon = "Icon";
    public const string TestFieldColor = "Colour";
    public const string TestFieldDuration = "Seconds";
    public const string TestDefaultTitle = "Build";
    public const string TestDefaultText = "All tests passed";
    public const string NoIcon = "None";
    public const string Send = "Send to bar";
    public const string Sent = "Sent. It shows on the bar in a moment.";
    public const string SentQueued = "Queued. It shows when the bar is connected.";
    public const string SendFailed = "Not sent: {0}";
    public const string PreviewNote = "Preview is approximate: the bar uses its own fonts and scrolls long text.";

    public const string QueueTitle = "On the bar and waiting";
    public const string QueueEmpty = "Nothing is queued.";
    public const string ClearAll = "Clear all";
    public const string ClearTitle = "Clear all messages?";
    public const string ClearText = "Everything waiting is removed and the bar goes back to what it showed before.";
    public const string Dismiss = "Dismiss";
    public const string StateShowing = "On the bar";
    public const string StateQueued = "Waiting";
    public const string StateHeld = "Held";
    public const string Sticky = "Stays until dismissed";

    public const string HealthBar = "Bar";
    public const string HealthConnected = "Connected";
    public const string HealthNotConnected = "Not connected, messages wait";
    public const string HealthHeldTimer = "Held while the timer runs";
    public const string HealthHeldPriority = "Another app is drawing with higher priority";
    public const string HealthRequests = "{0} requests since start";
    public const string LastError = "Last problem: {0}";

    public const string ExamplesTitle = "Examples";
    public const string ExamplesHelp = "Copy and adapt. The token is shown as $BAR_TOKEN unless you reveal it above.";
    public const string ExamplesLocalNote = "Works as is on this PC.";

    public const string AdvancedTitle = "Advanced";
    public const string TimerEndpointsTitle = "Timer control endpoints";
    public const string TimerEndpointsHelp = "Allow /v1/timer/start, pause, resume and stop. Off by default.";
    public const string AdaptersTitle = "Webhook adapters";
    public const string AdaptersHelp = "Services post to /v1/hooks/<name>. An adapter turns their payload into a message.";
    public const string BuiltIn = "Built-in";
    public const string Custom = "Yours";
    public const string AddAdapter = "Add adapter";
    public const string Edit = "Edit";
    public const string Delete = "Delete";
    public const string Save = "Save";
    public const string Cancel = "Cancel";
    public const string AdapterEditorTitle = "Adapter (JSON)";
    public const string DeleteAdapterTitle = "Delete this adapter?";
    public const string DeleteAdapterText = "Posts to /v1/hooks/{0} then use the built-in adapter of that name, or the fallback template.";
    public const string InvalidJson = "Not valid: {0}";
    public const string InvalidName = "The name may use letters, digits, dot, dash and underscore.";
    public const string FallbackTitle = "Fallback template";
    public const string FallbackHelp = "Used for hook names without an adapter. Placeholders like {{message}} read fields of the payload.";
    public const string ResetFallback = "Use built-in";
    public const string TesterTitle = "Try a payload";
    public const string TesterHelp = "Paste a sample payload to see what each adapter makes of it.";
    public const string TesterHook = "Hook name";
    public const string Run = "Try it";
    public const string TesterSkip = "Skipped by a rule of the {0} adapter.";
    public const string TesterDismiss = "Dismisses the message with id {0} ({1} adapter).";
    public const string TesterNotify = "{0} adapter: {1}";
    public const string Saved = "Saved";

    public const string TrayPause = "Pause notifications";
    public const string TrayResume = "Resume notifications";
}
