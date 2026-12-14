// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Ble;

public enum BleAdapterState
{
    Unknown,
    Ready,
    NoAdapter,
    NoLowEnergy,
    RadioOff,
    AccessDenied,
    NotSupportedOs,
}

public sealed record PairedBar(string PlatformId, ulong Address, string? Name, bool HasTunnelService)
{
    public string AddressText => BleAddress.Format(Address);
}

/// <summary>Everything platform specific the app needs for Bluetooth. Windows: WindowsBle.Platform. Simulator: SimulatedBlePlatform.</summary>
public interface IBlePlatform
{
    bool IsSupported { get; }

    Task<BleAdapterState> GetAdapterStateAsync(CancellationToken cancellationToken = default);

    IBleScanner CreateScanner();

    IGattLink CreateLink(ulong address);

    Task<IReadOnlyList<PairedBar>> ListPairedBarsAsync(CancellationToken cancellationToken = default);

    /// <summary>Pairs (Just Works, encryption). advertisedPairingMode: whether the last advertisement carried company id 0x0E29; improves the error when the bar is bonded elsewhere.</summary>
    Task PairAsync(ulong address, bool? advertisedPairingMode = null, CancellationToken cancellationToken = default);

    Task UnpairAsync(ulong address, CancellationToken cancellationToken = default);
}

/// <summary>Maps platform status names and codes to BleErrorKind. Pure functions so the mapping is testable off Windows.</summary>
public static class BlePlatformErrors
{
    public const int EAccessDenied = unchecked((int)0x80070005);
    public const int RoEClosed = unchecked((int)0x80000013);
    public const int ObjectDisposedHr = unchecked((int)0x80131622);
    public const int ErrorDeviceNotConnected = unchecked((int)0x8007048F);
    public const int ErrorNotFound = unchecked((int)0x80070490);
    public const int ErrorTimeout = unchecked((int)0x800705B4);
    public const int ErrorSemTimeout = unchecked((int)0x80070079);
    public const int AttInsufficientAuthentication = unchecked((int)0x80650005);
    public const int AttInsufficientEncryption = unchecked((int)0x8065000F);
    public const int AttInsufficientAuthorization = unchecked((int)0x80650008);

    /// <summary>Null means success. Names are those of Windows.Devices.Enumeration.DevicePairingResultStatus.</summary>
    public static BleErrorKind? FromPairingStatus(string status, bool? advertisedPairingMode = null) => status switch
    {
        "Paired" or "AlreadyPaired" => null,
        "PairingCanceled" => BleErrorKind.PairingCanceled,
        "AccessDenied" => BleErrorKind.AccessDenied,
        "RemoteDeviceHasAssociation" => BleErrorKind.BondedToAnotherHost,
        "NotReadyToPair" or "AuthenticationTimeout" or "HardwareFailure" =>
            advertisedPairingMode == false ? BleErrorKind.BondedToAnotherHost : BleErrorKind.Unreachable,
        "ConnectionRejected" or "AuthenticationFailure" or "AuthenticationNotAllowed" or "RejectedByHandler" or "TooManyConnections" or "ProtectionLevelCouldNotBeMet" =>
            advertisedPairingMode == false ? BleErrorKind.BondedToAnotherHost : BleErrorKind.PairingRejected,
        "NoSupportedProfiles" => BleErrorKind.ServiceMissing,
        _ => BleErrorKind.Unknown,
    };

    /// <summary>Names are those of GattCommunicationStatus; protocolError is the ATT error code when the status is ProtocolError.</summary>
    public static BleErrorKind? FromGattStatus(string status, byte? protocolError = null) => status switch
    {
        "Success" => null,
        "Unreachable" => BleErrorKind.Unreachable,
        "AccessDenied" => BleErrorKind.AccessDenied,
        "ProtocolError" => protocolError is 0x05 or 0x08 or 0x0F ? BleErrorKind.NotPaired : BleErrorKind.ProtocolError,
        _ => BleErrorKind.Unknown,
    };

    public static BleErrorKind FromHResult(int hr) => hr switch
    {
        EAccessDenied => BleErrorKind.AccessDenied,
        RoEClosed or ObjectDisposedHr => BleErrorKind.LinkLost,
        ErrorDeviceNotConnected or ErrorNotFound => BleErrorKind.Unreachable,
        ErrorTimeout or ErrorSemTimeout => BleErrorKind.Timeout,
        AttInsufficientAuthentication or AttInsufficientEncryption or AttInsufficientAuthorization => BleErrorKind.NotPaired,
        _ => BleErrorKind.Unknown,
    };

    /// <summary>Names are those of Windows.Devices.Bluetooth.BluetoothError (advertisement watcher Stopped event).</summary>
    public static BleErrorKind? FromWatcherError(string error) => error switch
    {
        "Success" => null,
        "RadioNotAvailable" => BleErrorKind.RadioOff,
        "ResourceInUse" => BleErrorKind.Unknown,
        "DeviceNotConnected" => BleErrorKind.Unreachable,
        "DisabledByPolicy" or "DisabledByUser" or "ConsentRequired" => BleErrorKind.AccessDenied,
        "NotSupported" or "TransportNotSupported" => BleErrorKind.NotSupported,
        _ => BleErrorKind.Unknown,
    };

    public static BleErrorKind FromAdapterState(BleAdapterState state) => state switch
    {
        BleAdapterState.NoAdapter => BleErrorKind.NoAdapter,
        BleAdapterState.NoLowEnergy or BleAdapterState.NotSupportedOs => BleErrorKind.NotSupported,
        BleAdapterState.RadioOff => BleErrorKind.RadioOff,
        BleAdapterState.AccessDenied => BleErrorKind.AccessDenied,
        _ => BleErrorKind.Unknown,
    };
}
