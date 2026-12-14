// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.App.Pages.Settings;

public static class SettingsStrings
{
    public const string Title = "Settings";
    public const string Subtitle = "Tune the bar and decide how this app behaves on your PC.";
    public const string HomeTile = "Name, brightness, sound, time";

    public const string OfflineTitle = "No bar connected";
    public const string OfflineText = "Connect your BUSY Bar to change its settings. App preferences below still work.";
    public const string OfflineAction = "How to connect";

    public const string SectionDevice = "Device";
    public const string SectionDeviceHelp = "Changes apply on the bar right away.";
    public const string SectionTime = "Time";
    public const string SectionConnectivity = "Wireless";
    public const string SectionApp = "This app";
    public const string SectionAppHelp = "Stored next to the app on this PC.";
    public const string SectionAdvanced = "Advanced";
    public const string SectionAdvancedHelp = "Cloud link, storage and diagnostics.";

    public const string Name = "Name";
    public const string NameHelp = "Shown on the bar and on your network.";
    public const string NameEditTitle = "Rename your bar";
    public const string NameEditHelp = "Up to 20 characters. Letters, digits, spaces and common punctuation.";
    public const string NameSave = "Save name";
    public const string NameSaved = "Name saved";
    public const string NameEmpty = "Enter a name.";
    public const string NameTooLong = "That name is too long. The bar accepts up to 20 characters.";
    public const string NameBadChar = "The bar does not accept one of these characters. Use plain letters, digits and punctuation.";
    public const string NameOnlySpaces = "A name needs more than spaces.";
    public const string NameRejected = "The bar did not accept this name.";
    public const string NameCounter = "{0} / 20";

    public const string Brightness = "Brightness";
    public const string BrightnessAuto = "Auto";
    public const string BrightnessAutoValue = "Auto, now {0}%";
    public const string Volume = "Sound";
    public const string VolumeMute = "Mute";
    public const string VolumeMuted = "Muted";

    public const string Timezone = "Time zone";
    public const string TimezoneHelp = "Used for the clock and the auto-update window.";
    public const string TimezonePick = "Choose time zone";
    public const string TimezoneSearch = "Search cities or offsets";
    public const string TimezoneNone = "No match";
    public const string TimezoneSaved = "Time zone set to {0}";
    public const string TimezoneUnsupported = "This firmware cannot list time zones.";
    public const string Cancel = "Cancel";

    public const string Clock = "Bar clock";
    public const string ClockInSync = "In step with this PC";
    public const string ClockAhead = "{0} ahead of this PC";
    public const string ClockBehind = "{0} behind this PC";
    public const string ClockUnknown = "Not measured yet";
    public const string ClockSet = "Set bar time from this PC";
    public const string ClockAuto = "Fix the bar clock automatically";
    public const string ClockAutoHelp = "When this app connects and the clock is off, set it from the PC.";

    public const string Bluetooth = "Bluetooth on the bar";
    public const string BleOff = "Off";
    public const string BleStarting = "Starting";
    public const string BleWaiting = "On, ready to pair";
    public const string BlePaired = "On, paired device not connected";
    public const string BleConnected = "On, connected";
    public const string BleError = "Not available right now";
    public const string BleForget = "Forget pairing";
    public const string BleForgetTitle = "Forget the Bluetooth pairing?";
    public const string BleForgetText = "The bar forgets the phone or PC it is paired with. That device has to pair again before it can connect over Bluetooth.";
    public const string BleForgotten = "Bluetooth pairing removed";
    public const string BleDisableTitle = "Turn off Bluetooth on the bar?";
    public const string BleDisableText = "Devices connected over Bluetooth lose their link. You can turn it on again here or on the bar.";
    public const string BleDisableConfirm = "Turn off";

    public const string SmartHome = "Smart home (Matter)";
    public const string MatterNone = "Not paired";
    public const string MatterOne = "Paired with 1 controller";
    public const string MatterMany = "Paired with {0} controllers";
    public const string MatterPairing = "Pairing window open";
    public const string MatterFailed = "Last pairing failed";
    public const string MatterPair = "Pair a controller";
    public const string MatterForget = "Forget all";
    public const string MatterForgetTitle = "Forget all smart home pairings?";
    public const string MatterForgetText = "Every Matter controller loses the bar and automations that use it stop working. The bar restarts to finish, which takes a moment.";
    public const string MatterForgetConfirm = "Forget and restart";
    public const string MatterForgotten = "Pairings removed. The bar is restarting.";
    public const string MatterUnavailable = "Smart home is not available on this firmware.";
    public const string MatterSheetTitle = "Pair with a smart home app";
    public const string MatterSheetText = "In your smart home app, add a Matter device and scan this code. If scanning is not possible, type the setup code instead.";
    public const string MatterManual = "Setup code";
    public const string MatterExpires = "Code valid for {0}";
    public const string MatterExpired = "This code has expired.";
    public const string MatterRenew = "New code";
    public const string Copy = "Copy";
    public const string Copied = "Copied";

    public const string MinimizeToTray = "Keep running in the tray";
    public const string MinimizeToTrayHelp = "Closing the window hides it next to the clock. Quit from the tray menu.";
    public const string StartMinimized = "Start minimised";
    public const string StartMinimizedHelp = "Open straight to the tray when the app starts.";
    public const string ForgetBar = "Forget this bar";
    public const string ForgetBarHelp = "Remove what this PC remembers about {0}: name, last address and any saved access token.";
    public const string ForgetBarNone = "This PC does not remember any bar yet.";
    public const string ForgetBarTitle = "Forget this bar on this PC?";
    public const string ForgetBarText = "The app removes {0} from its list, including a saved access token. Nothing changes on the bar. Plug it in again to reconnect.";
    public const string ForgetBarConfirm = "Forget";
    public const string ForgetBarDone = "This PC no longer remembers the bar.";
    public const string Forget = "Forget";

    public const string Account = "Vendor cloud link";
    public const string AccountLinked = "Linked to {0}";
    public const string AccountLinkedNoMail = "Linked to a vendor account";
    public const string AccountNotLinked = "Not linked";
    public const string AccountOnline = "cloud online";
    public const string AccountOffline = "cloud offline";
    public const string AccountUnlink = "Unlink";
    public const string AccountUnlinkTitle = "Unlink the bar from the vendor cloud?";
    public const string AccountUnlinkText = "The bar stops talking to the vendor account. Features that depend on that account stop working until it is linked again with the vendor app. This app keeps working.";
    public const string AccountUnlinkDone = "The bar is no longer linked to a cloud account.";
    public const string AccountReadOnly = "Read only. BarUnleashed never contacts the vendor cloud.";

    public const string Storage = "Storage";
    public const string StorageValue = "{0} of {1} used";
    public const string StorageFree = "{0} free";

    public const string LogDump = "Diagnostic log";
    public const string LogDumpHelp = "Ask the bar to write its log, then save it to a file on this PC.";
    public const string LogDumpAction = "Save log";
    public const string LogDumpWorking = "Collecting";
    public const string LogDumpDone = "Log saved to {0}";
    public const string LogDumpPicker = "Save the bar log";
    public const string LogDumpUnsupported = "This firmware cannot write a log dump.";
}
