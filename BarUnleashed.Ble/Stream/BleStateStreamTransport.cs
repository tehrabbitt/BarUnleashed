// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using System.Threading.Channels;
using BarUnleashed.Link.Stream;

namespace BarUnleashed.Ble.Stream;

public sealed class BleStateStreamTransportOptions
{
    /// <summary>Awaited by ConnectAsync until the GATT link is usable. Null: the link must already be connected.</summary>
    public Func<CancellationToken, Task>? WaitUntilReady { get; init; }

    /// <summary>Builds a synthetic full snapshot when StateStreamClient asks for "send all". Null: ignored.</summary>
    public BleSnapshotPrimer? Primer { get; init; }

    /// <summary>Complete messages buffered for a slow reader before the oldest are dropped.</summary>
    public int BufferedMessages { get; init; } = 64;
}

/// <summary>
/// IStateStreamTransport over the FFE1 notify characteristic. Plug into StateStreamClient with
/// StateStreamOptions.TransportFactory. ReceiveAsync returns null when the link is lost, which makes the client reconnect.
/// </summary>
public sealed class BleStateStreamTransport : IStateStreamTransport
{
    private readonly IGattLink _link;
    private readonly BleStateStreamTransportOptions _options;
    private readonly StateStreamReassembler _reassembler = new();
    private readonly Channel<byte[]> _messages;
    private readonly CancellationTokenSource _cts = new();
    private IAsyncDisposable? _subscription;
    private int _disposed;

    public BleStateStreamTransport(IGattLink link, BleStateStreamTransportOptions? options = null)
    {
        _link = link ?? throw new ArgumentNullException(nameof(link));
        _options = options ?? new BleStateStreamTransportOptions();
        _messages = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(Math.Max(1, _options.BufferedMessages))
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });
    }

    public StateStreamReassembler Reassembler => _reassembler;

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        try
        {
            if (_options.WaitUntilReady is { } wait) await wait(cancellationToken).ConfigureAwait(false);
            if (!_link.IsConnected) throw new BleTransportException(BleErrorKind.NotConnected);
            _link.LinkLost += OnLinkLost;
            _subscription = await _link.SubscribeAsync(BleCharacteristics.StreamTx, GattSubscriptionKind.Notify, OnRecord, cancellationToken).ConfigureAwait(false);
        }
        catch (BleTransportException ex)
        {
            throw new StreamTransportException(ex.Message, null, ex);
        }
    }

    public async ValueTask<byte[]?> ReceiveAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _messages.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (ChannelClosedException)
        {
            return null;
        }
    }

    /// <summary>The bar streams without commands. A "send":"all" request triggers the snapshot primer when one is configured.</summary>
    public Task SendTextAsync(string text, CancellationToken cancellationToken)
    {
        if (_options.Primer is { } primer && WantsSnapshot(text))
        {
            var token = _cts.Token;
            _ = Task.Run(async () =>
            {
                try
                {
                    var msg = await primer.BuildAsync(token).ConfigureAwait(false);
                    if (msg is not null) _messages.Writer.TryWrite(msg);
                }
                catch (OperationCanceledException) { }
                catch (Exception) { }
            }, CancellationToken.None);
        }
        return Task.CompletedTask;
    }

    internal static bool WantsSnapshot(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("send", out var s)
                && s.ValueKind == JsonValueKind.String
                && s.GetString() == "all";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private void OnRecord(byte[] record)
    {
        byte[]? message;
        lock (_reassembler) message = _reassembler.Push(record);
        if (message is not null) _messages.Writer.TryWrite(message);
    }

    private void OnLinkLost(object? sender, GattLinkLostEventArgs e) => _messages.Writer.TryComplete();

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _link.LinkLost -= OnLinkLost;
        _cts.Cancel();
        _messages.Writer.TryComplete();
        var sub = Interlocked.Exchange(ref _subscription, null);
        if (sub is not null && _link.IsConnected)
        {
            try { await sub.DisposeAsync().ConfigureAwait(false); } catch { }
        }
        _cts.Dispose();
    }
}
