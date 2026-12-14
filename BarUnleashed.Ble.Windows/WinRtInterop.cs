// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace BarUnleashed.Ble.Windows;

internal static class WinRtInterop
{
    public static byte[] ToBytes(IBuffer? buffer)
    {
        if (buffer is null || buffer.Length == 0) return [];
        using var reader = DataReader.FromBuffer(buffer);
        var bytes = new byte[buffer.Length];
        reader.ReadBytes(bytes);
        return bytes;
    }

    public static IBuffer ToBuffer(ReadOnlySpan<byte> bytes)
    {
        using var writer = new DataWriter();
        writer.WriteBytes(bytes.ToArray());
        return writer.DetachBuffer();
    }

    public static void ThrowIfFailed(GattCommunicationStatus status, byte? protocolError, string what)
    {
        if (BlePlatformErrors.FromGattStatus(status.ToString(), protocolError) is { } kind)
            throw new BleTransportException(kind, $"{what} failed: {status}{(protocolError is { } p ? $" (ATT error 0x{p:X2})" : "")}.");
    }

    /// <summary>Converts WinRT exceptions (COMException and friends) into BleTransportException.</summary>
    public static BleTransportException Map(Exception ex, string what) => ex switch
    {
        BleTransportException b => b,
        UnauthorizedAccessException => new BleTransportException(BleErrorKind.AccessDenied, $"{what}: {ex.Message}", ex),
        ObjectDisposedException => new BleTransportException(BleErrorKind.LinkLost, $"{what}: {ex.Message}", ex),
        _ when ex.HResult != 0 => new BleTransportException(BlePlatformErrors.FromHResult(ex.HResult), $"{what}: {ex.Message} (0x{ex.HResult:X8})", ex),
        _ => new BleTransportException(BleErrorKind.Unknown, $"{what}: {ex.Message}", ex),
    };

    public static bool IsWinRtFailure(Exception ex) =>
        ex is COMException or UnauthorizedAccessException or ObjectDisposedException or InvalidOperationException or ArgumentException;
}
