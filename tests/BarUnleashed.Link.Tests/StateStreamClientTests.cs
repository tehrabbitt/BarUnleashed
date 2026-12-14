// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;
using System.Net.WebSockets;
using BarUnleashed.Link.Proto;
using BarUnleashed.Link.Screen;
using BarUnleashed.Link.Stream;

namespace BarUnleashed.Link.Tests;

public class StateStreamClientTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static StateStreamClient Client(Uri baseUri, string? token = null, TimeSpan? silence = null) => new(new StateStreamOptions
    {
        BaseUri = baseUri,
        Token = token,
        ReconnectDelays = [TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(100)],
        SilenceTimeout = silence ?? TimeSpan.FromSeconds(5),
        ConnectTimeout = TimeSpan.FromSeconds(3),
    });

    private static async Task Until(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + Wait;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Timed out waiting for " + what);
            await Task.Delay(20);
        }
    }

    [Fact]
    public void BuildUri_TokenOnlyWhenGiven()
    {
        Assert.Equal("ws://10.0.4.20/api/status/ws", WebSocketStateStreamTransport.BuildUri(new Uri("http://10.0.4.20"), null).ToString());
        Assert.Equal("ws://10.0.4.20/api/status/ws", WebSocketStateStreamTransport.BuildUri(new Uri("http://10.0.4.20/"), "").ToString());
        Assert.Equal("ws://192.0.2.5:8080/api/status/ws?x-api-token=ab%2Bc%2F1",
            WebSocketStateStreamTransport.BuildUri(new Uri("http://192.0.2.5:8080"), "ab+c/1").AbsoluteUri);
    }

    [Fact]
    public async Task Handshake_StateUpdate_AndScreenFrame()
    {
        await using var bar = await FakeBar.StartAsync();
        var image = ScreenImage.CreateBlank(72, 16);
        image.SetPixel(10, 4, 255, 128, 0);
        bar.Session = async (ws, _, ctx) =>
        {
            await bar.ReadCommandAsync(ws, ctx.RequestAborted);
            await FakeBar.SendAsync(ws, Messages.With(Messages.Name("Desk Bar"), new StateUpdate { AudioVolume = new AudioVolume { Volume = 30 } }));
            await FakeBar.SendAsync(ws, Messages.With(Messages.FrontFrame(image)));
            await FakeBar.SendAsync(ws, new State { Timestamp = Messages.Time + 1000 });
            await FakeBar.DrainUntilClosedAsync(ws, ctx.RequestAborted);
        };

        await using var client = Client(bar.BaseUri);
        var frames = new ConcurrentQueue<ScreenFrame>();
        var states = new ConcurrentQueue<StreamConnectionState>();
        var heartbeats = 0;
        client.FrameReceived += (_, f) => frames.Enqueue(f);
        client.ConnectionStateChanged += (_, e) => states.Enqueue(e.Current);
        client.Heartbeat += (_, _) => Interlocked.Increment(ref heartbeats);
        client.Start();

        await Until(() => frames.Count == 1 && Volatile.Read(ref heartbeats) >= 3, "frame and heartbeat");
        Assert.Equal("{\"enable\":true,\"send\":\"all\"}", Assert.Single(bar.ReceivedCommands));
        Assert.Equal(string.Empty, Assert.Single(bar.Queries));
        Assert.Equal(StreamConnectionState.Connected, client.ConnectionState);
        Assert.Equal("Desk Bar", client.Current.Name);
        Assert.Equal(30, client.Current.Volume);
        Assert.True(image.ContentEquals(client.Current.FrontFrame!.Image));
        Assert.True(image.ContentEquals(frames.Single().Image));
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds((long)Messages.Time + 1000), client.Current.DeviceTime);
        Assert.Equal([StreamConnectionState.Connecting, StreamConnectionState.Connected], states.ToArray());
    }

    [Fact]
    public async Task Token_IsSentAsQueryParameter()
    {
        await using var bar = await FakeBar.StartAsync();
        bar.Session = async (ws, _, ctx) =>
        {
            await bar.ReadCommandAsync(ws, ctx.RequestAborted);
            await FakeBar.SendAsync(ws, Messages.With(Messages.Name("x")));
            await FakeBar.DrainUntilClosedAsync(ws, ctx.RequestAborted);
        };
        await using var client = Client(bar.BaseUri, token: "Key1234");
        client.Start();
        await Until(() => client.ConnectionState == StreamConnectionState.Connected, "connected");
        Assert.Equal("?x-api-token=Key1234", Assert.Single(bar.Queries));
    }

    [Fact]
    public async Task ClientLimit_RaisesError_AndKeepsRetrying()
    {
        await using var bar = await FakeBar.StartAsync();
        bar.Session = async (ws, _, ctx) =>
        {
            await FakeBar.SendAsync(ws, Messages.ClientLimit());
            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, null, ctx.RequestAborted);
        };
        await using var client = Client(bar.BaseUri);
        var errors = new ConcurrentQueue<StreamError>();
        client.Error += (_, e) => errors.Enqueue(e);
        client.Start();

        await Until(() => bar.Connections >= 2 && errors.Count(e => e.Kind == StreamErrorKind.ClientLimit) >= 2, "two rejected attempts");
        var first = errors.First(e => e.Kind == StreamErrorKind.ClientLimit);
        Assert.Equal(StateStreamClient.ClientLimitMessage, first.Message);
        Assert.True(first.DeviceError!.IsClientLimit);
        Assert.DoesNotContain(errors, e => e.Kind == StreamErrorKind.ConnectionLost);
        Assert.NotEqual(StreamConnectionState.Connected, client.ConnectionState);
    }

    [Fact]
    public async Task Reconnects_AfterServerCloses_AndSendsHandshakeAgain()
    {
        await using var bar = await FakeBar.StartAsync();
        bar.Session = async (ws, index, ctx) =>
        {
            await bar.ReadCommandAsync(ws, ctx.RequestAborted);
            if (index == 1)
            {
                await FakeBar.SendAsync(ws, Messages.With(Messages.Name("first")));
                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, null, ctx.RequestAborted);
                return;
            }
            await FakeBar.SendAsync(ws, Messages.With(Messages.Name("second")));
            await FakeBar.DrainUntilClosedAsync(ws, ctx.RequestAborted);
        };
        await using var client = Client(bar.BaseUri);
        var states = new ConcurrentQueue<StreamConnectionState>();
        client.ConnectionStateChanged += (_, e) => states.Enqueue(e.Current);
        client.Start();

        await Until(() => client.Current.Name == "second" && client.ConnectionState == StreamConnectionState.Connected, "second session");
        Assert.Equal(2, bar.ReceivedCommands.Count);
        Assert.Contains(StreamConnectionState.WaitingToReconnect, states);
        Assert.Equal(2, states.Count(s => s == StreamConnectionState.Connected));
    }

    [Fact]
    public async Task Silence_TriggersReconnect()
    {
        await using var bar = await FakeBar.StartAsync();
        bar.Session = async (ws, _, ctx) =>
        {
            await bar.ReadCommandAsync(ws, ctx.RequestAborted);
            await FakeBar.SendAsync(ws, new State { Timestamp = Messages.Time });
            await FakeBar.DrainUntilClosedAsync(ws, ctx.RequestAborted);
        };
        await using var client = Client(bar.BaseUri, silence: TimeSpan.FromMilliseconds(400));
        var errors = new ConcurrentQueue<StreamError>();
        client.Error += (_, e) => errors.Enqueue(e);
        client.Start();
        await Until(() => bar.Connections >= 2, "reconnect after silence");
        Assert.Contains(errors, e => e.Kind == StreamErrorKind.Silence);
    }

    [Fact]
    public async Task ConnectFailure_IsReported_AndRetried()
    {
        var port = GetFreePort();
        await using var client = Client(new Uri($"http://127.0.0.1:{port}"));
        var errors = new ConcurrentQueue<StreamError>();
        client.Error += (_, e) => errors.Enqueue(e);
        client.Start();
        await Until(() => errors.Count(e => e.Kind == StreamErrorKind.ConnectFailed) >= 2, "two failed connects");
    }

    [Fact]
    public async Task Forbidden_IsReportedAsUnauthorized()
    {
        await using var bar = await FakeBar.StartAsync();
        bar.ForceStatus = 403;
        await using var client = Client(bar.BaseUri, token: "wrong");
        var errors = new ConcurrentQueue<StreamError>();
        client.Error += (_, e) => errors.Enqueue(e);
        client.Start();
        await Until(() => !errors.IsEmpty, "error");
        Assert.Equal(StreamErrorKind.Unauthorized, errors.First().Kind);
    }

    [Fact]
    public async Task ReadChangesAsync_AndDispose_EndCleanly()
    {
        await using var bar = await FakeBar.StartAsync();
        bar.Session = async (ws, _, ctx) =>
        {
            await bar.ReadCommandAsync(ws, ctx.RequestAborted);
            await FakeBar.SendAsync(ws, Messages.With(Messages.Name("n1"), new StateUpdate { AudioVolume = new AudioVolume { Volume = 7 } }));
            await FakeBar.DrainUntilClosedAsync(ws, ctx.RequestAborted);
        };
        var client = Client(bar.BaseUri);
        var received = new ConcurrentQueue<StateChange>();
        var subscribed = new TaskCompletionSource();
        var reader = Task.Run(async () =>
        {
            var e = client.ReadChangesAsync().GetAsyncEnumerator();
            var first = e.MoveNextAsync();
            subscribed.SetResult();
            if (await first)
            {
                received.Enqueue(e.Current);
                while (await e.MoveNextAsync()) received.Enqueue(e.Current);
            }
        });
        await subscribed.Task;
        await Task.Delay(50);
        client.Start();
        await Until(() => received.Count >= 2, "two changes");

        var sw = System.Diagnostics.Stopwatch.StartNew();
        await client.DisposeAsync();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3));
        Assert.Equal(StreamConnectionState.Stopped, client.ConnectionState);
        await reader.WaitAsync(Wait);
        Assert.IsType<NameChanged>(received.First());
        Assert.Throws<ObjectDisposedException>(() => client.Start());
    }

    [Fact]
    public async Task EventContext_ReceivesPostedEvents()
    {
        await using var bar = await FakeBar.StartAsync();
        bar.Session = async (ws, _, ctx) =>
        {
            await bar.ReadCommandAsync(ws, ctx.RequestAborted);
            await FakeBar.SendAsync(ws, Messages.With(Messages.Name("ctx")));
            await FakeBar.DrainUntilClosedAsync(ws, ctx.RequestAborted);
        };
        var context = new CountingContext();
        await using var client = new StateStreamClient(new StateStreamOptions { BaseUri = bar.BaseUri, EventContext = context });
        var names = new ConcurrentQueue<string>();
        client.ChangeReceived += (_, c) => { if (c is NameChanged n) names.Enqueue(n.Name); };
        client.Start();
        await Until(() => names.Contains("ctx"), "name via context");
        Assert.True(context.Posts > 0);
    }

    private sealed class CountingContext : SynchronizationContext
    {
        private int _posts;
        public int Posts => Volatile.Read(ref _posts);

        public override void Post(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref _posts);
            ThreadPool.QueueUserWorkItem(_ => d(state));
        }
    }

    internal static int GetFreePort()
    {
        var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        l.Start();
        var port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }
}
