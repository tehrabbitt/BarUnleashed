// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Link.Screen;

/// <summary>
/// Block run-length scheme of the frame stream. Opcode bit 7 set: literal run of n blocks follows.
/// Bit 7 clear: one block follows, repeated n times. n = opcode &amp; 0x7F, 1..127.
/// </summary>
public static class RunLength
{
    public const int MaxRun = 127;

    public static byte[] Decode(ReadOnlySpan<byte> source, int blockSize, int? expectedLength = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(blockSize);
        var output = new List<byte>(expectedLength ?? source.Length * 2);
        var i = 0;
        while (i < source.Length)
        {
            var op = source[i++];
            var n = op & 0x7F;
            if (n == 0) continue;
            if ((op & 0x80) != 0)
            {
                var len = n * blockSize;
                if (i + len > source.Length) throw new InvalidDataException("Run-length literal run is truncated.");
                foreach (var b in source.Slice(i, len)) output.Add(b);
                i += len;
            }
            else
            {
                if (i + blockSize > source.Length) throw new InvalidDataException("Run-length repeat block is truncated.");
                var block = source.Slice(i, blockSize);
                for (var k = 0; k < n; k++)
                    foreach (var b in block) output.Add(b);
                i += blockSize;
            }
        }
        if (expectedLength is int exp && output.Count != exp)
            throw new InvalidDataException($"Run-length output is {output.Count} bytes, expected {exp}.");
        return output.ToArray();
    }

    public static byte[] Encode(ReadOnlySpan<byte> data, int blockSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(blockSize);
        if (data.Length % blockSize != 0)
            throw new ArgumentException("Data length must be a multiple of the block size.", nameof(data));

        var blocks = data.Length / blockSize;
        var output = new List<byte>(data.Length + data.Length / 64 + 2);
        var literalStart = -1;

        void FlushLiterals(int end, ReadOnlySpan<byte> src)
        {
            while (literalStart >= 0 && literalStart < end)
            {
                var count = Math.Min(MaxRun, end - literalStart);
                output.Add((byte)(0x80 | count));
                foreach (var b in src.Slice(literalStart * blockSize, count * blockSize)) output.Add(b);
                literalStart += count;
            }
            literalStart = -1;
        }

        var idx = 0;
        while (idx < blocks)
        {
            var run = 1;
            var current = data.Slice(idx * blockSize, blockSize);
            while (idx + run < blocks && run < MaxRun && data.Slice((idx + run) * blockSize, blockSize).SequenceEqual(current))
                run++;

            if (run >= 2)
            {
                FlushLiterals(idx, data);
                output.Add((byte)run);
                foreach (var b in current) output.Add(b);
                idx += run;
            }
            else
            {
                if (literalStart < 0) literalStart = idx;
                idx++;
            }
        }
        FlushLiterals(blocks, data);
        return output.ToArray();
    }
}
