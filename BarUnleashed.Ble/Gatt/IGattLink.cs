// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Ble;

public readonly record struct GattCharacteristicId(Guid Service, Guid Characteristic)
{
    public override string ToString() => $"{Service:D}/{Characteristic:D}";
}

public enum GattSubscriptionKind
{
    Notify,
    Indicate,
}

public sealed class GattLinkLostEventArgs(string reason, Exception? exception = null) : EventArgs
{
    public string Reason { get; } = reason;
    public Exception? Exception { get; } = exception;
}

/// <summary>
/// One GATT connection to one bar. Implementations: WinRtGattLink (Windows) and FakeGattLink (tests, simulator).
/// ConnectAsync may be called again after LinkLost. Subscriptions do not survive a reconnect: subscribe again after ConnectAsync.
/// Value callbacks run on a link thread, must be short and must not block.
/// </summary>
public interface IGattLink : IAsyncDisposable
{
    /// <summary>Display identifier, for example the Bluetooth address as text.</summary>
    string DeviceId { get; }

    bool IsConnected { get; }

    /// <summary>Negotiated ATT MTU (23 until negotiated). Values per write are at most BleConstants.MaxValueSize(MaxPduSize).</summary>
    int MaxPduSize { get; }

    event EventHandler<GattLinkLostEventArgs>? LinkLost;

    event EventHandler<int>? MaxPduSizeChanged;

    Task ConnectAsync(CancellationToken cancellationToken);

    /// <summary>Discovers services without cache and returns the characteristics that exist.</summary>
    Task<IReadOnlySet<GattCharacteristicId>> DiscoverAsync(CancellationToken cancellationToken);

    Task<byte[]> ReadAsync(GattCharacteristicId characteristic, CancellationToken cancellationToken);

    /// <summary>Write with response. The value must not exceed the current maximum value size.</summary>
    Task WriteAsync(GattCharacteristicId characteristic, ReadOnlyMemory<byte> value, CancellationToken cancellationToken);

    /// <summary>Enables notifications or indications. Dispose the result to unsubscribe.</summary>
    Task<IAsyncDisposable> SubscribeAsync(GattCharacteristicId characteristic, GattSubscriptionKind kind, Action<byte[]> onValue, CancellationToken cancellationToken);

    Task DisconnectAsync();
}
