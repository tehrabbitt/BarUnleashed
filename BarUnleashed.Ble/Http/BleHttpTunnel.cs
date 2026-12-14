// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Diagnostics;
using System.Threading.Channels;

namespace BarUnleashed.Ble.Http;

public sealed class BleHttpTunnelOptions
{
    /// <summary>Longest silence after the request was written or since the last response bytes. Spec: 10 s.</summary>
    public TimeSpan RequestTimeout { get; init; } = BleConstants.RequestTimeout;

    public TimeSpan WriteTimeout { get; init; } = BleConstants.WriteAckTimeout;

    /// <summary>How long to wait until the Session characteristic reads zero after a reset.</summary>
    public TimeSpan ResetTimeout { get; init; } = TimeSpan.FromSeconds(5);

    public TimeSpan ResetPollInterval { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>Pause after a reset so the bar can reopen its loopback connection before the next request bytes arrive.</summary>
    public TimeSpan ResetSettleDelay { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Before a request, how long to wait until the Session counter shows that the bar closed the previous loopback
    /// connection. Bytes written earlier could reach the closing connection and be lost. If the counter stays behind, the session is reset.
    /// </summary>
    public TimeSpan PreviousCloseWait { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Poll interval of the Session counter while waiting for the end of a response without Content-Length.</summary>
    public TimeSpan CloseDetectInterval { get; init; } = TimeSpan.FromMilliseconds(300);

    /// <summary>How long a request waits for the link to come up when it is not connected.</summary>
    public TimeSpan ReadyTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Retry once after a timeout or an unreadable response, with a session reset in between (spec behaviour).</summary>
    public bool RetryOnce { get; init; } = true;

    /// <summary>When false, POST and PATCH are retried only if no response byte arrived.</summary>
    public bool RetryNonIdempotent { get; init; } = true;

    public long MaxRequestBytes { get; init; } = 1024 * 1024;

    public long MaxResponseBytes { get; init; } = 4 * 1024 * 1024;

    /// <summary>Paths (prefix match) that run without the response timeout, for example Wi-Fi connect.</summary>
    public IReadOnlyList<string> NoTimeoutPaths { get; init; } = ["/api/wifi/connect"];

    /// <summary>Reject POST /api/update (firmware upload) as unsupported over BLE.</summary>
    public bool BlockFirmwareUpload { get; init; } = true;
}

public sealed record BleTransferProgress(long BytesSent, long TotalBytes, long BytesReceived, long? ExpectedBytes);

/// <summary>
/// HTTP/1.1 over the Nordic UART characteristics: one request at a time in arrival order, request bytes written in
/// MTU sized chunks, response bytes collected from indications, Session counter checked before every request and
/// reset after errors. Use BleHttpHandler to put it under an HttpClient.
/// </summary>
public sealed class BleHttpTunnel : IAsyncDisposable
{
    private static readonly HashSet<string> Idempotent = new(StringComparer.OrdinalIgnoreCase) { "GET", "HEAD", "PUT", "DELETE", "OPTIONS", "TRACE" };

    private readonly IGattLink _link;
    private readonly AsyncFifoLock _lock = new();
    private readonly SemaphoreSlim _attachGate = new(1, 1);
    private readonly object _gate = new();
    private Channel<byte[]?> _rx = Channel.CreateUnbounded<byte[]?>(new UnboundedChannelOptions { SingleReader = true });
    private TaskCompletionSource _ready = NewTcs();
    private IAsyncDisposable? _subscription;
    private bool _attached;
    private bool _needsReset;
    private uint _local;
    private int _resetCount;
    private bool _disposed;

    public BleHttpTunnel(IGattLink link, BleHttpTunnelOptions? options = null)
    {
        _link = link ?? throw new ArgumentNullException(nameof(link));
        Options = options ?? new BleHttpTunnelOptions();
        _link.LinkLost += OnLinkLost;
    }

    public BleHttpTunnelOptions Options { get; }

    public IGattLink Link => _link;

    public bool IsAttached
    {
        get { lock (_gate) return _attached; }
    }

    public int ResetCount => Volatile.Read(ref _resetCount);

    public int PendingRequests => _lock.Waiting;

    internal uint LocalCount => _local;

    /// <summary>Raised for every chunk written and every chunk received of any request.</summary>
    public event EventHandler<BleTransferProgress>? TransferProgress;

    /// <summary>Short technical log lines (resets, retries, stray bytes). For a log view, not for the user.</summary>
    public event EventHandler<string>? Diagnostic;

    /// <summary>Subscribe to the TX indications. Call after every (re)connect of the link; idempotent while attached.</summary>
    public async Task AttachAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _attachGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsAttached) return;
            var old = _subscription;
            _subscription = null;
            if (old is not null)
            {
                try { await old.DisposeAsync().ConfigureAwait(false); } catch { }
            }
            var rx = Channel.CreateUnbounded<byte[]?>(new UnboundedChannelOptions { SingleReader = true });
            _subscription = await _link.SubscribeAsync(BleCharacteristics.TunnelTx, GattSubscriptionKind.Indicate,
                v => rx.Writer.TryWrite(v), cancellationToken).ConfigureAwait(false);
            TaskCompletionSource ready;
            lock (_gate)
            {
                _rx = rx;
                _attached = true;
                _local = 0;
                _needsReset = false;
                ready = _ready;
            }
            ready.TrySetResult();
        }
        finally
        {
            _attachGate.Release();
        }
    }

    public async Task DetachAsync()
    {
        IAsyncDisposable? sub;
        lock (_gate)
        {
            if (!_attached) return;
            MarkDetached();
            sub = _subscription;
            _subscription = null;
        }
        if (sub is not null)
        {
            try { await sub.DisposeAsync().ConfigureAwait(false); } catch { }
        }
    }

    /// <summary>Sends one serialized request and returns the parsed response. Throws BleTransportException on link and protocol failures.</summary>
    public async Task<ParsedHttpResponse> SendAsync(
        ReadOnlyMemory<byte> request,
        string method,
        string path,
        bool noTimeout = false,
        IProgress<BleTransferProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (request.Length > Options.MaxRequestBytes)
            throw new BleTransportException(BleErrorKind.TooLarge, $"Request of {request.Length} bytes exceeds the Bluetooth limit of {Options.MaxRequestBytes} bytes.");
        if (Options.BlockFirmwareUpload && method.Equals("POST", StringComparison.OrdinalIgnoreCase) && IsPath(path, "/api/update"))
            throw new BleTransportException(BleErrorKind.UnsupportedOverBle, "Firmware upload is not supported over Bluetooth.");
        noTimeout |= Options.NoTimeoutPaths.Any(p => IsPath(path, p));
        var isHead = method.Equals("HEAD", StringComparison.OrdinalIgnoreCase);
        var idempotent = Idempotent.Contains(method);

        using var _ = await _lock.AcquireAsync(cancellationToken).ConfigureAwait(false);
        for (var attempt = 0; ; attempt++)
        {
            await EnsureReadyAsync(cancellationToken).ConfigureAwait(false);
            var state = new AttemptState();
            try
            {
                return await ExchangeOnceAsync(request, isHead, noTimeout, progress, state, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                lock (_gate) _needsReset = true;
                throw;
            }
            catch (Exception ex) when (ex is TunnelRetryableException or HttpResponseFormatException)
            {
                lock (_gate) _needsReset = true;
                var mayRetry = Options.RetryOnce && attempt == 0 && (idempotent || Options.RetryNonIdempotent || state.ReceivedBytes == 0);
                Log($"{method} {path}: {ex.Message}{(mayRetry ? " Resetting session and retrying." : "")}");
                if (mayRetry) continue;
                throw ex is HttpResponseFormatException
                    ? new BleTransportException(BleErrorKind.ResponseInvalid, ex.Message, ex)
                    : new BleTransportException(BleErrorKind.Timeout, ex.Message, ex);
            }
            catch (BleTransportException)
            {
                lock (_gate) _needsReset = true;
                throw;
            }
        }
    }

    /// <summary>Writes zero to the Session characteristic and waits until the bar confirms. Normally automatic.</summary>
    public async Task ResetSessionAsync(CancellationToken cancellationToken = default)
    {
        using var _ = await _lock.AcquireAsync(cancellationToken).ConfigureAwait(false);
        await EnsureReadyAsync(cancellationToken).ConfigureAwait(false);
        await ResetUnlockedAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<uint> ReadSessionCounterAsync(CancellationToken cancellationToken = default)
    {
        var raw = await _link.ReadAsync(BleCharacteristics.TunnelSession, cancellationToken).ConfigureAwait(false);
        Span<byte> four = stackalloc byte[4];
        raw.AsSpan(0, Math.Min(4, raw.Length)).CopyTo(four);
        return BinaryPrimitives.ReadUInt32LittleEndian(four);
    }

    private async Task<ParsedHttpResponse> ExchangeOnceAsync(
        ReadOnlyMemory<byte> request, bool isHead, bool noTimeout, IProgress<BleTransferProgress>? progress, AttemptState state, CancellationToken ct)
    {
        bool reset;
        lock (_gate) reset = _needsReset;
        uint device = 0;
        if (!reset)
        {
            device = await ReadSessionCounterAsync(ct).ConfigureAwait(false);
            var waited = Stopwatch.StartNew();
            while (device < _local && waited.Elapsed < Options.PreviousCloseWait)
            {
                await Task.Delay(Options.ResetPollInterval, ct).ConfigureAwait(false);
                device = await ReadSessionCounterAsync(ct).ConfigureAwait(false);
            }
            if (_local < device)
            {
                Log($"Session counter {device} is ahead of local count {_local}.");
                reset = true;
            }
            else if (device < _local)
            {
                Log($"Session counter {device} stayed behind local count {_local}.");
                reset = true;
            }
        }
        if (reset) await ResetUnlockedAsync(ct).ConfigureAwait(false);
        _local++;

        var rx = CurrentRx();
        while (rx.Reader.TryRead(out var stale))
        {
            if (stale is null) throw new BleTransportException(BleErrorKind.LinkLost);
            Log($"Discarded {stale.Length} stray response bytes.");
        }

        var parser = new HttpResponseParser(isHead) { MaxBodyBytes = Options.MaxResponseBytes };
        var total = request.Length;
        var chunk = BleConstants.MaxValueSize(_link.MaxPduSize);
        for (var offset = 0; offset < total; offset += chunk)
        {
            chunk = BleConstants.MaxValueSize(_link.MaxPduSize);
            var len = Math.Min(chunk, total - offset);
            using var wcts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            wcts.CancelAfter(Options.WriteTimeout);
            try
            {
                await _link.WriteAsync(BleCharacteristics.TunnelRx, request.Slice(offset, len), wcts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new BleTransportException(BleErrorKind.Timeout, "Write to the bar was not acknowledged in time.");
            }
            state.SentBytes = offset + len;
            Report(progress, new BleTransferProgress(state.SentBytes, total, 0, null));
        }

        var sw = Stopwatch.StartNew();
        var lastActivity = sw.Elapsed;
        while (!parser.IsComplete)
        {
            var closeDelimited = parser.HeadersComplete && parser.Framing == HttpBodyFraming.UntilClose;
            var wait = closeDelimited ? Options.CloseDetectInterval
                : noTimeout ? Timeout.InfiniteTimeSpan
                : Options.RequestTimeout - (sw.Elapsed - lastActivity);
            if (wait != Timeout.InfiniteTimeSpan && wait < TimeSpan.Zero) wait = TimeSpan.Zero;
            var (got, item) = await TryReadAsync(rx, wait, ct).ConfigureAwait(false);
            if (got)
            {
                if (item is null) throw new BleTransportException(BleErrorKind.LinkLost);
                state.ReceivedBytes += item.Length;
                lastActivity = sw.Elapsed;
                parser.Feed(item);
                Report(progress, new BleTransferProgress(state.SentBytes, total, state.ReceivedBytes, parser.ExpectedBodyBytes));
                continue;
            }
            if (closeDelimited)
            {
                var c = await ReadSessionCounterAsync(ct).ConfigureAwait(false);
                if (c >= _local)
                {
                    await Task.Delay(Options.CloseDetectInterval, ct).ConfigureAwait(false);
                    while (rx.Reader.TryRead(out var tail))
                    {
                        if (tail is null) throw new BleTransportException(BleErrorKind.LinkLost);
                        state.ReceivedBytes += tail.Length;
                        parser.Feed(tail);
                    }
                    parser.CompleteAtClose();
                    break;
                }
                if (noTimeout || sw.Elapsed - lastActivity < Options.RequestTimeout) continue;
            }
            throw new TunnelRetryableException(state.ReceivedBytes == 0
                ? $"No response within {Options.RequestTimeout.TotalSeconds:0.#} s."
                : $"Response stalled after {state.ReceivedBytes} bytes.");
        }
        if (parser.ExcessBytes > 0)
        {
            Log($"{parser.ExcessBytes} bytes after the end of the response; session will be reset.");
            lock (_gate) _needsReset = true;
        }
        return parser.GetResponse();
    }

    private async Task ResetUnlockedAsync(CancellationToken ct)
    {
        await _link.WriteAsync(BleCharacteristics.TunnelSession, new byte[4], ct).ConfigureAwait(false);
        var sw = Stopwatch.StartNew();
        while (true)
        {
            if (await ReadSessionCounterAsync(ct).ConfigureAwait(false) == 0) break;
            if (sw.Elapsed > Options.ResetTimeout)
                throw new BleTransportException(BleErrorKind.Timeout, "The bar did not confirm the session reset.");
            await Task.Delay(Options.ResetPollInterval, ct).ConfigureAwait(false);
        }
        if (Options.ResetSettleDelay > TimeSpan.Zero) await Task.Delay(Options.ResetSettleDelay, ct).ConfigureAwait(false);
        var rx = CurrentRx();
        while (rx.Reader.TryRead(out var stale))
        {
            if (stale is null)
            {
                rx.Writer.TryWrite(null);
                throw new BleTransportException(BleErrorKind.LinkLost);
            }
        }
        lock (_gate) _needsReset = false;
        _local = 0;
        Interlocked.Increment(ref _resetCount);
        Log("Session reset.");
    }

    private async Task EnsureReadyAsync(CancellationToken ct)
    {
        Task ready;
        lock (_gate)
        {
            if (_attached) return;
            ready = _ready.Task;
        }
        if (_link.IsConnected)
        {
            await AttachAsync(ct).ConfigureAwait(false);
            return;
        }
        try
        {
            await ready.WaitAsync(Options.ReadyTimeout, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new BleTransportException(BleErrorKind.NotConnected);
        }
    }

    private static async Task<(bool, byte[]?)> TryReadAsync(Channel<byte[]?> rx, TimeSpan wait, CancellationToken ct)
    {
        if (rx.Reader.TryRead(out var now)) return (true, now);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (wait != Timeout.InfiniteTimeSpan) cts.CancelAfter(wait);
        try
        {
            if (!await rx.Reader.WaitToReadAsync(cts.Token).ConfigureAwait(false)) return (true, null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (false, null);
        }
        return rx.Reader.TryRead(out var item) ? (true, item) : (false, null);
    }

    private Channel<byte[]?> CurrentRx()
    {
        lock (_gate) return _rx;
    }

    private void OnLinkLost(object? sender, GattLinkLostEventArgs e)
    {
        lock (_gate)
        {
            if (!_attached) return;
            MarkDetached();
            _subscription = null;
        }
    }

    private void MarkDetached()
    {
        _attached = false;
        _rx.Writer.TryWrite(null);
        if (_ready.Task.IsCompleted) _ready = NewTcs();
    }

    private void Report(IProgress<BleTransferProgress>? progress, BleTransferProgress p)
    {
        progress?.Report(p);
        try { TransferProgress?.Invoke(this, p); } catch { }
    }

    private void Log(string text)
    {
        try { Diagnostic?.Invoke(this, text); } catch { }
    }

    private static bool IsPath(string path, string prefix) =>
        path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
        && (path.Length == prefix.Length || path[prefix.Length] is '?' or '/');

    private static TaskCompletionSource NewTcs() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _link.LinkLost -= OnLinkLost;
        await DetachAsync().ConfigureAwait(false);
        lock (_gate)
        {
            _rx.Writer.TryComplete();
            _ready.TrySetException(new ObjectDisposedException(nameof(BleHttpTunnel)));
        }
    }

    private sealed class AttemptState
    {
        public long SentBytes;
        public long ReceivedBytes;
    }

    private sealed class TunnelRetryableException(string message) : Exception(message);
}
