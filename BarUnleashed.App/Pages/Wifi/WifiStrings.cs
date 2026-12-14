// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.App.Pages.Wifi;

public static class WifiStrings
{
    public const string PageTitle = "Wi-Fi";
    public const string HomeTile = "Put the bar on your network";
    public const string Subtitle = "Join a network so the bar can fetch updates and apps, and so you can control it without the cable.";

    public const string StatusConnected = "Connected";
    public const string StatusDisconnected = "Not on Wi-Fi";
    public const string StatusDisconnectedText = "Pick a network below. The bar supports 2.4 GHz networks only.";
    public const string StatusConnecting = "Connecting...";
    public const string StatusUnknown = "Checking Wi-Fi...";
    public const string StatusNoDevice = "No bar connected";
    public const string StatusNoDeviceText = "Connect the bar to set up its Wi-Fi.";
    public const string HowToConnect = "How to connect";
    public const string LabelIp = "IP address";
    public const string LabelSignal = "Signal";
    public const string LabelSecurity = "Security";
    public const string LabelChannel = "Channel";
    public const string LabelBssid = "Access point";
    public const string LabelIpMethod = "Addressing";
    public const string IpDhcp = "Automatic (DHCP)";
    public const string IpStatic = "Fixed address";
    public const string SignalExcellent = "Excellent";
    public const string SignalGood = "Good";
    public const string SignalFair = "Fair";
    public const string SignalWeak = "Weak";
    public const string Forget = "Forget network";
    public const string ForgetTitle = "Forget \"{0}\"?";
    public const string ForgetText = "The bar leaves this network and forgets its password. You can join again from the list.";
    public const string ForgetTextLan = "The bar leaves this network and forgets its password. You are connected to the bar over this Wi-Fi, so the app will lose the bar until you plug in USB.";
    public const string ForgetConfirm = "Forget";
    public const string Forgotten = "The bar left the network";

    public const string LanWarningTitle = "You are connected to this bar over Wi-Fi";
    public const string LanWarningText = "Changing or forgetting its network cuts this connection, and the app cannot follow the bar to a new network. Plug in the USB cable before you change anything here.";

    public const string NetworksTitle = "Networks";
    public const string NetworksHelp = "Networks the bar can see right now.";
    public const string Refresh = "Refresh";
    public const string Scanning = "Looking for networks...";
    public const string NoNetworks = "No networks found. Move the bar closer to the router and refresh.";
    public const string ScanWhileConnectedTitle = "The bar scans only while it is off Wi-Fi";
    public const string ScanWhileConnectedText = "To pick another network, the bar first has to leave \"{0}\". Leaving also forgets that network's password.";
    public const string ScanWhileConnectedAction = "Leave and scan";
    public const string ScanFailed = "The scan did not finish. Try again.";
    public const string Unsupported = "Not supported";
    public const string OpenNetwork = "Open";
    public const string OtherNetwork = "Other network...";
    public const string OtherNetworkHelp = "Join a hidden network by name";

    public const string SheetJoinTitle = "Join \"{0}\"";
    public const string SheetHiddenTitle = "Join a hidden network";
    public const string FieldName = "Network name";
    public const string FieldNamePlaceholder = "Exactly as set on the router";
    public const string FieldSecurity = "Security";
    public const string FieldPassword = "Password";
    public const string FieldPasswordPlaceholder = "Network password";
    public const string ShowPassword = "Show";
    public const string HidePassword = "Hide";
    public const string OpenNote = "This network has no password. Anyone nearby can see the bar's traffic.";
    public const string PasswordRuleWpa = "8 to 63 characters.";
    public const string PasswordRuleWep = "5 or 13 characters, or 10 or 26 hex digits.";
    public const string AdvancedIp = "Use a fixed IP address";
    public const string AdvancedIpHelp = "Only if your router does not hand out addresses, or you reserve one for the bar.";
    public const string FieldAddress = "IP address";
    public const string FieldMask = "Subnet mask";
    public const string FieldGateway = "Gateway";
    public const string InvalidIp = "Enter all three as IPv4 addresses, for example 192.168.1.50.";
    public const string Join = "Join";
    public const string Cancel = "Cancel";
    public const string Joining = "Joining the network. This can take up to a minute...";
    public const string Joined = "The bar joined {0}";
    public const string ErrWrongPassword = "Wrong password. Check it and try again.";
    public const string ErrNotFound = "The bar cannot see this network. Check the name and that it is a 2.4 GHz network in range.";
    public const string ErrDhcp = "The bar joined but did not get an IP address. Check the router, or use a fixed address.";
    public const string ErrTimeout = "The bar gave up waiting for the network. Try again closer to the router.";
    public const string ErrAlreadyConnected = "The bar is already on a network. Forget it first.";
    public const string ErrGeneric = "The bar could not join: {0}";
    public const string ErrLostConnection = "The connection to the bar dropped while it changed networks. Plug in USB to see the result.";
    public const string LanJoinWarning = "You are connected over Wi-Fi. Joining another network will cut this connection.";
}
