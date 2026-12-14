// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;

namespace BarUnleashed.Ble.Stream;

/// <summary>
/// Reassembles the chunked State messages of the FFE1 characteristic. Record layout: uint16 LE index, uint16 LE count,
/// uint16 LE valid size, payload. A message is accepted only when its chunks arrive complete and in order.
/// Not thread safe: feed from one thread or under a lock.
/// </summary>
public sealed class StateStreamReassembler
{
    private readonly List<byte[]> _parts = [];
    private int _expectedCount = -1;
    private int _nextIndex;
    private int _total;

    public long MessagesCompleted { get; private set; }
    public long ChunksRejected { get; private set; }
    public long MessagesDropped { get; private set; }

    public bool InProgress => _expectedCount > 0;

    /// <summary>Returns a complete message when this chunk finished one, else null.</summary>
    public byte[]? Push(ReadOnlySpan<byte> record)
    {
        if (!TryParseHeader(record, out var index, out var count, out var size))
        {
            ChunksRejected++;
            DropPartial();
            return null;
        }
        var start = index == 0;
        if (_expectedCount < 0)
        {
            if (!start)
            {
                ChunksRejected++;
                return null;
            }
            _expectedCount = count;
            _nextIndex = 0;
        }
        else if (count != _expectedCount || index != _nextIndex)
        {
            DropPartial();
            if (!start)
            {
                ChunksRejected++;
                return null;
            }
            _expectedCount = count;
            _nextIndex = 0;
        }

        _parts.Add(record.Slice(BleConstants.StreamHeaderSize, size).ToArray());
        _total += size;
        _nextIndex++;
        if (index != count - 1) return null;

        var message = new byte[_total];
        var offset = 0;
        foreach (var p in _parts)
        {
            p.CopyTo(message, offset);
            offset += p.Length;
        }
        Clear();
        MessagesCompleted++;
        return message;
    }

    public void Reset() => DropPartial();

    public static bool TryParseHeader(ReadOnlySpan<byte> record, out int index, out int count, out int size)
    {
        index = count = size = 0;
        if (record.Length < BleConstants.StreamHeaderSize) return false;
        index = BinaryPrimitives.ReadUInt16LittleEndian(record);
        count = BinaryPrimitives.ReadUInt16LittleEndian(record[2..]);
        size = BinaryPrimitives.ReadUInt16LittleEndian(record[4..]);
        return count != 0 && index < count && size <= record.Length - BleConstants.StreamHeaderSize;
    }

    private void DropPartial()
    {
        if (_expectedCount > 0) MessagesDropped++;
        Clear();
    }

    private void Clear()
    {
        _parts.Clear();
        _expectedCount = -1;
        _nextIndex = 0;
        _total = 0;
    }
}

/// <summary>Device side of the record format, as the firmware writes it. Used by FakeGattLink and tests.</summary>
public static class StateStreamChunker
{
    public static IReadOnlyList<byte[]> Split(ReadOnlySpan<byte> message, int recordSize = BleConstants.StreamRecordSize)
    {
        if (recordSize <= BleConstants.StreamHeaderSize) throw new ArgumentOutOfRangeException(nameof(recordSize));
        var payload = recordSize - BleConstants.StreamHeaderSize;
        var count = (message.Length + payload - 1) / payload;
        if (count > ushort.MaxValue) throw new ArgumentException("Message too large for the record format.", nameof(message));
        var result = new List<byte[]>(count);
        for (var i = 0; i < count; i++)
        {
            var part = message.Slice(i * payload, Math.Min(payload, message.Length - i * payload));
            var rec = new byte[recordSize];
            BinaryPrimitives.WriteUInt16LittleEndian(rec, (ushort)i);
            BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(2), (ushort)count);
            BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(4), (ushort)part.Length);
            part.CopyTo(rec.AsSpan(BleConstants.StreamHeaderSize));
            result.Add(rec);
        }
        return result;
    }
}
