// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Automation.Notifications;
using BarUnleashed.Core.Draw;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Automation.Tests;

public class RendererTests
{
    private static readonly RenderOptions O = new();

    private static RenderPlan R(BarNotification n) => NotificationRenderer.Render(n, O, 10);

    [Fact]
    public void Short_text_without_icon_is_centred_and_static()
    {
        var plan = R(new BarNotification { Text = "Hi" });
        Assert.Empty(plan.Draw.Validate());
        var t = plan.Draw.Elements.OfType<TextElement>().Single();
        Assert.Equal(DrawAlign.Center, t.Align);
        Assert.Equal(36, t.X);
        Assert.Null(t.ScrollRate);
        Assert.Equal(DrawFont.Bold, t.Font);
        var bg = plan.Draw.Elements.OfType<RectangleElement>().Single();
        Assert.Equal(72, bg.Width);
        Assert.Equal(16, bg.Height);
        Assert.Equal("#000000FF", bg.FillColors![0]);
    }

    [Fact]
    public void Long_text_scrolls_inside_the_text_area()
    {
        var plan = R(new BarNotification { Text = "This message is far too long for seventy two pixels", Icon = "info" });
        var t = plan.Draw.Elements.OfType<TextElement>().Single();
        Assert.Equal(16, t.X);
        Assert.Equal(72 - 16 - 1, t.Width);
        Assert.Equal(O.ScrollRate, t.ScrollRate);
        Assert.Equal(DrawAlign.MidLeft, t.Align);
    }

    [Fact]
    public void Static_style_clips_instead_of_scrolling()
    {
        var plan = R(new BarNotification { Text = "This message is far too long for the bar", Style = NotificationStyle.Static });
        var t = plan.Draw.Elements.OfType<TextElement>().Single();
        Assert.Null(t.ScrollRate);
        Assert.NotNull(t.Width);
    }

    [Fact]
    public void Scroll_style_forces_scrolling()
    {
        var t = R(new BarNotification { Text = "ok", Style = NotificationStyle.Scroll }).Draw.Elements.OfType<TextElement>().Single();
        Assert.NotNull(t.ScrollRate);
    }

    [Fact]
    public void Title_and_text_use_two_lines()
    {
        var plan = R(new BarNotification { Title = "CI", Text = "passed", Icon = "check", TitleColor = "#00FF00" });
        Assert.Empty(plan.Draw.Validate());
        var title = plan.Draw.Elements.OfType<TextElement>().Single(e => e.Id == NotificationRenderer.TitleId);
        var text = plan.Draw.Elements.OfType<TextElement>().Single(e => e.Id == NotificationRenderer.TextId);
        Assert.Equal(DrawFont.Small, title.Font);
        Assert.Equal(DrawFont.Normal, text.Font);
        Assert.True(title.Y < text.Y);
        Assert.Equal("#00FF00FF", title.Color);
        Assert.True(plan.Draw.Elements.Select(e => e.ZIndex).SequenceEqual(plan.Draw.Elements.Select(e => e.ZIndex).Order()));
    }

    [Fact]
    public void Transparent_background_draws_no_rectangle()
    {
        var plan = R(new BarNotification { Text = "x", Background = "transparent" });
        Assert.DoesNotContain(plan.Draw.Elements, e => e is RectangleElement);
    }

    [Fact]
    public void Unicode_is_folded_to_ascii()
    {
        Assert.Equal("Cafe - \"done\" ... ok", AsciiText.Fold("Caf\u00e9 \u2013 \u201cdone\u201d \u2026 ok"));
        Assert.Equal("a b", AsciiText.Fold("a\r\nb"));
        Assert.Equal("x ?", AsciiText.Fold("x \u4e2d"));
        Assert.Equal("ok", AsciiText.Fold("ok \U0001F600"));
        var t = R(new BarNotification { Text = "Gr\u00fc\u00dfe" }).Draw.Elements.OfType<TextElement>().Single();
        Assert.True(DrawRules.IsPrintableAscii(t.Text));
        Assert.Equal("Grusse", t.Text);
    }

    [Fact]
    public void Every_glyph_is_12_by_12_and_encodes_as_valid_xpm()
    {
        foreach (var (name, rows) in PixelGlyphs.All())
        {
            Assert.Equal(12, rows.Length);
            Assert.All(rows, r => Assert.Equal(12, r.Length));
            Assert.All(rows, r => Assert.True(r.All(c => c is '#' or '.'), name));
            var plan = R(new BarNotification { Icon = name });
            Assert.Empty(plan.Draw.Validate());
            var xpm = plan.Draw.Elements.OfType<XpmBitmapElement>().Single();
            Assert.StartsWith("! XPM2\n12 12 2 1", xpm.Data);
            Assert.Equal(30, xpm.X);
        }
    }

    [Fact]
    public void Image_is_scaled_uploaded_and_drawn_by_path()
    {
        var src = new PixelBuffer(64, 64);
        src.Clear(0, 128, 255, 255);
        var plan = R(new BarNotification { Text = "img", Image = "data:image/png;base64," + Convert.ToBase64String(PngEncoder.Encode(src)) });
        var up = Assert.Single(plan.Uploads);
        Assert.StartsWith("icon_", up.FileName);
        var decoded = PngDecoder.Decode(up.Content);
        Assert.Equal(16, decoded.Width);
        Assert.Equal(16, decoded.Height);
        Assert.Equal((0, 128, 255, 255), ((int)decoded.GetPixel(5, 5).R, (int)decoded.GetPixel(5, 5).G, (int)decoded.GetPixel(5, 5).B, (int)decoded.GetPixel(5, 5).A));
        Assert.Equal(up.FileName, plan.Draw.Elements.OfType<ImageElement>().Single().Path);
    }

    [Fact]
    public void Image_without_text_fills_the_display()
    {
        var src = new PixelBuffer(144, 32);
        var plan = R(new BarNotification { Image = Convert.ToBase64String(PngEncoder.Encode(src)) });
        var d = PngDecoder.Decode(plan.Uploads[0].Content);
        Assert.Equal((72, 16), (d.Width, d.Height));
    }

    [Fact]
    public void Back_text_led_sound_and_animation()
    {
        var plan = R(new BarNotification { Text = "x", BackText = "Owner side", Led = "#00FF00", Sound = "volume_change", Animation = "on_call" });
        Assert.Empty(plan.Draw.Validate());
        var back = plan.Draw.Elements.OfType<TextElement>().Single(e => e.Id == NotificationRenderer.BackId);
        Assert.Equal(DisplayTarget.Back, back.Display);
        Assert.Equal("#00FF00FF", plan.Draw.LedNotificationColor);
        Assert.Equal("shared/volume_change.snd", plan.SoundStockPath);
        var anim = plan.Draw.Elements.OfType<AnimationElement>().Single();
        Assert.Equal("shared/on_call_72x16.anim", anim.StockPath);
        Assert.True(anim.Loop);
        Assert.Null(R(new BarNotification { Text = "x", Sound = "none" }).SoundStockPath);
    }

    [Fact]
    public void Font_metrics_measure_known_strings()
    {
        Assert.Equal(0, FontMetrics.MeasureWidth("", DrawFont.Normal));
        Assert.True(FontMetrics.MeasureWidth("WWWW", DrawFont.Bold) > FontMetrics.MeasureWidth("iiii", DrawFont.Bold));
        Assert.True(FontMetrics.MeasureWidth("ON CALL", DrawFont.Bold) < 72);
        Assert.True(NotificationRenderer.NeedsScroll(new string('M', 20), DrawFont.Normal, 54));
    }

    [Fact]
    public void Colours_parse()
    {
        Assert.True(BarColor.TryParse("#FF5C16", out var c));
        Assert.Equal("#FF5C16FF", c.ToDeviceString());
        Assert.True(BarColor.TryParse("#11223344", out c));
        Assert.Equal(0x44, c.A);
        Assert.True(BarColor.TryParse("Orange", out c));
        Assert.Equal(BarColor.Accent, c);
        Assert.False(BarColor.TryParse("#GGGGGG", out _));
        Assert.False(BarColor.TryParse("red;", out _));
    }
}

public class PngDecoderTests
{
    [Theory]
    [InlineData(PngEncoder.ColorMode.Rgba)]
    [InlineData(PngEncoder.ColorMode.Rgb)]
    [InlineData(PngEncoder.ColorMode.Grey)]
    public void Round_trips_core_encoder(PngEncoder.ColorMode mode)
    {
        var src = new PixelBuffer(9, 5);
        for (var y = 0; y < 5; y++)
            for (var x = 0; x < 9; x++)
                src.SetPixel(x, y, (byte)(x * 20), (byte)(x * 20), (byte)(x * 20), 255);
        var back = PngDecoder.Decode(PngEncoder.Encode(src, mode));
        Assert.Equal(9, back.Width);
        Assert.Equal(src.GetPixel(4, 2).R, back.GetPixel(4, 2).R);
    }

    [Fact]
    public void Decodes_a_palette_png()
    {
        // 2x1, 1 bit palette: red, blue
        var png = BuildPalettePng();
        var img = PngDecoder.Decode(png);
        Assert.Equal((255, 0, 0), ((int)img.GetPixel(0, 0).R, (int)img.GetPixel(0, 0).G, (int)img.GetPixel(0, 0).B));
        Assert.Equal((0, 0, 255), ((int)img.GetPixel(1, 0).R, (int)img.GetPixel(1, 0).G, (int)img.GetPixel(1, 0).B));
    }

    [Fact]
    public void Rejects_bad_input()
    {
        Assert.Throws<ImageDecodeException>(() => PngDecoder.Decode([1, 2, 3]));
        Assert.Throws<ImageDecodeException>(() => PngDecoder.DecodeBase64("!!!"));
        Assert.Throws<ImageDecodeException>(() => PngDecoder.DecodeBase64("data:image/png,abc"));
        var big = PngEncoder.Encode(new PixelBuffer(1, 1));
        big[16] = 0x7F;
        Assert.Throws<ImageDecodeException>(() => PngDecoder.Decode(big));
    }

    [Fact]
    public void Scaler_keeps_aspect_ratio()
    {
        var s = ImageScaler.Fit(new PixelBuffer(100, 50), 16, 16);
        Assert.Equal((16, 8), (s.Width, s.Height));
        var up = ImageScaler.Fit(new PixelBuffer(2, 2), 16, 16);
        Assert.Equal((8, 8), (up.Width, up.Height));
    }

    private static byte[] BuildPalettePng()
    {
        var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        void Chunk(string type, byte[] data)
        {
            var len = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
            ms.Write(len);
            ms.Write(System.Text.Encoding.ASCII.GetBytes(type));
            ms.Write(data);
            ms.Write(new byte[4]);
        }
        Chunk("IHDR", [0, 0, 0, 2, 0, 0, 0, 1, 1, 3, 0, 0, 0]);
        Chunk("PLTE", [255, 0, 0, 0, 0, 255]);
        var raw = new byte[] { 0, 0b0100_0000 };
        var z = new MemoryStream();
        using (var zs = new System.IO.Compression.ZLibStream(z, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true)) zs.Write(raw);
        Chunk("IDAT", z.ToArray());
        Chunk("IEND", []);
        return ms.ToArray();
    }
}

public class SettingsTests
{
    [Fact]
    public void Round_trips_as_snake_case_json()
    {
        var s = new AutomationSettings();
        s.Server.Enabled = true;
        s.Server.AllowedOrigins.Add("http://localhost:3000");
        s.Notifications.TimerPolicy = TimerSessionPolicy.Drop;
        s.Adapters.Add(new Hooks.WebhookAdapterDefinition { Name = "mine", Template = new() { Text = "{{msg}}" } });
        var json = s.ToJson();
        Assert.Contains("\"allowed_origins\"", json);
        Assert.Contains("\"timer_policy\":\"Drop\"", json);
        Assert.Contains("\"require_token_on_loopback\"", json);
        var back = AutomationSettings.FromJson(json);
        Assert.True(back.Server.Enabled);
        Assert.Equal(TimerSessionPolicy.Drop, back.Notifications.TimerPolicy);
        Assert.Equal("mine", back.Adapters.Single().Name);
        Assert.Equal(2, back.Presence.Rules.Count);
    }

    [Fact]
    public void Normalize_clamps_unsafe_values()
    {
        var s = AutomationSettings.FromJson("""
            { "version": 0, "server": { "port": 80, "max_body_kb": 999999 },
              "notifications": { "draw_priority": 5, "application_name": "bad name!" },
              "presence": { "rules": [] } }
            """);
        Assert.Equal(AutomationSettings.CurrentVersion, s.Version);
        Assert.Equal(ServerSettings.DefaultPort, s.Server.Port);
        Assert.Equal(1024, s.Server.MaxBodyKb);
        Assert.Equal(11, s.Notifications.DrawPriority);
        Assert.Equal("barunleashed", s.Notifications.ApplicationName);
        Assert.NotEmpty(s.Presence.Rules);
        Assert.False(s.Server.AllowLan);
        Assert.False(s.Server.EnableTimerEndpoints);
    }
}
