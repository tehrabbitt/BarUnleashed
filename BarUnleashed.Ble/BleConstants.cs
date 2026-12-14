// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Ble;

public static class BleConstants
{
    public const ushort CompanyId = 0x0E29;
    public const ushort AdvertisedService16 = 0x308A;
    public const ushort Appearance = 0x0880;

    public const int MaxAttMtu = 240;
    public const int MinAttMtu = 23;
    public const int AttHeaderSize = 3;
    public const int MaxAttributeValue = 237;

    public const int StreamRecordSize = 237;
    public const int StreamHeaderSize = 6;
    public const int StreamPayloadSize = StreamRecordSize - StreamHeaderSize;

    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan WriteAckTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan StreamFrameInterval = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan StreamMaxPeriod = TimeSpan.FromSeconds(5);

    /// <summary>Largest attribute value usable at the given ATT MTU, capped at the firmware limit of 237.</summary>
    public static int MaxValueSize(int attMtu) => Math.Clamp(attMtu - AttHeaderSize, 1, MaxAttributeValue);

    public static Guid FromShort(ushort value) => new($"0000{value:X4}-0000-1000-8000-00805F9B34FB");
}

public static class BleUuids
{
    public static readonly Guid TunnelService = new("6E400001-B5A3-F393-E0A9-E50E24DCCA9E");
    public static readonly Guid TunnelRx = new("6E400002-B5A3-F393-E0A9-E50E24DCCA9E");
    public static readonly Guid TunnelTx = new("6E400003-B5A3-F393-E0A9-E50E24DCCA9E");
    public static readonly Guid TunnelSession = new("6E400004-B5A3-F393-E0A9-E50E24DCCA9E");

    public static readonly Guid StreamService = BleConstants.FromShort(0xFFE0);
    public static readonly Guid StreamTx = BleConstants.FromShort(0xFFE1);
    public static readonly Guid StreamRx = BleConstants.FromShort(0xFFE2);

    public static readonly Guid GenericAccess = BleConstants.FromShort(0x1800);
    public static readonly Guid DeviceName = BleConstants.FromShort(0x2A00);
    public static readonly Guid DeviceInformation = BleConstants.FromShort(0x180A);
    public static readonly Guid SerialNumber = BleConstants.FromShort(0x2A25);
    public static readonly Guid HardwareRevision = BleConstants.FromShort(0x2A27);
    public static readonly Guid SoftwareRevision = BleConstants.FromShort(0x2A26);
    public static readonly Guid Battery = BleConstants.FromShort(0x180F);
    public static readonly Guid BatteryLevel = BleConstants.FromShort(0x2A19);
    public static readonly Guid BatteryStatus = BleConstants.FromShort(0x2BED);

    public static readonly Guid AdvertisedService = BleConstants.FromShort(BleConstants.AdvertisedService16);
}

public static class BleCharacteristics
{
    public static readonly GattCharacteristicId TunnelRx = new(BleUuids.TunnelService, BleUuids.TunnelRx);
    public static readonly GattCharacteristicId TunnelTx = new(BleUuids.TunnelService, BleUuids.TunnelTx);
    public static readonly GattCharacteristicId TunnelSession = new(BleUuids.TunnelService, BleUuids.TunnelSession);
    public static readonly GattCharacteristicId StreamTx = new(BleUuids.StreamService, BleUuids.StreamTx);
    public static readonly GattCharacteristicId StreamRx = new(BleUuids.StreamService, BleUuids.StreamRx);
    public static readonly GattCharacteristicId DeviceName = new(BleUuids.GenericAccess, BleUuids.DeviceName);
    public static readonly GattCharacteristicId SerialNumber = new(BleUuids.DeviceInformation, BleUuids.SerialNumber);
    public static readonly GattCharacteristicId HardwareRevision = new(BleUuids.DeviceInformation, BleUuids.HardwareRevision);
    public static readonly GattCharacteristicId SoftwareRevision = new(BleUuids.DeviceInformation, BleUuids.SoftwareRevision);
    public static readonly GattCharacteristicId BatteryLevel = new(BleUuids.Battery, BleUuids.BatteryLevel);
    public static readonly GattCharacteristicId BatteryStatus = new(BleUuids.Battery, BleUuids.BatteryStatus);

    /// <summary>Characteristics without which the HTTP tunnel cannot work.</summary>
    public static readonly IReadOnlyList<GattCharacteristicId> RequiredForTunnel = [TunnelRx, TunnelTx, TunnelSession];

    /// <summary>All characteristics the client may use. Discovery asks for these.</summary>
    public static readonly IReadOnlyList<GattCharacteristicId> All =
        [TunnelRx, TunnelTx, TunnelSession, StreamTx, DeviceName, SerialNumber, HardwareRevision, SoftwareRevision, BatteryLevel, BatteryStatus];
}
