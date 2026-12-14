// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.App.Pages.Firmware;

public static class FirmwareStrings
{
    public const string Title = "Firmware";
    public const string Subtitle = "See what runs on the bar, keep it current, or install a bundle from a file.";

    public const string OfflineTitle = "No bar connected";
    public const string OfflineText = "Connect your BUSY Bar over USB to see its firmware and install updates.";
    public const string OfflineAction = "How to connect";

    public const string Installed = "INSTALLED";
    public const string UnknownVersion = "Unknown";
    public const string BuiltOn = "Built {0}";
    public const string ChipUpToDate = "Up to date";
    public const string ChipAvailable = "{0} available";
    public const string ChipNotChecked = "Not checked yet";
    public const string ChipCheckFailed = "Last check failed";
    public const string Check = "Check for updates";
    public const string Checking = "Checking";
    public const string UpdateNow = "Update to {0}";
    public const string WhatsNew = "What's new";
    public const string NoUpdate = "The bar runs the newest firmware.";
    public const string CheckFailed = "The bar could not reach the update server. Check its Wi-Fi and internet connection.";
    public const string NeedsWifiTitle = "The bar needs Wi-Fi for this";
    public const string NeedsWifiText = "Checking and updating happen on the bar itself, over its own Wi-Fi. You can still install a bundle from a file below.";
    public const string SetUpWifi = "Set up Wi-Fi";
    public const string SelfUpdateUnsupported = "This firmware cannot update itself. Install a bundle from a file instead.";

    public const string ChangelogTitle = "What's new in {0}";
    public const string ChangelogEmpty = "No release notes were published for this version.";

    public const string AutoTitle = "Automatic updates";
    public const string AutoHelp = "The bar installs new firmware on its own, overnight, while it has Wi-Fi.";
    public const string AutoToggle = "Update automatically";
    public const string AutoWindow = "Only between";
    public const string AutoWindowAnd = "and";
    public const string AutoWindowHelp = "Bar time. Pick hours when you are not using it.";
    public const string AutoSaved = "Auto-update settings saved";

    public const string FileTitle = "Install from a file";
    public const string FileHelp = "For offline updates or to go back to an older release. The bar checks the bundle signature itself.";
    public const string FileNone = "No bundle chosen";
    public const string FileNoneHelp = "A .tgz or .tar update bundle made for this bar.";
    public const string FileChoose = "Choose bundle";
    public const string FileChooseAnother = "Choose another";
    public const string FilePicker = "Choose a BUSY Bar firmware bundle";
    public const string FileTypes = "Firmware bundles";
    public const string FileHashing = "Calculating SHA-256";
    public const string FileSha = "SHA-256";
    public const string FileShaMatches = "Matches the published checksum";
    public const string FileShaMismatch = "Does not match the published checksum. Do not install this file.";
    public const string FileTooBig = "This file is larger than the 100 MB the bar accepts.";
    public const string FileEmpty = "This file is empty.";
    public const string FileInstall = "Install this file";
    public const string FileBleBlocked = "Firmware cannot be sent over Bluetooth. Connect the bar with its USB cable to install a file.";
    public const string FileWifiWarning = "You are connected over Wi-Fi. A dropped connection during the upload makes the update fail. USB is safer.";
    public const string FileWifiConfirmTitle = "Upload firmware over Wi-Fi?";
    public const string FileWifiConfirmText = "If the Wi-Fi link drops during the upload, the update fails and you have to start again. A USB cable is the safer choice.";
    public const string FileWifiConfirm = "Upload anyway";
    public const string Battery = "Battery {0}%";
    public const string BatteryCharging = "Battery {0}%, charging";
    public const string BatteryLow = "Battery {0}%. Charge the bar to at least 40% before updating.";

    public const string OnlineAction = "Look for firmware online from this PC";
    public const string OnlineHelp = "Downloads the public firmware list from update.busy.app. This is the only request BarUnleashed makes to the vendor, and only when you click.";
    public const string OnlineLoading = "Asking update.busy.app";
    public const string OnlineLatest = "Latest release for this bar: {0}";
    public const string OnlineSame = "Same as installed";
    public const string OnlineNewer = "Newer than installed";
    public const string OnlineOlder = "Older than installed";
    public const string OnlineNone = "No release for this bar's hardware was listed.";
    public const string OnlineFailed = "Could not load the firmware list: {0}";
    public const string OnlineDownload = "Download and use";
    public const string OnlineDownloading = "Downloading {0}";
    public const string OnlineSave = "Save the firmware bundle";
    public const string OnlineForeignHost = "The file is hosted outside update.busy.app, so BarUnleashed will not download it. Address: {0}";
    public const string OnlineNotes = "Release notes";

    public const string StagePreflight = "Getting ready";
    public const string StagePreflightText = "Checking battery and update status on the bar.";
    public const string StageUploading = "Sending firmware to the bar";
    public const string StageUploadingText = "{0} of {1}";
    public const string StageDownloading = "The bar is downloading {0}";
    public const string StageDownloadingText = "{0} of {1}";
    public const string StageInstalling = "Installing";
    public const string StageInstallingText = "The bar unpacks and prepares the new firmware. Its screen shows the progress.";
    public const string StageRebooting = "Waiting for the bar to restart";
    public const string StageRebootingText = "This can take up to five minutes. The bar reconnects by itself.";
    public const string DoNotUnplug = "Do not unplug the bar or close this app until it has restarted.";
    public const string Abort = "Cancel download";
    public const string Aborted = "Download cancelled. Nothing was installed.";

    public const string SuccessTitle = "Firmware updated";
    public const string SuccessText = "The bar now runs {0}.";
    public const string SuccessTextUnknown = "The bar restarted with the new firmware.";
    public const string Done = "Done";

    public const string FailTitle = "The update did not finish";
    public const string FailRetry = "Try again";
    public const string FailClose = "Close";
    public const string FailGuidance = "The bar keeps its current firmware when an update fails. Check the cable, keep the bar charged above 40% and try again.";
    public const string FailRebootTimeout = "The bar did not come back within six minutes. Look at its screen: if it shows an error, unplug it, plug it in again and retry.";
    public const string FailUploadDropped = "The connection dropped before the whole file was sent.";
    public const string FailNoReply = "The bar did not answer.";
    public const string FailBatteryLow = "The bar's battery is too low. Charge it to at least 40% and try again.";
    public const string FailBusy = "The bar is busy with another update. Wait a moment and try again.";
    public const string FailNotAvailable = "This version is no longer offered to the bar. Check for updates again.";
    public const string FailDevice = "The bar reported: {0}";
    public const string BannerTitle = "Firmware update in progress";

    public const string DetailsTitle = "Details";
    public const string DVersion = "Version";
    public const string DBranch = "Branch";
    public const string DBuild = "Build date";
    public const string DTarget = "Hardware target";
    public const string DCommit = "Commit";
    public const string DApi = "API version";
    public const string DIntercom = "Intercom";
    public const string DNwp = "Network processor";
    public const string DMatter = "Matter";
    public const string DSecurity = "Signature check";
    public const string DUptime = "Uptime";
    public const string DBoot = "Last start";
    public const string SecurityOn = "On";
    public const string SecurityOff = "Off";
}
