// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Text;
using BarUnleashed.Ble;

namespace BarUnleashed.Ble.Tests;

/// <summary>Programmable device side of the tunnel for unit tests: collects request bytes and answers through a responder.</summary>
internal sealed class ScriptedGattLink : IGattLink
{
    private readonly object _gate = new();
    private readonly GattSubscriptionHub _hub;
    private readonly MemoryStream _rx = new();
    private uint _counter;
    private int _mtu;

    public ScriptedGattLink(int mtu = 240)
    {
        _mtu = mtu;
        _hub = new GattSubscriptionHub((_, _, _) => Task.CompletedTask, _ => Task.CompletedTask);
    }

    public string DeviceId => "02:00:00:00:00:99";
    public bool IsConnected { get; private set; }
    public int MaxPduSize => _mtu;
    public event EventHandler<GattLinkLostEventArgs>? LinkLost;
    public event EventHandler<int>? MaxPduSizeChanged;

    /// <summary>Returns the raw response for a complete request, or null to stay silent.</summary>
    public Func<string, int, byte[]?> Responder { get; set; } = (_, _) => Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nok");

    /// <summary>Sizes of consecutive indications; the last entry repeats. Null: MTU sized.</summary>
    public Func<int, IEnumerable<int>>? ChunkPattern { get; set; }

    public TimeSpan ResponseDelay { get; set; }
    public bool BumpCounterAfterResponse { get; set; } = true;

    public List<string> Requests { get; } = [];
    public List<int> WriteSizes { get; } = [];
    public int ResetWrites { get; private set; }
    public int CounterReads { get; private set; }
    private int _pending;
    public int Overlaps { get; private set; }

    public uint Counter
    {
        get { lock (_gate) return _counter; }
        set { lock (_gate) _counter = value; }
    }

    public Task ConnectAsync(CancellationToken cancellationToken)
    {
        IsConnected = true;
        return Task.CompletedTask;
    }

    public Task<IReadOnlySet<GattCharacteristicId>> DiscoverAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlySet<GattCharacteristicId>>(new HashSet<GattCharacteristicId>(BleCharacteristics.All));

    public Task<byte[]> ReadAsync(GattCharacteristicId characteristic, CancellationToken cancellationToken)
    {
        if (characteristic != BleCharacteristics.TunnelSession) return Task.FromResult(Array.Empty<byte>());
        CounterReads++;
        var b = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, Counter);
        return Task.FromResult(b);
    }

    public Task WriteAsync(GattCharacteristicId characteristic, ReadOnlyMemory<byte> value, CancellationToken cancellationToken)
    {
        if (!IsConnected) throw new BleTransportException(BleErrorKind.NotConnected);
        Assert.True(value.Length <= BleConstants.MaxValueSize(_mtu), $"write of {value.Length} at MTU {_mtu}");
        if (characteristic == BleCharacteristics.TunnelSession)
        {
            ResetWrites++;
            Counter = 0;
            lock (_gate) _rx.SetLength(0);
            return Task.CompletedTask;
        }
        WriteSizes.Add(value.Length);
        string? complete = null;
        lock (_gate)
        {
            _rx.Write(value.Span);
            var text = Encoding.Latin1.GetString(_rx.ToArray());
            var end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (end >= 0)
            {
                var len = 0;
                foreach (var line in text[..end].Split("\r\n"))
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) len = int.Parse(line[15..].Trim());
                if (text.Length >= end + 4 + len)
                {
                    complete = text[..(end + 4 + len)];
                    _rx.SetLength(0);
                }
            }
        }
        if (complete is not null)
        {
            Requests.Add(complete);
            var index = Requests.Count;
            if (Interlocked.Increment(ref _pending) > 1) Overlaps++;
            _ = Task.Run(() => RespondAsync(complete, index));
        }
        return Task.CompletedTask;
    }

    private async Task RespondAsync(string request, int index)
    {
        if (ResponseDelay > TimeSpan.Zero) await Task.Delay(ResponseDelay);
        var response = Responder(request, index);
        if (response is null) return;
        Interlocked.Decrement(ref _pending);
        await SendAsync(response);
        if (BumpCounterAfterResponse) lock (_gate) _counter++;
    }

    public async Task SendAsync(byte[] response)
    {
        var sizes = (ChunkPattern?.Invoke(response.Length) ?? [BleConstants.MaxValueSize(_mtu)]).ToList();
        var offset = 0;
        var i = 0;
        while (offset < response.Length)
        {
            var size = Math.Max(1, Math.Min(sizes[Math.Min(i, sizes.Count - 1)], response.Length - offset));
            _hub.Dispatch(BleCharacteristics.TunnelTx, response.AsSpan(offset, size).ToArray());
            offset += size;
            i++;
            await Task.Yield();
        }
    }

    public Task<IAsyncDisposable> SubscribeAsync(GattCharacteristicId characteristic, GattSubscriptionKind kind, Action<byte[]> onValue, CancellationToken cancellationToken) =>
        _hub.AddAsync(characteristic, kind, onValue, cancellationToken);

    public void Drop()
    {
        IsConnected = false;
        _hub.Clear();
        LinkLost?.Invoke(this, new GattLinkLostEventArgs("test"));
    }

    public Task DisconnectAsync()
    {
        Drop();
        return Task.CompletedTask;
    }

    public void ChangeMtu(int mtu)
    {
        _mtu = mtu;
        MaxPduSizeChanged?.Invoke(this, mtu);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public static byte[] Ok(string body, string? extraHeaders = null) =>
        Encoding.UTF8.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n{extraHeaders}Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}");
}
