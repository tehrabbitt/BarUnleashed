// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace BarUnleashed.App.Controls;

/// <summary>The small Rabbit-Labs rabbit drawn next to the product name. Original artwork.</summary>
public sealed class RabbitGlyph : Control
{
    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<RabbitGlyph, IBrush?>(nameof(Foreground), new ImmutableSolidColorBrush(Color.Parse("#8A2BE2")));

    public static readonly StyledProperty<IBrush?> EyeProperty =
        AvaloniaProperty.Register<RabbitGlyph, IBrush?>(nameof(Eye), new ImmutableSolidColorBrush(Color.Parse("#212121")));

    private static readonly Geometry Body = Geometry.Parse("F1 M7.25,1.17 A2.1,5.6 -14 1 1 9.95,12.03 A2.1,5.6 -14 1 1 7.25,1.17 Z M16.02,0.19 A2.1,5.9 10 1 1 13.98,11.81 A2.1,5.9 10 1 1 16.02,0.19 Z M5.60,15.60 A6.4,6.4 0 1 1 18.40,15.60 A6.4,6.4 0 1 1 5.60,15.60 Z");
    private static readonly Geometry EyeGeometry = Geometry.Parse("M13.35,14.60 A1.05,1.05 0 1 1 15.45,14.60 A1.05,1.05 0 1 1 13.35,14.60 Z");

    static RabbitGlyph() => AffectsRender<RabbitGlyph>(ForegroundProperty, EyeProperty);

    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public IBrush? Eye { get => GetValue(EyeProperty); set => SetValue(EyeProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(double.IsNaN(Width) ? 18 : Width, double.IsNaN(Height) ? 18 : Height);

    public override void Render(DrawingContext ctx)
    {
        var s = Math.Min(Bounds.Width, Bounds.Height) / 22.5;
        var ox = (Bounds.Width - 24 * s) / 2;
        using (ctx.PushTransform(Matrix.CreateScale(s, s) * Matrix.CreateTranslation(ox, 0)))
        {
            ctx.DrawGeometry(Foreground, null, Body);
            ctx.DrawGeometry(Eye, null, EyeGeometry);
        }
    }
}

/// <summary>Battery outline with fill level, colour by level and a bolt while charging.</summary>
public sealed class BatteryIndicator : Control
{
    public static readonly StyledProperty<int?> LevelProperty = AvaloniaProperty.Register<BatteryIndicator, int?>(nameof(Level));
    public static readonly StyledProperty<bool> IsChargingProperty = AvaloniaProperty.Register<BatteryIndicator, bool>(nameof(IsCharging));

    private static readonly ImmutablePen Outline = new(new ImmutableSolidColorBrush(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF)), 1.4);
    private static readonly IBrush Nub = new ImmutableSolidColorBrush(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF));
    private static readonly IBrush Good = new ImmutableSolidColorBrush(Color.Parse("#2BD46A"));
    private static readonly IBrush Low = new ImmutableSolidColorBrush(Color.Parse("#FFB224"));
    private static readonly IBrush Critical = new ImmutableSolidColorBrush(Color.Parse("#FF4D4D"));
    private static readonly IBrush Unknown = new ImmutableSolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
    private static readonly Geometry Bolt = Geometry.Parse("M5.6,0 L1.2,6.2 H4.2 L3.4,11 L8,4.6 H5 Z");

    static BatteryIndicator() => AffectsRender<BatteryIndicator>(LevelProperty, IsChargingProperty);

    public int? Level { get => GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public bool IsCharging { get => GetValue(IsChargingProperty); set => SetValue(IsChargingProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(24, 12);

    public override void Render(DrawingContext ctx)
    {
        var body = new Rect(0.7, 0.7, Bounds.Width - 3.6, Bounds.Height - 1.4);
        ctx.DrawRectangle(null, Outline, body, 3, 3);
        ctx.DrawRectangle(Nub, null, new Rect(body.Right + 0.8, body.Y + body.Height * 0.3, 1.8, body.Height * 0.4), 0.8, 0.8);
        var level = Level;
        var inner = body.Deflate(2);
        var fraction = level is { } l ? Math.Clamp(l / 100.0, 0.06, 1) : 1;
        var brush = level is not { } lv ? Unknown : lv <= 10 ? Critical : lv <= 20 ? Low : Good;
        ctx.DrawRectangle(brush, null, new Rect(inner.X, inner.Y, inner.Width * fraction, inner.Height), 1.5, 1.5);
        if (IsCharging)
        {
            var s = inner.Height / 11.0 * 1.25;
            using (ctx.PushTransform(Matrix.CreateScale(s, s) * Matrix.CreateTranslation(inner.Center.X - 4 * s, inner.Center.Y - 5.5 * s)))
                ctx.DrawGeometry(Brushes.Black, new ImmutablePen(Brushes.Black, 1.2), Bolt);
            using (ctx.PushTransform(Matrix.CreateScale(s, s) * Matrix.CreateTranslation(inner.Center.X - 4 * s, inner.Center.Y - 5.5 * s)))
                ctx.DrawGeometry(Brushes.White, null, Bolt);
        }
    }
}

/// <summary>Our own line drawing of a PC and a bar joined by a cable, for the connect page.</summary>
public sealed class UsbIllustration : Control
{
    public static readonly StyledProperty<bool> IsLinkedProperty = AvaloniaProperty.Register<UsbIllustration, bool>(nameof(IsLinked));

    static UsbIllustration() => AffectsRender<UsbIllustration>(IsLinkedProperty);

    public bool IsLinked { get => GetValue(IsLinkedProperty); set => SetValue(IsLinkedProperty, value); }

    protected override Size MeasureOverride(Size availableSize)
    {
        var w = double.IsInfinity(availableSize.Width) ? 420 : Math.Min(availableSize.Width, 420);
        return new Size(w, w * 0.42);
    }

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width;
        var u = w / 420.0;
        var line = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)), 2 * u, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        var soft = new ImmutableSolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x1B));
        var accent = new ImmutableSolidColorBrush(Color.Parse("#FF5C16"));
        var cablePen = new ImmutablePen(IsLinked ? accent : new ImmutableSolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)), 3 * u,
            dashStyle: IsLinked ? null : new ImmutableDashStyle([2, 2.2], 0), lineCap: PenLineCap.Round);

        // laptop
        var screen = new Rect(16 * u, 22 * u, 150 * u, 100 * u);
        ctx.DrawRectangle(soft, line, screen, 10 * u, 10 * u);
        ctx.DrawRectangle(new ImmutableSolidColorBrush(Color.FromRgb(0x26, 0x26, 0x26)), null, screen.Deflate(10 * u), 4 * u, 4 * u);
        var baseGeo = new StreamGeometry();
        using (var g = baseGeo.Open())
        {
            g.BeginFigure(new Point(2 * u, 130 * u), true);
            g.LineTo(new Point(180 * u, 130 * u));
            g.LineTo(new Point(172 * u, 140 * u));
            g.LineTo(new Point(10 * u, 140 * u));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(soft, line, baseGeo);

        // cable from the laptop side to the bar
        var cable = new StreamGeometry();
        using (var g = cable.Open())
        {
            g.BeginFigure(new Point(180 * u, 116 * u), false);
            g.CubicBezierTo(new Point(230 * u, 116 * u), new Point(222 * u, 150 * u), new Point(270 * u, 150 * u));
            g.CubicBezierTo(new Point(320 * u, 150 * u), new Point(300 * u, 100 * u), new Point(318 * u, 94 * u));
            g.EndFigure(false);
        }
        ctx.DrawGeometry(null, cablePen, cable);
        ctx.DrawRectangle(new ImmutableSolidColorBrush(Color.FromRgb(0x30, 0x30, 0x30)), line, new Rect(172 * u, 110 * u, 12 * u, 12 * u), 2 * u, 2 * u);

        // the bar, seen from the front
        var bar = new Rect(300 * u, 50 * u, 116 * u, 44 * u);
        ctx.DrawRectangle(soft, line, bar, 12 * u, 12 * u);
        var disp = bar.Deflate(new Thickness(10 * u, 9 * u));
        ctx.DrawRectangle(Brushes.Black, null, disp, 5 * u, 5 * u);
        var cols = 14; var rows = 4;
        var cw = disp.Width / cols; var ch = disp.Height / rows;
        for (var y = 0; y < rows; y++)
            for (var x = 0; x < cols; x++)
            {
                var on = IsLinked && (y == 1 || y == 2) && x is > 2 and < 11;
                var b = on ? accent : new ImmutableSolidColorBrush(Color.FromRgb(0x24, 0x24, 0x24));
                ctx.DrawRectangle(b, null, new Rect(disp.X + x * cw + cw * 0.18, disp.Y + y * ch + ch * 0.18, cw * 0.64, ch * 0.64), 1 * u, 1 * u);
            }
        ctx.DrawRectangle(soft, line, new Rect(370 * u, 40 * u, 26 * u, 8 * u), 4 * u, 4 * u);
    }
}
