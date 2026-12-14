// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Ble;

public enum BleErrorKind
{
    Unknown,
    NoAdapter,
    RadioOff,
    NotSupported,
    AccessDenied,
    Unreachable,
    NotConnected,
    LinkLost,
    ServiceMissing,
    ProtocolError,
    Timeout,
    PairingRejected,
    PairingCanceled,
    BondedToAnotherHost,
    NotPaired,
    TooLarge,
    UnsupportedOverBle,
    ResponseInvalid,
}

public class BleTransportException : IOException
{
    public BleTransportException(BleErrorKind kind, string? message = null, Exception? inner = null)
        : base(message ?? BleErrorText.For(kind), inner) => Kind = kind;

    public BleErrorKind Kind { get; }

    /// <summary>Text suitable for the UI, independent of the technical message.</summary>
    public string FriendlyMessage => BleErrorText.For(Kind);
}

public static class BleErrorText
{
    public static string For(BleErrorKind kind) => kind switch
    {
        BleErrorKind.NoAdapter => "No Bluetooth adapter was found on this PC.",
        BleErrorKind.RadioOff => "Bluetooth is turned off. Turn it on in Windows settings.",
        BleErrorKind.NotSupported => "Bluetooth LE is not supported on this PC.",
        BleErrorKind.AccessDenied => "Windows denied access to Bluetooth. Check the privacy settings for Bluetooth and other devices.",
        BleErrorKind.Unreachable => "The BUSY Bar is out of range or switched off.",
        BleErrorKind.NotConnected => "The BUSY Bar is not connected over Bluetooth.",
        BleErrorKind.LinkLost => "The Bluetooth connection to the BUSY Bar was lost.",
        BleErrorKind.ServiceMissing => "This device does not offer the BUSY Bar Bluetooth services. Update the bar or check that Bluetooth is enabled on it.",
        BleErrorKind.ProtocolError => "The BUSY Bar rejected a Bluetooth operation.",
        BleErrorKind.Timeout => "The BUSY Bar did not answer over Bluetooth in time.",
        BleErrorKind.PairingRejected => "Pairing was rejected. Put the bar in pairing mode and try again.",
        BleErrorKind.PairingCanceled => "Pairing was canceled.",
        BleErrorKind.BondedToAnotherHost => "The bar is paired with another phone or computer. Remove that pairing on the bar first.",
        BleErrorKind.NotPaired => "The bar is not paired with this PC.",
        BleErrorKind.TooLarge => "This transfer is too large for Bluetooth. Use USB or Wi-Fi.",
        BleErrorKind.UnsupportedOverBle => "This action is not available over Bluetooth. Use USB or Wi-Fi.",
        BleErrorKind.ResponseInvalid => "The BUSY Bar sent an unreadable answer over Bluetooth.",
        _ => "A Bluetooth error occurred.",
    };
}
