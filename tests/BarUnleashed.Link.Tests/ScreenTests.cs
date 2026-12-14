// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Link.Screen;

namespace BarUnleashed.Link.Tests;

public class RunLengthTests
{
    [Fact]
    public void Decode_KnownVector_RepeatThenLiteral()
    {
        byte[] src = [0x03, 1, 2, 3, 0x82, 9, 8, 7, 6, 5, 4];
        var output = RunLength.Decode(src, 3);
        Assert.Equal(new byte[] { 1, 2, 3, 1, 2, 3, 1, 2, 3, 9, 8, 7, 6, 5, 4 }, output);
    }

    [Fact]
    public void Encode_KnownVector_MatchesDecodeVector()
    {
        byte[] raw = [1, 2, 3, 1, 2, 3, 1, 2, 3, 9, 8, 7, 6, 5, 4];
        Assert.Equal(new byte[] { 0x03, 1, 2, 3, 0x82, 9, 8, 7, 6, 5, 4 }, RunLength.Encode(raw, 3));
    }

    [Fact]
    public void Encode_UniformFrontFrame_SplitsRunsAt127()
    {
        var raw = new byte[72 * 16 * 3];
        var enc = RunLength.Encode(raw, 3);
        // 1152 blocks = 9 runs of 127 + one run of 9, 4 bytes each.
        Assert.Equal(40, enc.Length);
        Assert.Equal(127, enc[0]);
        Assert.Equal(9, enc[36]);
        Assert.Equal(raw, RunLength.Decode(enc, 3, raw.Length));
    }

    [Fact]
    public void Encode_LongLiteral_SplitsAt127()
    {
        var raw = new byte[200];
        for (var i = 0; i < raw.Length; i++) raw[i] = (byte)i;
        var enc = RunLength.Encode(raw, 1);
        Assert.Equal(0x80 | 127, enc[0]);
        Assert.Equal(0x80 | 73, enc[128]);
        Assert.Equal(raw, RunLength.Decode(enc, 1));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 3)]
    [InlineData(3, 42)]
    [InlineData(2, 7)]
    public void RoundTrip_RandomWithRuns(int blockSize, int seed)
    {
        var rnd = new Random(seed);
        var blocks = new List<byte>();
        while (blocks.Count < 3456)
        {
            var block = new byte[blockSize];
            rnd.NextBytes(block);
            var repeat = rnd.Next(4) == 0 ? rnd.Next(1, 300) : 1;
            for (var r = 0; r < repeat; r++) blocks.AddRange(block);
        }
        var raw = blocks.Take(3456 - 3456 % blockSize).ToArray();
        var enc = RunLength.Encode(raw, blockSize);
        Assert.Equal(raw, RunLength.Decode(enc, blockSize, raw.Length));
    }

    [Fact]
    public void Decode_SkipsZeroCountOpcodes()
    {
        Assert.Equal(new byte[] { 5, 5 }, RunLength.Decode([0x00, 0x80, 0x02, 5], 1));
    }

    [Fact]
    public void Decode_Truncated_Throws()
    {
        Assert.Throws<InvalidDataException>(() => RunLength.Decode([0x83, 1, 2, 3], 3));
        Assert.Throws<InvalidDataException>(() => RunLength.Decode([0x02, 1], 3));
    }

    [Fact]
    public void Decode_WrongLength_Throws()
    {
        Assert.Throws<InvalidDataException>(() => RunLength.Decode([0x02, 1, 2, 3], 3, 3456));
    }
}

public class FrameCodecTests
{
    private static ScreenImage Pattern(int w = 72, int h = 16)
    {
        var img = ScreenImage.CreateBlank(w, h);
        for (var x = 0; x < w; x++)
            img.SetPixel(x, 3, (byte)(x * 3), 0x40, 0xFF);
        img.SetPixel(0, 0, 0xFF, 0, 0);
        img.SetPixel(71, 15, 0, 0, 0xFF);
        return img;
    }

    [Fact]
    public void Rgb888_IsBgrOrder()
    {
        byte[] raw = [0x10, 0x20, 0x30];
        var img = FrameDecoder.Decode(FrameEncoding.Plain, FramePixelFormat.Rgb888, 1, 1, raw);
        Assert.Equal((0x30, 0x20, 0x10), ((int)img.GetPixel(0, 0).R, (int)img.GetPixel(0, 0).G, (int)img.GetPixel(0, 0).B));
        Assert.Equal(new byte[] { 0x10, 0x20, 0x30, 0xFF }, img.Bgra);
    }

    [Theory]
    [InlineData(FrameEncoding.Plain)]
    [InlineData(FrameEncoding.RunLength)]
    [InlineData(FrameEncoding.Deflate)]
    [InlineData(FrameEncoding.DeflateRunLength)]
    public void RoundTrip_AllEncodings(FrameEncoding encoding)
    {
        var img = Pattern();
        var enc = FrameEncoder.Encode(img, encoding);
        var back = FrameDecoder.Decode(enc.Encoding, enc.PixelFormat, enc.Width, enc.Height, enc.Data);
        Assert.True(img.ContentEquals(back));
    }

    [Fact]
    public void Encode_PicksRunLengthWhenSmaller_PlainOtherwise()
    {
        Assert.Equal(FrameEncoding.RunLength, FrameEncoder.Encode(ScreenImage.CreateBlank(72, 16)).Encoding);

        var noisy = ScreenImage.CreateBlank(72, 16);
        var rnd = new Random(1);
        for (var y = 0; y < 16; y++)
            for (var x = 0; x < 72; x++)
                noisy.SetPixel(x, y, (byte)rnd.Next(256), (byte)rnd.Next(256), (byte)rnd.Next(256));
        var enc = FrameEncoder.Encode(noisy);
        Assert.Equal(FrameEncoding.Plain, enc.Encoding);
        Assert.Equal(3456, enc.Data.Length);
    }

    [Fact]
    public void L4_LowNibbleFirst_ScaledBy17()
    {
        byte[] raw = [0xF0, 0x21];
        var img = FrameDecoder.Decode(FrameEncoding.Plain, FramePixelFormat.L4, 4, 1, raw);
        Assert.Equal(0, img.GetPixel(0, 0).R);
        Assert.Equal(255, img.GetPixel(1, 0).R);
        Assert.Equal(17, img.GetPixel(2, 0).R);
        Assert.Equal(34, img.GetPixel(3, 0).G);
    }

    [Fact]
    public void L4_RunLength_AcceptsBlockSizeTwoAndOne()
    {
        var raw = new byte[160 * 80 / 2];
        raw[0] = 0x0F;
        var b2 = RunLength.Encode(raw, 2);
        var b1 = RunLength.Encode(raw, 1);
        var i2 = FrameDecoder.Decode(FrameEncoding.RunLength, FramePixelFormat.L4, 160, 80, b2);
        var i1 = FrameDecoder.Decode(FrameEncoding.RunLength, FramePixelFormat.L4, 160, 80, b1);
        Assert.True(i1.ContentEquals(i2));
        Assert.Equal(255, i2.GetPixel(0, 0).R);
    }

    [Fact]
    public void Snapshot_Front_Base64WithWhitespace()
    {
        var img = Pattern();
        var b64 = ScreenSnapshotDecoder.Encode(img, DisplayKind.Front);
        var body = string.Join("\n", b64.Chunk(76).Select(c => new string(c))) + "\n";
        var back = ScreenSnapshotDecoder.Decode(body, DisplayKind.Front);
        Assert.Equal(72, back.Width);
        Assert.True(img.ContentEquals(back));
        Assert.Equal(3456, Convert.FromBase64String(b64).Length);
    }

    [Fact]
    public void Snapshot_Back_6400BytesL4()
    {
        var raw = new byte[6400];
        raw[0] = 0x0F;
        raw[6399] = 0xF0;
        var img = ScreenSnapshotDecoder.Decode(Convert.ToBase64String(raw), DisplayKind.Back);
        Assert.Equal((160, 80), (img.Width, img.Height));
        Assert.Equal(255, img.GetPixel(0, 0).R);
        Assert.Equal(0, img.GetPixel(1, 0).R);
        Assert.Equal(255, img.GetPixel(159, 79).R);
    }

    [Fact]
    public void Snapshot_InvalidBase64_Throws()
    {
        Assert.Throws<InvalidDataException>(() => ScreenSnapshotDecoder.Decode("not base64!", DisplayKind.Front));
    }

    [Fact]
    public void Snapshot_TooShort_Throws()
    {
        Assert.Throws<InvalidDataException>(() => ScreenSnapshotDecoder.Decode(Convert.ToBase64String(new byte[10]), DisplayKind.Front));
    }
}
