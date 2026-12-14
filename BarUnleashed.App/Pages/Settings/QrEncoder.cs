// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;

namespace BarUnleashed.App.Pages.Settings;

public enum QrErrorLevel { Low, Medium, Quartile, High }

/// <summary>
/// Minimal QR Code model 2 encoder (ISO/IEC 18004): byte or alphanumeric mode, versions 1 to 10, automatic mask.
/// Enough for Matter setup payloads and short texts.
/// </summary>
public sealed class QrCode
{
    private const int MaxVersion = 10;
    private const string Alphanumeric = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";

    // Index [level, version]; level order L, M, Q, H.
    private static readonly int[,] EccPerBlock =
    {
        { 0, 7, 10, 15, 20, 26, 18, 20, 24, 30, 18 },
        { 0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26 },
        { 0, 13, 22, 18, 26, 18, 24, 18, 22, 20, 24 },
        { 0, 17, 28, 22, 16, 22, 28, 26, 26, 24, 28 },
    };

    private static readonly int[,] BlockCount =
    {
        { 0, 1, 1, 1, 1, 1, 2, 2, 2, 2, 4 },
        { 0, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5 },
        { 0, 1, 1, 2, 2, 4, 4, 6, 6, 8, 8 },
        { 0, 1, 1, 2, 4, 4, 4, 5, 6, 8, 8 },
    };

    private readonly bool[,] _dark;
    private readonly bool[,] _function;

    public int Size { get; }
    public int Version { get; }

    public bool this[int x, int y] => _dark[y, x];

    private QrCode(int version)
    {
        Version = version;
        Size = version * 4 + 17;
        _dark = new bool[Size, Size];
        _function = new bool[Size, Size];
    }

    public static QrCode Encode(string text, QrErrorLevel level = QrErrorLevel.Medium)
    {
        var alnum = text.All(c => Alphanumeric.Contains(c, StringComparison.Ordinal));
        var bytes = Encoding.UTF8.GetBytes(text);
        var lvl = (int)level;

        for (var v = 1; v <= MaxVersion; v++)
        {
            var capacityBits = DataCodewords(v, lvl) * 8;
            var bits = new BitBuffer();
            if (alnum)
            {
                bits.Append(0b0010, 4);
                bits.Append(text.Length, v <= 9 ? 9 : 11);
                for (var i = 0; i + 1 < text.Length; i += 2)
                    bits.Append(Alphanumeric.IndexOf(text[i], StringComparison.Ordinal) * 45 + Alphanumeric.IndexOf(text[i + 1], StringComparison.Ordinal), 11);
                if (text.Length % 2 == 1) bits.Append(Alphanumeric.IndexOf(text[^1], StringComparison.Ordinal), 6);
            }
            else
            {
                bits.Append(0b0100, 4);
                bits.Append(bytes.Length, v <= 9 ? 8 : 16);
                foreach (var b in bytes) bits.Append(b, 8);
            }
            if (bits.Count > capacityBits) continue;

            bits.Append(0, Math.Min(4, capacityBits - bits.Count));
            bits.Append(0, (8 - bits.Count % 8) % 8);
            for (var pad = 0xEC; bits.Count < capacityBits; pad ^= 0xEC ^ 0x11) bits.Append(pad, 8);

            var qr = new QrCode(v);
            qr.Build(bits.ToBytes(), lvl);
            return qr;
        }
        throw new ArgumentException("Text is too long for this QR encoder.", nameof(text));
    }

    private void Build(byte[] data, int level)
    {
        DrawFunctionPatterns(level);
        PlaceData(Interleave(data, level));

        var bestMask = 0;
        var bestPenalty = int.MaxValue;
        for (var m = 0; m < 8; m++)
        {
            ApplyMask(m);
            DrawFormat(level, m);
            var p = Penalty();
            if (p < bestPenalty) { bestPenalty = p; bestMask = m; }
            ApplyMask(m);
        }
        ApplyMask(bestMask);
        DrawFormat(level, bestMask);
    }

    private void Set(int x, int y, bool dark)
    {
        _dark[y, x] = dark;
        _function[y, x] = true;
    }

    private void DrawFunctionPatterns(int level)
    {
        for (var i = 0; i < Size; i++)
        {
            Set(6, i, i % 2 == 0);
            Set(i, 6, i % 2 == 0);
        }
        DrawFinder(3, 3);
        DrawFinder(Size - 4, 3);
        DrawFinder(3, Size - 4);

        var pos = AlignmentPositions();
        var n = pos.Length;
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
            {
                if ((i == 0 && j == 0) || (i == 0 && j == n - 1) || (i == n - 1 && j == 0)) continue;
                for (var dy = -2; dy <= 2; dy++)
                    for (var dx = -2; dx <= 2; dx++)
                        Set(pos[i] + dx, pos[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }

        DrawFormat(level, 0);
        if (Version >= 7)
        {
            var rem = Version;
            for (var i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            var bits = (Version << 12) | rem;
            for (var i = 0; i < 18; i++)
            {
                var bit = ((bits >> i) & 1) != 0;
                var a = Size - 11 + i % 3;
                var b = i / 3;
                Set(a, b, bit);
                Set(b, a, bit);
            }
        }
    }

    private void DrawFinder(int cx, int cy)
    {
        for (var dy = -4; dy <= 4; dy++)
            for (var dx = -4; dx <= 4; dx++)
            {
                int x = cx + dx, y = cy + dy;
                if (x < 0 || y < 0 || x >= Size || y >= Size) continue;
                var d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                Set(x, y, d != 2 && d != 4);
            }
    }

    private int[] AlignmentPositions()
    {
        if (Version == 1) return [];
        var count = Version / 7 + 2;
        var step = (Version * 4 + count * 2 + 1) / (count * 2 - 2) * 2;
        var result = new int[count];
        result[0] = 6;
        for (int i = count - 1, p = Size - 7; i >= 1; i--, p -= step) result[i] = p;
        return result;
    }

    private void DrawFormat(int level, int mask)
    {
        var levelBits = level switch { 0 => 1, 1 => 0, 2 => 3, _ => 2 };
        var data = (levelBits << 3) | mask;
        var rem = data;
        for (var i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        var bits = ((data << 10) | rem) ^ 0x5412;
        bool Bit(int i) => ((bits >> i) & 1) != 0;

        for (var i = 0; i <= 5; i++) Set(8, i, Bit(i));
        Set(8, 7, Bit(6));
        Set(8, 8, Bit(7));
        Set(7, 8, Bit(8));
        for (var i = 9; i < 15; i++) Set(14 - i, 8, Bit(i));
        for (var i = 0; i < 8; i++) Set(Size - 1 - i, 8, Bit(i));
        for (var i = 8; i < 15; i++) Set(8, Size - 15 + i, Bit(i));
        Set(8, Size - 8, true);
    }

    private static int RawDataModules(int v)
    {
        var r = (16 * v + 128) * v + 64;
        if (v >= 2)
        {
            var n = v / 7 + 2;
            r -= (25 * n - 10) * n - 55;
            if (v >= 7) r -= 36;
        }
        return r;
    }

    private static int DataCodewords(int v, int level) => RawDataModules(v) / 8 - EccPerBlock[level, v] * BlockCount[level, v];

    private byte[] Interleave(byte[] data, int level)
    {
        var blocks = BlockCount[level, Version];
        var eccLen = EccPerBlock[level, Version];
        var raw = RawDataModules(Version) / 8;
        var shortBlocks = blocks - raw % blocks;
        var shortLen = raw / blocks;
        var divisor = RsDivisor(eccLen);

        var all = new List<byte[]>();
        for (int i = 0, k = 0; i < blocks; i++)
        {
            var len = shortLen - eccLen + (i < shortBlocks ? 0 : 1);
            var dat = data.AsSpan(k, len).ToArray();
            k += len;
            var ecc = RsRemainder(dat, divisor);
            var block = new byte[shortLen + 1];
            dat.CopyTo(block, 0);
            ecc.CopyTo(block, shortLen + 1 - eccLen);
            all.Add(block);
        }

        var result = new List<byte>(raw);
        for (var i = 0; i < shortLen + 1; i++)
            for (var j = 0; j < all.Count; j++)
                if (i != shortLen - eccLen || j >= shortBlocks) result.Add(all[j][i]);
        return result.ToArray();
    }

    private static byte[] RsDivisor(int degree)
    {
        var r = new byte[degree];
        r[degree - 1] = 1;
        var root = 1;
        for (var i = 0; i < degree; i++)
        {
            for (var j = 0; j < degree; j++)
            {
                r[j] = GfMul(r[j], root);
                if (j + 1 < degree) r[j] ^= r[j + 1];
            }
            root = GfMul(root, 2);
        }
        return r;
    }

    private static byte[] RsRemainder(byte[] data, byte[] divisor)
    {
        var r = new byte[divisor.Length];
        foreach (var b in data)
        {
            var factor = b ^ r[0];
            Array.Copy(r, 1, r, 0, r.Length - 1);
            r[^1] = 0;
            for (var i = 0; i < r.Length; i++) r[i] ^= GfMul(divisor[i], factor);
        }
        return r;
    }

    private static byte GfMul(int x, int y)
    {
        var z = 0;
        for (var i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return (byte)z;
    }

    private void PlaceData(byte[] data)
    {
        var i = 0;
        for (var right = Size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (var vert = 0; vert < Size; vert++)
                for (var j = 0; j < 2; j++)
                {
                    var x = right - j;
                    var upward = ((right + 1) & 2) == 0;
                    var y = upward ? Size - 1 - vert : vert;
                    if (_function[y, x] || i >= data.Length * 8) continue;
                    _dark[y, x] = ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                    i++;
                }
        }
    }

    private void ApplyMask(int mask)
    {
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
            {
                if (_function[y, x]) continue;
                var flip = mask switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => (x / 3 + y / 2) % 2 == 0,
                    5 => x * y % 2 + x * y % 3 == 0,
                    6 => (x * y % 2 + x * y % 3) % 2 == 0,
                    _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
                };
                if (flip) _dark[y, x] = !_dark[y, x];
            }
    }

    private int Penalty()
    {
        var p = 0;
        for (var pass = 0; pass < 2; pass++)
            for (var a = 0; a < Size; a++)
            {
                var run = 0;
                var prev = false;
                var line = new bool[Size];
                for (var b = 0; b < Size; b++)
                {
                    var c = pass == 0 ? _dark[a, b] : _dark[b, a];
                    line[b] = c;
                    if (b > 0 && c == prev) run++;
                    else
                    {
                        if (run >= 5) p += 3 + run - 5;
                        run = 1;
                    }
                    prev = c;
                }
                if (run >= 5) p += 3 + run - 5;
                for (var b = 0; b + 7 <= Size; b++)
                    if (Finderlike(line, b)) p += 40;
            }

        var dark = 0;
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
            {
                if (_dark[y, x]) dark++;
                if (x + 1 < Size && y + 1 < Size)
                {
                    var c = _dark[y, x];
                    if (c == _dark[y, x + 1] && c == _dark[y + 1, x] && c == _dark[y + 1, x + 1]) p += 3;
                }
            }
        var total = Size * Size;
        var k = (Math.Abs(dark * 20 - total * 10) + total - 1) / total - 1;
        return p + Math.Max(0, k) * 10;
    }

    private static readonly bool[] FinderRun = [true, false, true, true, true, false, true];

    private static bool Finderlike(bool[] line, int start)
    {
        bool At(int i) => i >= 0 && i < line.Length && line[i];
        for (var i = 0; i < 7; i++)
            if (At(start + i) != FinderRun[i]) return false;
        var before = true;
        var after = true;
        for (var i = 1; i <= 4; i++)
        {
            if (At(start - i)) before = false;
            if (At(start + 6 + i)) after = false;
        }
        return before || after;
    }

    private sealed class BitBuffer
    {
        private readonly List<bool> _bits = [];
        public int Count => _bits.Count;

        public void Append(int value, int length)
        {
            for (var i = length - 1; i >= 0; i--) _bits.Add(((value >> i) & 1) != 0);
        }

        public byte[] ToBytes()
        {
            var r = new byte[(_bits.Count + 7) / 8];
            for (var i = 0; i < _bits.Count; i++)
                if (_bits[i]) r[i >> 3] |= (byte)(0x80 >> (i & 7));
            return r;
        }
    }
}
