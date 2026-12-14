// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.App;

// All user visible text lives here so it can move to a resource file for localisation later.
public static class Strings
{
    public const string AppName = "BarUnleashed";
    public const string AppSubtitle = "for the BUSY Bar by Flipper Devices";
    public const string Disclaimer = "Unofficial. Not affiliated with, endorsed by, or supported by Flipper Devices or BUSY App.";
    public const string ByRabbitLabs = "by Rabbit-Labs";
    public const string Licence = "GPL-3.0-or-later";

    // Shell
    public const string Advanced = "Advanced";
    public const string AdvancedOnTip = "Advanced mode is on: power features are visible";
    public const string AdvancedOffTip = "Show power features";
    public const string Minimize = "Minimise";
    public const string Maximize = "Maximise";
    public const string Close = "Close";
    public const string NoDevice = "No bar";
    public const string DeviceSwitcherTitle = "Your bars";
    public const string DeviceSwitcherEmpty = "No bar found yet. Plug one in by USB.";
    public const string AddDevice = "Add a bar";
    public const string Back = "Back";

    // Connection words
    public const string StatusSearching = "Searching";
    public const string StatusNoAdapter = "Not plugged in";
    public const string StatusWaking = "Waking up";
    public const string StatusConnecting = "Connecting";
    public const string StatusConnected = "Connected";
    public const string StatusOffline = "Offline";
    public const string StatusNoLiveView = "no live view";
    public const string TransportUsb = "USB";
    public const string TransportLan = "Wi-Fi";
    public const string Charging = "Charging";
    public const string Charged = "Charged";
    public const string BatteryUnknown = "Battery unknown";
    public const string WifiNotConnected = "Wi-Fi not connected";

    // Banners
    public const string BannerStreamTitle = "Live view interrupted";
    public const string BannerStreamText = "The bar stopped sending live updates. Reconnecting on its own.";
    public const string BannerClientLimitTitle = "Too many live viewers";
    public const string BannerClientLimitText = "The bar accepts four live connections at once. Close a browser tab or another app showing it, and the live view resumes by itself.";
    public const string BannerClockTitle = "The bar's clock is off";
    public const string BannerClockText = "Timer commands depend on matching clocks. The bar is {0} {1} this PC.";
    public const string BannerClockAction = "Set bar time";
    public const string BannerUpdateTitle = "Firmware update available";
    public const string BannerUpdateText = "Version {0} is ready for your bar.";
    public const string BannerUpdateAction = "View";
    public const string Ahead = "ahead of";
    public const string Behind = "behind";
    public const string Dismiss = "Dismiss";

    // Toasts and errors
    public const string ErrorUnreachable = "The bar did not answer. Check the cable and try again.";
    public const string ErrorTimeout = "The bar took too long to answer.";
    public const string ErrorForbidden = "The bar refused the request. Wi-Fi access may need a key.";
    public const string ErrorBusy = "The bar is busy. Try again in a moment.";
    public const string ErrorGeneric = "Something went wrong: {0}";
    public const string ErrorNoDevice = "Connect a bar first.";
    public const string ClockSetDone = "The bar's clock now matches this PC.";
    public const string Copied = "Copied to clipboard";

    // Navigation pages
    public const string PageConnect = "Connect";
    public const string PageHome = "Home";
    public const string PageTimer = "Timer";
    public const string PageAbout = "About";
    public const string PageSettings = "Settings";
    public const string PageWifi = "Wi-Fi";
    public const string PageFirmware = "Firmware";
    public const string PageDraw = "Draw";
    public const string PageApps = "Apps";
    public const string PageFindLan = "Find on Wi-Fi";
    public const string PageBluetooth = "Bluetooth";
    public const string PlaceholderTitle = "{0} is on its way";
    public const string PlaceholderText = "This part of BarUnleashed is still being built. It will appear here in a later version.";
    public const string PlaceholderBack = "Go home";

    // Connect page
    public const string ConnectTitle = "Let's find your bar";
    public const string ConnectSearchingTitle = "Looking for your bar";
    public const string ConnectSearchingText = "Checking the USB connection.";
    public const string ConnectPlugTitle = "Plug your bar into this PC";
    public const string ConnectPlugText = "Use a USB-C data cable. Windows sets up the connection by itself, no driver download needed.";
    public const string ConnectStep1 = "Connect the cable to the back of the bar";
    public const string ConnectStep2 = "Plug the other end into this PC";
    public const string ConnectStep3 = "Wait a few seconds while Windows sets it up";
    public const string ConnectDriverTitle = "This Windows version may need a driver";
    public const string ConnectDriverText = "Windows 10 before version 2004 has no built-in driver for the bar's USB network. Update Windows, or install a CDC-NCM driver.";
    public const string ConnectWakingTitle = "Your bar is waking up";
    public const string ConnectWakingText = "The USB link is up but the bar is not answering yet. This usually takes a few seconds after it starts.";
    public const string ConnectConnectedTitle = "Connected to {0}";
    public const string ConnectConnectedText = "Your bar is ready.";
    public const string ConnectOpenDashboard = "Open dashboard";
    public const string ConnectOtherWays = "Other ways to connect";
    public const string ConnectLanTitle = "Find on Wi-Fi";
    public const string ConnectLanText = "Control a bar on your network once Wi-Fi access is switched on.";
    public const string ConnectBleTitle = "Bluetooth";
    public const string ConnectBleText = "Pair without a cable.";
    public const string ConnectRetry = "Check again";
    public const string ConnectDetail = "Details: {0}";

    // Home
    public const string HomeGreetingFallback = "Your BUSY Bar";
    public const string HomeOfflineTitle = "Your bar is offline";
    public const string HomeOfflineText = "Plug it in by USB to see it live.";
    public const string HomeOfflineAction = "Connection help";
    public const string HomeQuick = "Go to";
    public const string HomeFinishSetup = "Finish setting up";
    public const string HomeHintClockTitle = "Set the bar's clock";
    public const string HomeHintClockText = "Timers need the bar and this PC to agree on the time.";
    public const string HomeHintWifiTitle = "Connect the bar to Wi-Fi";
    public const string HomeHintWifiText = "Needed for updates and for the clock to stay right on its own.";
    public const string HomeHintWifiAction = "Set up Wi-Fi";
    public const string HomeTimerIdle = "Ready to focus";
    public const string HomeTimerRunning = "{0} left";
    public const string HomeTimerPaused = "Paused at {0}";
    public const string HomeTimerInfinite = "Open-ended session";
    public const string HomeTileSettings = "Name, brightness, sound";
    public const string HomeTileWifi = "Networks and access";
    public const string HomeTileFirmware = "Version and updates";
    public const string HomeTileDraw = "Make your own statuses";
    public const string HomeTileApps = "Install and run apps";
    public const string HomeTileAbout = "Identifiers and licence";
    public const string HomeTileTimer = "Sessions and switch positions";
    public const string Soon = "Soon";

    // Timer
    public const string TimerTitle = "Timer";
    public const string TimerSubtitle = "Start a session on the bar or set what its switch positions start.";
    public const string TimerQuickStart = "Quick start";
    public const string TimerSimple = "Simple";
    public const string TimerInterval = "Interval";
    public const string TimerInfinite = "Infinite";
    public const string TimerSimpleHelp = "One countdown, then done.";
    public const string TimerIntervalHelp = "Work and rest phases, repeated.";
    public const string TimerInfiniteHelp = "Busy until you stop it. No countdown.";
    public const string TimerTime = "Time";
    public const string TimerWork = "Work";
    public const string TimerRest = "Rest";
    public const string TimerCycles = "Cycles";
    public const string TimerAutostart = "Autostart";
    public const string TimerAutostartHelp = "Start the next phase without waiting";
    public const string TimerBarSection = "On the bar";
    public const string TimerTheme = "Theme";
    public const string TimerThemeHelp = "Background the bar shows while busy";
    public const string ThemeDnd = "Do not disturb";
    public const string TimerWorkOnly = "Show work phase only";
    public const string TimerWorkOnlyHelp = "Keep the bar quiet during rest phases";
    public const string TimerSmartHome = "Smart home trigger";
    public const string TimerSmartHomeHelp = "Turn the bar's Matter switch on while busy, so automations can follow";
    public const string TimerStart = "Start";
    public const string TimerProfiles = "Switch positions";
    public const string TimerProfilesHelp = "What the bar starts when you move its switch to BUSY or CUSTOM.";
    public const string TimerSlotBusy = "BUSY";
    public const string TimerSlotCustom = "CUSTOM";
    public const string TimerEdit = "Edit";
    public const string TimerSave = "Save to bar";
    public const string TimerCancel = "Cancel";
    public const string TimerProfileSaved = "Saved. The {0} position now starts this timer.";
    public const string TimerProfileTitle = "Name";
    public const string TimerEditProfile = "Edit {0} position";
    public const string TimerPause = "Pause";
    public const string TimerResume = "Resume";
    public const string TimerSkip = "Skip";
    public const string TimerSkipToRest = "Skip to rest";
    public const string TimerSkipToWork = "Skip to work";
    public const string TimerRestartPhase = "Restart phase";
    public const string TimerAddTime = "+5 min";
    public const string TimerStop = "Stop";
    public const string TimerStopConfirm = "End the current session on the bar?";
    public const string TimerUntil = "until {0}";
    public const string TimerPaused = "Paused";
    public const string TimerPhaseWork = "WORK";
    public const string TimerPhaseRest = "REST";
    public const string TimerPhaseBusy = "BUSY";
    public const string TimerCycleOf = "Cycle {0} of {1}";
    public const string TimerLastPhase = "Last push";
    public const string TimerOpenEnded = "No countdown. Stop when you are done.";
    public const string TimerWorkDoneTitle = "Work {0} done";
    public const string TimerWorkDoneText = "Step away for a bit. Your rest is ready when you are.";
    public const string TimerStartRest = "Start rest";
    public const string TimerRestDoneTitle = "Rest is over";
    public const string TimerRestDoneText = "Back to it. Cycle {0} is waiting.";
    public const string TimerStartWork = "Start work";
    public const string TimerAllDoneTitle = "All done";
    public const string TimerAllDoneText = "You finished the whole session. Nice work.";
    public const string TimerFinish = "Finish";
    public const string TimerRestart = "Run it again";
    public const string TimerNotConfirmed = "The bar did not take that command. Its clock may be off.";
    public const string TimerClockWarning = "The bar's clock is {0} off. Timer commands may be ignored until it matches.";
    public const string TimerProfileSummarySimple = "{0} countdown";
    public const string TimerProfileSummaryInterval = "{0} work, {1} rest, {2} cycles";
    public const string TimerProfileSummaryInfinite = "Open-ended";
    public const string TimerProfileUnknown = "Not read yet";
    public const string TimerNoDevice = "Connect your bar to start a timer.";
    public const string Minutes = "min";

    // About
    public const string AboutTitle = "About";
    public const string AboutDevice = "This bar";
    public const string AboutApp = "This app";
    public const string AboutNoDevice = "Connect a bar to see its details.";
    public const string AboutName = "Name";
    public const string AboutModel = "Model";
    public const string AboutSerial = "Serial number";
    public const string AboutFirmware = "Firmware";
    public const string AboutApi = "API version";
    public const string AboutBranch = "Branch";
    public const string AboutBuildDate = "Build date";
    public const string AboutCommit = "Commit";
    public const string AboutUsbMac = "USB MAC";
    public const string AboutWifiMac = "Wi-Fi MAC";
    public const string AboutBleMac = "Bluetooth MAC";
    public const string AboutUptime = "Uptime";
    public const string AboutFront = "Front display";
    public const string AboutBack = "Back display";
    public const string AboutMatter = "Matter version";
    public const string AboutVersion = "Version";
    public const string AboutLicence = "Licence";
    public const string AboutSource = "Source";
    public const string AboutSourceText = "Free software: you may share and change it under the GPL.";
    public const string AboutNotices = "Third-party notices";
    public const string AboutNoticesText = "Fonts, icons and libraries this app builds on";
    public const string AboutLicenceView = "Licence text";
    public const string AboutLicenceViewText = "GNU General Public License, version 3 or later";
    public const string AboutTelemetry = "No telemetry, no accounts, no cloud. BarUnleashed only talks to your bar.";
    public const string AboutCopy = "Copy details";
    public const string AboutRuntime = "Runtime";

    // Tray
    public const string TrayOpen = "Open BarUnleashed";
    public const string TrayStart = "Start BUSY";
    public const string TrayPause = "Pause";
    public const string TrayResume = "Resume";
    public const string TraySkip = "Skip phase";
    public const string TrayStop = "Stop";
    public const string TrayQuit = "Quit";
    public const string TrayIdle = "BarUnleashed: ready";
    public const string TrayOffline = "BarUnleashed: no bar connected";
    public const string TrayRunning = "BarUnleashed: {0} left";
    public const string TrayPausedText = "BarUnleashed: paused, {0} left";
    public const string TrayInfinite = "BarUnleashed: busy";
    public const string TrayStillRunning = "BarUnleashed keeps running in the notification area.";
}
