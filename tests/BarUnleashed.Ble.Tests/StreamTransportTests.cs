// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Ble.Stream;
using BarUnleashed.Ble.Testing;
using BarUnleashed.Link.Proto;
using BarUnleashed.Link.Stream;
using Google.Protobuf;
using Frames = BarUnleashed.Link.Proto.Frames;

namespace BarUnleashed.Ble.Tests;

public class StreamTransportTests
{
    private static byte[] BrightnessMessage(uint level) => new State
    {
        Timestamp = 1_700_000_000_000,
        Updates = { new StateUpdate { Brightness = new Brightness { Manual = new BrightnessManual { Brightness = level }, ActualBrightness = level } } },
    }.ToByteArray();

    private static byte[] FrameMessage()
    {
        var data = new byte[72 * 16 * 3];
        new Random(5).NextBytes(data);
        return new State
        {
            Timestamp = 1_700_000_001_000,
            Updates = { new StateUpdate { Frame = new Frames.Frame { Width = 72, Height = 16, Data = ByteString.CopyFrom(data) } } },
        }.ToByteArray();
    }

    private static async Task<FakeGattLink> LinkAsync(int mtu = 240)
    {
        var link = new FakeGattLink(new FakeGattLinkOptions { ForwardStateStream = false, IncludeTunnelService = false, MaxPduSize = mtu });
        await link.ConnectAsync(default);
        return link;
    }

    [Fact]
    public async Task Transport_returns_reassembled_messages()
    {
        await using var link = await LinkAsync();
        await using var t = new BleStateStreamTransport(link);
        await t.ConnectAsync(default);
        var frame = FrameMessage();
        Assert.True(frame.Length > 3456);
        await link.PushStateMessageAsync(BrightnessMessage(10));
        await link.PushStateMessageAsync(frame);
        Assert.Equal(BrightnessMessage(10), await t.ReceiveAsync(default));
        Assert.Equal(frame, await t.ReceiveAsync(default));
        Assert.Equal(2, t.Reassembler.MessagesCompleted);
    }

    [Fact]
    public async Task Link_loss_ends_the_stream()
    {
        await using var link = await LinkAsync();
        await using var t = new BleStateStreamTransport(link);
        await t.ConnectAsync(default);
        link.SimulateLinkLoss();
        Assert.Null(await t.ReceiveAsync(default).AsTask().WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task Connect_fails_when_not_connected()
    {
        var link = new FakeGattLink(new FakeGattLinkOptions { ForwardStateStream = false });
        await using var t = new BleStateStreamTransport(link);
        await Assert.ThrowsAsync<StreamTransportException>(() => t.ConnectAsync(default));
    }

    [Fact]
    public async Task Broken_and_reordered_records_are_skipped()
    {
        await using var link = await LinkAsync();
        await using var t = new BleStateStreamTransport(link);
        await t.ConnectAsync(default);
        var frame = StateStreamChunker.Split(FrameMessage());
        await link.PushStateRecordAsync(frame[0]);
        await link.PushStateRecordAsync(frame[2]);
        await link.PushStateRecordAsync(frame[1]);
        await link.PushStateRecordAsync(new byte[4]);
        await link.PushStateMessageAsync(BrightnessMessage(77));
        Assert.Equal(BrightnessMessage(77), await t.ReceiveAsync(default).AsTask().WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.True(t.Reassembler.MessagesDropped >= 1);
    }

    [Fact]
    public async Task Small_mtu_truncation_drops_multi_chunk_messages()
    {
        await using var link = await LinkAsync(mtu: 185);
        await using var t = new BleStateStreamTransport(link);
        await t.ConnectAsync(default);
        await link.PushStateMessageAsync(FrameMessage());
        await Task.Delay(50);
        Assert.Equal(0, t.Reassembler.MessagesCompleted);
        Assert.True(t.Reassembler.ChunksRejected > 0);
    }

    [Fact]
    public async Task Send_all_triggers_primer_and_other_text_is_ignored()
    {
        Assert.True(BleStateStreamTransport.WantsSnapshot("{\"enable\":true,\"send\":\"all\"}"));
        Assert.False(BleStateStreamTransport.WantsSnapshot("{\"enable\":true}"));
        Assert.False(BleStateStreamTransport.WantsSnapshot("not json"));
        await using var link = await LinkAsync();
        await using var t = new BleStateStreamTransport(link);
        await t.ConnectAsync(default);
        await t.SendTextAsync("{\"enable\":true,\"send\":\"all\"}", default);
    }

    [Fact]
    public async Task State_stream_client_decodes_brightness_and_frames()
    {
        await using var link = await LinkAsync();
        await using var client = new StateStreamClient(new StateStreamOptions
        {
            BaseUri = new Uri("http://ble-bar.invalid/"),
            TransportFactory = () => new BleStateStreamTransport(link),
            SilenceTimeout = TimeSpan.FromSeconds(10),
        });
        var gotBrightness = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gotFrame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.StateUpdated += (_, s) => { if (s.Brightness?.ManualLevel is int l) gotBrightness.TrySetResult(l); };
        client.FrameReceived += (_, f) => { if (f.Image.Width == 72 && f.Image.Height == 16) gotFrame.TrySetResult(); };
        client.Start();
        for (var i = 0; i < 50 && client.ConnectionState != StreamConnectionState.Connecting; i++) await Task.Delay(10);
        await Task.Delay(100);
        await link.PushStateMessageAsync(BrightnessMessage(33));
        await link.PushStateMessageAsync(FrameMessage());
        Assert.Equal(33, await gotBrightness.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        await gotFrame.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(StreamConnectionState.Connected, client.ConnectionState);
    }
}
