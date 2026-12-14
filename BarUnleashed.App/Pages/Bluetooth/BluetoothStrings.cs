// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.App.Pages.Bluetooth;

public static class BluetoothStrings
{
    public const string Title = "Bluetooth";
    public const string Subtitle = "Control your bar without a cable. Pair it once, then it connects by itself.";

    public const string StateReadyTitle = "Bluetooth is ready";
    public const string StateReadyText = "Looking for bars nearby.";
    public const string StateReadyIdleText = "Scanning is paused.";
    public const string StateOffTitle = "Bluetooth is off on this PC";
    public const string StateOffText = "Turn it on in Windows Settings, Bluetooth and devices. This page updates when it is back.";
    public const string StateNoAdapterTitle = "No Bluetooth adapter found";
    public const string StateNoAdapterText = "This PC has no Bluetooth radio, or its driver is missing. A small USB Bluetooth adapter works too.";
    public const string StateNoLeTitle = "This adapter cannot do Bluetooth LE";
    public const string StateNoLeText = "The bar uses Bluetooth Low Energy (version 4.0 or later). Use a newer adapter, or connect by USB.";
    public const string StateDeniedTitle = "Windows blocks Bluetooth for this app";
    public const string StateDeniedText = "Check Privacy and security, Other devices, and allow apps to use Bluetooth.";
    public const string StateUnsupportedTitle = "Bluetooth is not available here";
    public const string StateUnsupportedWindows = "Bluetooth needs Windows 10 version 2004 or later.";
    public const string StateUnsupportedBuild = "This build of BarUnleashed has no Bluetooth support. Use the Windows build to connect without a cable.";
    public const string StateUnknownTitle = "Bluetooth state unknown";
    public const string StateUnknownText = "Windows did not report the adapter state. Try again in a moment.";
    public const string CheckAgain = "Check again";
    public const string SimulatedNote = "Simulated Bluetooth: the bar below is the built-in simulator.";

    public const string ReadyTitle = "Get your bar ready";
    public const string ReadyStep1 = "On the bar, open Settings and turn Bluetooth on. The bar only shows up here while its own Bluetooth setting is on.";
    public const string ReadyStep2 = "If the bar was paired with a phone before, remove that pairing on the bar first. It accepts one paired device at a time.";
    public const string ReadyStep3 = "Keep the bar within a few metres of this PC and press Pair. No PIN is needed.";
    public const string BarBleOff = "Your bar's Bluetooth is off";
    public const string BarBleOffText = "Your bar is connected right now, so BarUnleashed can switch its Bluetooth on for you.";
    public const string BarBleOn = "Your bar's Bluetooth is on";
    public const string BarBleOnText = "It should appear in the list below within a few seconds.";
    public const string BarBleConnected = "Your bar is already connected over Bluetooth";
    public const string BarBleConnectedText = "It is linked to another device or to this PC. Remove other pairings on the bar if it does not show up here.";
    public const string TurnOnBarBle = "Turn on Bluetooth on the bar";
    public const string TurnedOn = "Bluetooth is on. The bar will show up in the list.";

    public const string Nearby = "Bars nearby";
    public const string NearbyHelp = "Bars in pairing mode are listed first.";
    public const string Scanning = "Scanning";
    public const string Rescan = "Scan again";
    public const string NothingFound = "No bar found yet. Check that Bluetooth is on on the bar and that it is close by.";
    public const string PairingMode = "Pairing mode";
    public const string Paired = "Paired";
    public const string Pair = "Pair";
    public const string Connect = "Connect";
    public const string Disconnect = "Disconnect";
    public const string ConnectedBadge = "Connected";
    public const string Forget = "Forget";
    public const string Cancel = "Cancel";
    public const string SignalStrong = "Strong signal";
    public const string SignalGood = "Good signal";
    public const string SignalWeak = "Weak signal";
    public const string UnnamedBar = "BUSY Bar";

    public const string PairedTitle = "Paired with this PC";
    public const string PairedHelp = "Paired bars reconnect by themselves when they are in range.";
    public const string NonePaired = "No bar is paired with this PC yet.";

    public const string StepPairing = "Pairing with {0}";
    public const string StepConnecting = "Connecting to {0}";
    public const string StateConnected = "Connected to {0}";
    public const string StateReconnecting = "Connection lost. Reconnecting to {0}";
    public const string StateReconnectingIn = "Connection lost. Trying again in {0} s";
    public const string StateFailed = "Could not stay connected to {0}";
    public const string ConnectedText = "Your bar is reachable over Bluetooth.";
    public const string UsbPreferred = "The bar is also connected by cable or Wi-Fi. BarUnleashed uses the faster link and keeps Bluetooth ready as a fallback.";
    public const string ConnectedDetail = "Serial {0}  |  API {1}  |  MTU {2}";

    public const string TruncatedTitle = "Live view may not work over this link";
    public const string TruncatedText = "Windows agreed on a smaller packet size (MTU {0}) than the bar needs (240). Settings and timers work, but the live mirror and instant updates may stay empty. Updating the Bluetooth driver can help.";

    public const string ErrorTitle = "That did not work";
    public const string HintBonded = "On the bar, open Settings, Bluetooth and remove the existing pairing, then try again.";
    public const string HintRejected = "Make sure the bar shows Pairing mode in the list. Turn its Bluetooth off and on to restart pairing.";
    public const string HintUnreachable = "Move the bar closer, check that it is switched on and that its Bluetooth is on.";
    public const string HintNotPaired = "Forget the bar below and pair it again.";
    public const string Dismiss = "Dismiss";

    public const string SlowerTitle = "Good to know";
    public const string SlowerText = "Bluetooth is slower than USB: changes take a second or two and the live mirror refreshes about once a second. Firmware updates need the USB cable or Wi-Fi.";

    public const string ForgetTitle = "Forget this bar?";
    public const string ForgetText = "Windows removes the pairing. The bar keeps its own side until you remove it there too, in Settings, Bluetooth on the bar.";
}
