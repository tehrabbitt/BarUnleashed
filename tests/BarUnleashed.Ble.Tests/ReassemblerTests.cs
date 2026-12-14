// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using BarUnleashed.Ble.Stream;

namespace BarUnleashed.Ble.Tests;

public class ReassemblerTests
{
    private static byte[] Message(int length) => Enumerable.Range(0, length).Select(i => (byte)(i * 7 + 3)).ToArray();

    private static byte[] Record(int index, int count, int size, int length = BleConstants.StreamRecordSize)
    {
        var r = new byte[length];
        BinaryPrimitives.WriteUInt16LittleEndian(r, (ushort)index);
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(2), (ushort)count);
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(4), (ushort)size);
        return r;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(230)]
    [InlineData(231)]
    [InlineData(232)]
    [InlineData(462)]
    [InlineData(3500)]
    public void Chunker_and_reassembler_round_trip(int length)
    {
        var msg = Message(length);
        var records = StateStreamChunker.Split(msg);
        Assert.Equal((length + 230) / 231, records.Count);
        Assert.All(records, r => Assert.Equal(237, r.Length));
        var re = new StateStreamReassembler();
        byte[]? result = null;
        for (var i = 0; i < records.Count; i++)
        {
            result = re.Push(records[i]);
            if (i < records.Count - 1) Assert.Null(result);
        }
        Assert.Equal(msg, result);
    }

    [Fact]
    public void Empty_message_produces_no_records()
    {
        Assert.Empty(StateStreamChunker.Split([]));
    }

    [Fact]
    public void Out_of_order_chunk_drops_message_and_next_message_is_fine()
    {
        var a = StateStreamChunker.Split(Message(600));
        var b = StateStreamChunker.Split(Message(300));
        var re = new StateStreamReassembler();
        Assert.Null(re.Push(a[0]));
        Assert.Null(re.Push(a[2]));
        Assert.Null(re.Push(a[1]));
        Assert.Equal(1, re.MessagesDropped);
        Assert.Null(re.Push(b[0]));
        Assert.Equal(Message(300), re.Push(b[1]));
    }

    [Fact]
    public void Missing_chunk_then_new_start_recovers()
    {
        var a = StateStreamChunker.Split(Message(700));
        var b = StateStreamChunker.Split(Message(100));
        var re = new StateStreamReassembler();
        re.Push(a[0]);
        re.Push(a[1]);
        Assert.Equal(Message(100), re.Push(b[0]));
        Assert.Equal(1, re.MessagesDropped);
    }

    [Fact]
    public void Count_change_restarts()
    {
        var re = new StateStreamReassembler();
        re.Push(Record(0, 3, 231));
        Assert.Null(re.Push(Record(1, 2, 231)));
        Assert.False(re.InProgress);
    }

    [Fact]
    public void Chunk_without_start_is_ignored()
    {
        var re = new StateStreamReassembler();
        Assert.Null(re.Push(Record(1, 2, 10)));
        Assert.Equal(1, re.ChunksRejected);
        Assert.False(re.InProgress);
    }

    [Theory]
    [InlineData(0, 0, 10, 237)]
    [InlineData(2, 2, 10, 237)]
    [InlineData(0, 1, 232, 237)]
    [InlineData(0, 1, 100, 50)]
    [InlineData(0, 1, 0, 5)]
    public void Invalid_headers_are_rejected(int index, int count, int size, int length)
    {
        var re = new StateStreamReassembler();
        var rec = length < 6 ? new byte[length] : Record(index, count, size, length);
        Assert.Null(re.Push(rec));
        Assert.Equal(1, re.ChunksRejected);
    }

    [Fact]
    public void Invalid_chunk_mid_message_drops_partial()
    {
        var a = StateStreamChunker.Split(Message(500));
        var re = new StateStreamReassembler();
        re.Push(a[0]);
        re.Push(new byte[3]);
        Assert.Null(re.Push(a[1]));
        Assert.Null(re.Push(a[2]));
        Assert.Equal(1, re.MessagesDropped);
    }

    [Fact]
    public void Truncated_record_at_small_mtu_is_rejected()
    {
        var rec = StateStreamChunker.Split(Message(231))[0];
        var re = new StateStreamReassembler();
        Assert.Null(re.Push(rec[..20]));
        Assert.Equal(1, re.ChunksRejected);
    }

    [Fact]
    public void Short_payload_records_with_padding_are_trimmed()
    {
        var re = new StateStreamReassembler();
        var r = Record(0, 1, 3);
        r[6] = 1; r[7] = 2; r[8] = 3; r[9] = 99;
        Assert.Equal(new byte[] { 1, 2, 3 }, re.Push(r));
    }

    [Fact]
    public void Shorter_than_full_records_are_accepted_when_size_fits()
    {
        var re = new StateStreamReassembler();
        var r = Record(0, 1, 4, 10);
        Assert.Equal(4, re.Push(r)!.Length);
    }
}
