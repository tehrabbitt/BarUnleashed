// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Google.Protobuf;
using BSBState;

namespace BarUnleashed.Simulator;

public sealed class StateStreamHub
{
    public const int MaxClients = 4;
    public static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(100);
    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromMilliseconds(991);

    readonly DeviceState _state;
    readonly List<StreamClient> _clients = [];
    readonly object _gate = new();
    byte[]? _cachedFrame;
    long _cachedFrameAt;

    public StateStreamHub(DeviceState state)
    {
        _state = state;
        state.Changed += kind => { foreach (var c in Snapshot()) c.Notify(kind); };
        state.Sequential += update => { foreach (var c in Snapshot()) c.Enqueue(update); };
        state.Rebooting += () => { foreach (var c in Snapshot()) c.Abort(); };
    }

    public int ClientCount { get { lock (_gate) return _clients.Count; } }

    List<StreamClient> Snapshot() { lock (_gate) return [.. _clients]; }

    internal byte[] CurrentFrame()
    {
        long now = Environment.TickCount64;
        lock (_gate)
        {
            if (_cachedFrame != null && now - _cachedFrameAt < 50) return _cachedFrame;
        }
        byte[] frame;
        lock (_state.Sync) frame = Renderer.RenderFront(_state);
        lock (_gate)
        {
            _cachedFrame = frame;
            _cachedFrameAt = now;
        }
        return frame;
    }

    internal long NowMs() { lock (_state.Sync) return _state.NowMs; }

    internal StateUpdate? Build(StateKind kind) { lock (_state.Sync) return StateMessages.Build(_state, kind); }

    public async Task HandleAsync(HttpContext http)
    {
        if (!http.WebSockets.IsWebSocketRequest)
        {
            await ApiMiddleware.Write(http, Reply.BadRequest());
            return;
        }
        using var ws = await http.WebSockets.AcceptWebSocketAsync(new WebSocketAcceptContext
        {
            KeepAliveInterval = TimeSpan.FromSeconds(10),
            KeepAliveTimeout = TimeSpan.FromSeconds(10),
        });
        StreamClient? client = null;
        lock (_gate)
        {
            if (_clients.Count < MaxClients)
            {
                client = new StreamClient(this, ws);
                _clients.Add(client);
            }
        }
        if (client == null)
        {
            try
            {
                await ws.SendAsync(StateMessages.ResourceLimitError(NowMs()), WebSocketMessageType.Binary, true, http.RequestAborted);
                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "resource limit", http.RequestAborted);
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException) { }
            return;
        }
        try
        {
            await client.RunAsync(http.RequestAborted);
        }
        finally
        {
            lock (_gate) _clients.Remove(client);
        }
    }
}

internal sealed class StreamClient(StateStreamHub hub, WebSocket ws)
{
    readonly object _lock = new();
    readonly HashSet<StateKind> _pending = [];
    readonly Queue<StateUpdate> _events = new();
    readonly SemaphoreSlim _signal = new(0);
    readonly Queue<long> _sendTimes = new();
    bool _enabled;
    bool _sendAll;
    volatile bool _closeRequested;
    byte[]? _lastFrame;
    long _lastFrameAt;
    long _lastSendAt;

    public void Notify(StateKind kind)
    {
        lock (_lock)
        {
            if (!_enabled) return;
            _pending.Add(kind);
        }
        Wake();
    }

    public void Enqueue(StateUpdate update)
    {
        lock (_lock)
        {
            if (!_enabled) return;
            if (_events.Count >= 128) _events.Clear();
            _events.Enqueue(update);
        }
        Wake();
    }

    public void Abort()
    {
        try { ws.Abort(); } catch (ObjectDisposedException) { }
        Wake();
    }

    void Wake()
    {
        if (_signal.CurrentCount == 0) _signal.Release();
    }

    public async Task RunAsync(CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var receive = ReceiveLoop(cts.Token);
        try
        {
            await SendLoop(cts.Token);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException) { }
        finally
        {
            cts.Cancel();
            try { await receive; } catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException) { }
        }
    }

    async Task ReceiveLoop(CancellationToken ct)
    {
        var buf = new byte[4096];
        using var ms = new MemoryStream();
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var r = await ws.ReceiveAsync(buf, ct);
            if (r.MessageType == WebSocketMessageType.Close)
            {
                _closeRequested = true;
                Wake();
                return;
            }
            ms.Write(buf, 0, r.Count);
            if (ms.Length > 16 * 1024) ms.SetLength(0);
            if (!r.EndOfMessage) continue;
            var data = ms.ToArray();
            ms.SetLength(0);
            if (r.MessageType != WebSocketMessageType.Text) continue;
            if (Json.TryParse(data) is not JsonObject cmd) continue;
            lock (_lock)
            {
                if (Json.TryBool(cmd["enable"], out bool en))
                {
                    if (en && !_enabled) { _lastFrame = null; _lastSendAt = 0; }
                    _enabled = en;
                    if (!en) { _pending.Clear(); _events.Clear(); _sendAll = false; }
                }
                if (Json.Str(cmd["send"]) == "all" && _enabled) _sendAll = true;
            }
            Wake();
        }
    }

    async Task SendLoop(CancellationToken ct)
    {
        while (!_closeRequested && ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            await _signal.WaitAsync(StateStreamHub.FrameInterval, ct);
            if (_closeRequested) break;
            long now = Environment.TickCount64;
            while (_sendTimes.Count > 0 && now - _sendTimes.Peek() >= 1000) _sendTimes.Dequeue();
            if (_sendTimes.Count >= 11) continue;

            List<StateKind> kinds;
            List<StateUpdate> events;
            bool forceFrame;
            lock (_lock)
            {
                if (!_enabled) continue;
                forceFrame = _sendAll;
                if (_sendAll) foreach (var k in StateMessages.FullSnapshotKinds) _pending.Add(k);
                _sendAll = false;
                kinds = [.. _pending];
                _pending.Clear();
                events = [.. _events];
                _events.Clear();
            }

            var msg = new State();
            foreach (var k in kinds)
            {
                var u = hub.Build(k);
                if (u != null) msg.Updates.Add(u);
            }
            msg.Updates.AddRange(events);

            if (forceFrame || now - _lastFrameAt >= StateStreamHub.FrameInterval.TotalMilliseconds)
            {
                var frame = hub.CurrentFrame();
                if (forceFrame || _lastFrame == null || !frame.AsSpan().SequenceEqual(_lastFrame))
                {
                    msg.Updates.Add(StateMessages.FrontFrame(frame));
                    _lastFrame = frame;
                    _lastFrameAt = now;
                }
            }

            if (msg.Updates.Count == 0 && now - _lastSendAt < StateStreamHub.HeartbeatInterval.TotalMilliseconds) continue;
            msg.Timestamp = (ulong)hub.NowMs();
            await ws.SendAsync(msg.ToByteArray(), WebSocketMessageType.Binary, true, ct);
            _lastSendAt = now;
            _sendTimes.Enqueue(now);
        }
        if (_closeRequested && ws.State == WebSocketState.CloseReceived)
            await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, ct);
    }
}
