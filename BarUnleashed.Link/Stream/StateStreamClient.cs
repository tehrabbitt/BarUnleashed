// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace BarUnleashed.Link.Stream;

public enum StreamConnectionState
{
    Idle,
    Connecting,
    Connected,
    WaitingToReconnect,
    Stopped,
}

public enum StreamErrorKind
{
    /// <summary>The bar already has 4 live connections and refused this one.</summary>
    ClientLimit,
    /// <summary>The bar sent an error other than the client limit.</summary>
    DeviceError,
    /// <summary>HTTP 401 or 403 on the upgrade: missing or wrong token, or LAN access disabled.</summary>
    Unauthorized,
    ConnectFailed,
    ConnectionLost,
    /// <summary>No message (not even a heartbeat) within the silence timeout.</summary>
    Silence,
    DecodeFailed,
}

public sealed record StreamError(StreamErrorKind Kind, string Message, Exception? Exception = null, DeviceError? DeviceError = null);

public sealed class StreamConnectionStateChangedEventArgs(StreamConnectionState previous, StreamConnectionState current, TimeSpan? retryIn) : EventArgs
{
    public StreamConnectionState Previous { get; } = previous;
    public StreamConnectionState Current { get; } = current;
    public TimeSpan? RetryIn { get; } = retryIn;
}

public sealed class StateStreamOptions
{
    public required Uri BaseUri { get; init; }

    /// <summary>Access key or minted token. Only for LAN; leave null on USB.</summary>
    public string? Token { get; init; }

    /// <summary>Send {"send":"all"} after enabling, so all current values arrive at once.</summary>
    public bool RequestFullSnapshot { get; init; } = true;

    public IReadOnlyList<TimeSpan> ReconnectDelays { get; init; } =
        [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)];

    public TimeSpan SilenceTimeout { get; init; } = TimeSpan.FromSeconds(5);

    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>If set, all events are posted to this context (for example the UI thread). Otherwise they run on a pool thread.</summary>
    public SynchronizationContext? EventContext { get; init; }

    /// <summary>Override the byte source, for tests or for a future BLE transport.</summary>
    public Func<IStateStreamTransport>? TransportFactory { get; init; }
}

/// <summary>
/// Live state client for ws://host/api/status/ws. Call Start once; it connects, enables the stream,
/// decodes messages and reconnects with back-off until StopAsync or DisposeAsync.
/// </summary>
public sealed class StateStreamClient : IAsyncDisposable
{
    public const string ClientLimitMessage =
        "Too many live connections to this BUSY Bar. Close the web interface or another app.";

    private readonly StateStreamOptions _options;
    private readonly object _gate = new();
    private readonly List<Channel<StateChange>> _subscribers = [];
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private IStateStreamTransport? _transport;
    private StreamConnectionState _state = StreamConnectionState.Idle;
    private DeviceLiveState _current = DeviceLiveState.Empty;
    private bool _disposed;

    public StateStreamClient(StateStreamOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.BaseUri);
        if (options.ReconnectDelays.Count == 0) throw new ArgumentException("At least one reconnect delay is required.", nameof(options));
        _options = options;
    }

    public event EventHandler<StreamConnectionStateChangedEventArgs>? ConnectionStateChanged;

    /// <summary>Every decoded update, including frames and input.</summary>
    public event EventHandler<StateChange>? ChangeReceived;

    /// <summary>Raised after Current has been updated with one message worth of changes.</summary>
    public event EventHandler<DeviceLiveState>? StateUpdated;

    public event EventHandler<ScreenFrame>? FrameReceived;

    public event EventHandler<DeviceInput>? InputReceived;

    public event EventHandler<StreamError>? Error;

    /// <summary>Raised for every message including empty heartbeats, with the bar clock.</summary>
    public event EventHandler<DateTimeOffset>? Heartbeat;

    public StreamConnectionState ConnectionState
    {
        get { lock (_gate) return _state; }
    }

    /// <summary>Latest value of every state kind seen since Start. Reset on Start, kept across reconnects.</summary>
    public DeviceLiveState Current
    {
        get { lock (_gate) return _current; }
    }

    public Uri BaseUri => _options.BaseUri;

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_loop is not null && !_loop.IsCompleted) return;
            _current = DeviceLiveState.Empty;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _loop = Task.Run(() => RunAsync(token));
        }
    }

    public async Task StopAsync()
    {
        Task? loop;
        CancellationTokenSource? cts;
        lock (_gate)
        {
            loop = _loop;
            cts = _cts;
            _loop = null;
            _cts = null;
        }
        if (cts is null) return;
        cts.Cancel();
        if (loop is not null)
        {
            try { await loop.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        cts.Dispose();
        SetState(StreamConnectionState.Stopped, null);
    }

    /// <summary>Ask the bar for a complete snapshot of all state now. No effect when not connected.</summary>
    public async Task RequestFullSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var t = Volatile.Read(ref _transport);
        if (t is null || ConnectionState != StreamConnectionState.Connected) return;
        try
        {
            await t.SendTextAsync("{\"send\":\"all\"}", cancellationToken).ConfigureAwait(false);
        }
        catch (StreamTransportException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// Pull style access to the same updates. Each enumeration has its own buffer of 256 items; the oldest are dropped
    /// when a consumer falls behind. Ends when the token is cancelled or the client is disposed.
    /// </summary>
    public async IAsyncEnumerable<StateChange> ReadChangesAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var ch = Channel.CreateBounded<StateChange>(new BoundedChannelOptions(256)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _subscribers.Add(ch);
        }
        try
        {
            while (true)
            {
                bool more;
                try
                {
                    more = await ch.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    yield break;
                }
                if (!more) yield break;
                while (ch.Reader.TryRead(out var item)) yield return item;
            }
        }
        finally
        {
            lock (_gate) _subscribers.Remove(ch);
        }
    }

    public async ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        await StopAsync().ConfigureAwait(false);
        lock (_gate)
        {
            foreach (var s in _subscribers) s.Writer.TryComplete();
            _subscribers.Clear();
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var attempt = 0;
        while (!ct.IsCancellationRequested)
        {
            var receivedAny = false;
            var clientLimit = false;
            SetState(StreamConnectionState.Connecting, null);
            var transport = _options.TransportFactory?.Invoke() ?? new WebSocketStateStreamTransport(_options.BaseUri, _options.Token);
            try
            {
                using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    connectCts.CancelAfter(_options.ConnectTimeout);
                    try
                    {
                        await transport.ConnectAsync(connectCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        throw new StreamTransportException("Connection attempt timed out.");
                    }
                    var hello = _options.RequestFullSnapshot ? "{\"enable\":true,\"send\":\"all\"}" : "{\"enable\":true}";
                    await transport.SendTextAsync(hello, connectCts.Token).ConfigureAwait(false);
                }
                Volatile.Write(ref _transport, transport);

                while (!ct.IsCancellationRequested)
                {
                    byte[]? payload;
                    using (var rxCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        rxCts.CancelAfter(_options.SilenceTimeout);
                        try
                        {
                            payload = await transport.ReceiveAsync(rxCts.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                        {
                            Raise(Error, new StreamError(StreamErrorKind.Silence,
                                $"No data from the bar for {_options.SilenceTimeout.TotalSeconds:0.#} s."));
                            break;
                        }
                    }
                    if (payload is null)
                    {
                        if (!clientLimit) Raise(Error, new StreamError(StreamErrorKind.ConnectionLost, "The bar closed the live connection."));
                        break;
                    }

                    DecodedStateMessage msg;
                    try
                    {
                        msg = StateMessageDecoder.Decode(payload);
                    }
                    catch (InvalidDataException ex)
                    {
                        Raise(Error, new StreamError(StreamErrorKind.DecodeFailed, ex.Message, ex));
                        continue;
                    }

                    if (msg.Error is { } devErr)
                    {
                        if (devErr.IsClientLimit)
                        {
                            clientLimit = true;
                            Raise(Error, new StreamError(StreamErrorKind.ClientLimit, ClientLimitMessage, null, devErr));
                        }
                        else
                        {
                            Raise(Error, new StreamError(StreamErrorKind.DeviceError,
                                $"The bar reported {devErr.Cause} ({devErr.Severity}).", null, devErr));
                        }
                        if (devErr.Severity == DeviceErrorSeverity.Fatal) break;
                    }

                    if (!receivedAny && msg.Error is null)
                    {
                        receivedAny = true;
                        attempt = 0;
                        SetState(StreamConnectionState.Connected, null);
                    }
                    if (msg.SkippedUpdates > 0)
                        Raise(Error, new StreamError(StreamErrorKind.DecodeFailed, $"{msg.SkippedUpdates} update(s) could not be decoded."));
                    Dispatch(msg);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
            }
            catch (StreamTransportException ex)
            {
                var unauthorized = ex.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized;
                Raise(Error, new StreamError(
                    unauthorized ? StreamErrorKind.Unauthorized : receivedAny ? StreamErrorKind.ConnectionLost : StreamErrorKind.ConnectFailed,
                    ex.Message, ex));
            }
            catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or System.Net.WebSockets.WebSocketException or HttpRequestException)
            {
                Raise(Error, new StreamError(receivedAny ? StreamErrorKind.ConnectionLost : StreamErrorKind.ConnectFailed, ex.Message, ex));
            }
            finally
            {
                Volatile.Write(ref _transport, null);
                await transport.DisposeAsync().ConfigureAwait(false);
            }

            if (ct.IsCancellationRequested) break;

            var delays = _options.ReconnectDelays;
            var delay = clientLimit ? delays[^1] : delays[Math.Min(attempt, delays.Count - 1)];
            attempt++;
            SetState(StreamConnectionState.WaitingToReconnect, delay);
            try
            {
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void Dispatch(DecodedStateMessage msg)
    {
        DeviceLiveState snapshot;
        Channel<StateChange>[] subs;
        lock (_gate)
        {
            foreach (var c in msg.Changes) _current = _current.Apply(c);
            if (_current.DeviceTime is null || msg.DeviceTime > _current.DeviceTime)
                _current = _current with { DeviceTime = msg.DeviceTime };
            snapshot = _current;
            subs = _subscribers.ToArray();
        }

        Raise(Heartbeat, msg.DeviceTime);
        foreach (var c in msg.Changes)
        {
            foreach (var s in subs) s.Writer.TryWrite(c);
            Raise(ChangeReceived, c);
            switch (c)
            {
                case Stream.FrameReceived f:
                    Raise(FrameReceived, f.Frame);
                    break;
                case Stream.InputReceived i:
                    Raise(InputReceived, i.Input);
                    break;
            }
        }
        if (msg.Changes.Count > 0) Raise(StateUpdated, snapshot);
    }

    private void SetState(StreamConnectionState next, TimeSpan? retryIn)
    {
        StreamConnectionState prev;
        lock (_gate)
        {
            prev = _state;
            if (prev == next && retryIn is null) return;
            _state = next;
        }
        var args = new StreamConnectionStateChangedEventArgs(prev, next, retryIn);
        Raise(ConnectionStateChanged, args);
    }

    private void Raise<T>(EventHandler<T>? handler, T args)
    {
        if (handler is null) return;
        var ctx = _options.EventContext;
        if (ctx is not null)
        {
            ctx.Post(_ => Invoke(handler, args), null);
            return;
        }
        Invoke(handler, args);
    }

    private void Invoke<T>(EventHandler<T> handler, T args)
    {
        foreach (var d in handler.GetInvocationList())
        {
            try
            {
                ((EventHandler<T>)d)(this, args);
            }
            catch
            {
                // A faulty subscriber must not stop the stream.
            }
        }
    }
}
