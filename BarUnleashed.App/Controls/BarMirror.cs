// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using BarUnleashed.Link.Screen;

namespace BarUnleashed.App.Controls;

/// <summary>
/// Live picture of the 72 x 16 front display as LED dots inside a simple drawn bar body.
/// Set <see cref="Image"/> from <c>DeviceSession.FrontImage</c>; null shows dark LEDs.
/// </summary>
public sealed class BarMirror : Control
{
    public const int Columns = 72;
    public const int Rows = 16;

    public static readonly StyledProperty<ScreenImage?> ImageProperty =
        AvaloniaProperty.Register<BarMirror, ScreenImage?>(nameof(Image));

    public static readonly StyledProperty<bool> ShowBodyProperty =
        AvaloniaProperty.Register<BarMirror, bool>(nameof(ShowBody), true);

    public static readonly StyledProperty<bool> IsLiveProperty =
        AvaloniaProperty.Register<BarMirror, bool>(nameof(IsLive), true);

    public static readonly StyledProperty<double> MaxDotSizeProperty =
        AvaloniaProperty.Register<BarMirror, double>(nameof(MaxDotSize), 14);

    private static readonly Dictionary<uint, IImmutableSolidColorBrush> Brushes = new();
    private static readonly IImmutableSolidColorBrush OffDot = new ImmutableSolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1C));
    private static readonly IImmutableSolidColorBrush DisplayBg = new ImmutableSolidColorBrush(Color.FromRgb(0x05, 0x05, 0x05));
    private static readonly IImmutableSolidColorBrush ControlFill = new ImmutableSolidColorBrush(Color.FromRgb(0x2E, 0x2E, 0x2E));
    private static readonly IImmutableSolidColorBrush ControlEdge = new ImmutableSolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
    private static readonly IImmutableSolidColorBrush Accent = new ImmutableSolidColorBrush(Color.FromRgb(0xFF, 0x5C, 0x16));
    private static readonly ImmutablePen EdgePen = new(new ImmutableSolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)), 1);
    private static readonly ImmutablePen DisplayPen = new(new ImmutableSolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF)), 1);
    private static readonly IBrush BodyBrush = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.FromRgb(0x3A, 0x3A, 0x3A), 0),
            new GradientStop(Color.FromRgb(0x24, 0x24, 0x24), 0.45),
            new GradientStop(Color.FromRgb(0x17, 0x17, 0x17), 1),
        },
    }.ToImmutable();

    static BarMirror()
    {
        AffectsRender<BarMirror>(ImageProperty, ShowBodyProperty, IsLiveProperty);
        AffectsMeasure<BarMirror>(ShowBodyProperty, MaxDotSizeProperty);
    }

    public ScreenImage? Image { get => GetValue(ImageProperty); set => SetValue(ImageProperty, value); }
    public bool ShowBody { get => GetValue(ShowBodyProperty); set => SetValue(ShowBodyProperty, value); }
    public bool IsLive { get => GetValue(IsLiveProperty); set => SetValue(IsLiveProperty, value); }
    public double MaxDotSize { get => GetValue(MaxDotSizeProperty); set => SetValue(MaxDotSizeProperty, value); }

    // Layout in "dot" units: the display is 72 x 16, the body adds a margin around it.
    private double BodyPadX => ShowBody ? 7 : 0;
    private double BodyPadTop => ShowBody ? 6.5 : 0;
    private double BodyPadBottom => ShowBody ? 5 : 0;
    private double UnitsWide => Columns + BodyPadX * 2;
    private double UnitsHigh => Rows + BodyPadTop + BodyPadBottom;

    protected override Size MeasureOverride(Size availableSize)
    {
        var maxW = UnitsWide * MaxDotSize;
        var w = double.IsInfinity(availableSize.Width) ? maxW : Math.Min(availableSize.Width, maxW);
        var unit = w / UnitsWide;
        if (!double.IsInfinity(availableSize.Height) && unit * UnitsHigh > availableSize.Height)
            unit = availableSize.Height / UnitsHigh;
        return new Size(unit * UnitsWide, unit * UnitsHigh);
    }

    public override void Render(DrawingContext ctx)
    {
        var b = Bounds;
        var unitRaw = Math.Min(b.Width / UnitsWide, b.Height / UnitsHigh);
        if (unitRaw <= 0) return;
        // whole pixels per dot keep the LEDs crisp
        var unit = unitRaw >= 3 ? Math.Floor(unitRaw) : unitRaw;
        var totalW = unit * UnitsWide;
        var totalH = unit * UnitsHigh;
        var ox = Math.Round((b.Width - totalW) / 2);
        var oy = Math.Round((b.Height - totalH) / 2);

        if (ShowBody) DrawBody(ctx, new Rect(ox, oy, totalW, totalH), unit);

        var dx = ox + BodyPadX * unit;
        var dy = oy + BodyPadTop * unit;
        var displayRect = new Rect(dx - unit * 1.2, dy - unit * 1.2, Columns * unit + unit * 2.4, Rows * unit + unit * 2.4);
        ctx.DrawRectangle(DisplayBg, DisplayPen, displayRect, unit * 1.4, unit * 1.4);

        var gap = unit >= 6 ? 1 : unit >= 3 ? 0.75 : unit * 0.18;
        var dot = unit - gap;
        var radius = dot * 0.22;
        var img = Image;
        var live = IsLive;
        for (var y = 0; y < Rows; y++)
        {
            for (var x = 0; x < Columns; x++)
            {
                IBrush brush = OffDot;
                if (img is not null && x < img.Width && y < img.Height)
                {
                    var i = y * img.Stride + x * 4;
                    var bl = img.Bgra[i];
                    var g = img.Bgra[i + 1];
                    var r = img.Bgra[i + 2];
                    if (r > 6 || g > 6 || bl > 6)
                    {
                        if (!live) { r = (byte)(r / 3); g = (byte)(g / 3); bl = (byte)(bl / 3); }
                        brush = BrushFor(r, g, bl);
                    }
                }
                var rect = new Rect(dx + x * unit, dy + y * unit, dot, dot);
                if (radius > 0.6) ctx.DrawRectangle(brush, null, rect, radius, radius);
                else ctx.FillRectangle(brush, rect);
            }
        }
    }

    private void DrawBody(DrawingContext ctx, Rect r, double unit)
    {
        var top = r.Y + unit * 1.6;
        var body = new Rect(r.X, top, r.Width, r.Height - unit * 1.6);
        var radius = unit * 4.2;

        // controls on the top edge: a slide switch and two round keys, all original simple shapes
        var sw = new Rect(r.X + r.Width * 0.62, r.Y, unit * 11, unit * 2.6);
        ctx.DrawRectangle(ControlFill, new ImmutablePen(ControlEdge, 1), sw, unit * 1.3, unit * 1.3);
        ctx.DrawRectangle(Accent, null, new Rect(sw.X + unit * 1.2, sw.Y + unit * 0.6, unit * 3, unit * 1.4), unit * 0.7, unit * 0.7);
        for (var k = 0; k < 2; k++)
        {
            var kr = new Rect(r.X + r.Width * 0.62 + unit * (13.5 + k * 4.5), r.Y + unit * 0.2, unit * 3.2, unit * 2.2);
            ctx.DrawRectangle(ControlFill, new ImmutablePen(ControlEdge, 1), kr, unit * 1.1, unit * 1.1);
        }

        ctx.DrawRectangle(BodyBrush, EdgePen, body, radius, radius);
        var shine = new Rect(body.X + radius, body.Y + 1, body.Width - radius * 2, 1);
        ctx.FillRectangle(new ImmutableSolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), shine);
    }

    private static IImmutableSolidColorBrush BrushFor(byte r, byte g, byte b)
    {
        var key = (uint)(r << 16 | g << 8 | b);
        if (Brushes.TryGetValue(key, out var brush)) return brush;
        if (Brushes.Count > 4096) Brushes.Clear();
        return Brushes[key] = new ImmutableSolidColorBrush(Color.FromRgb(r, g, b));
    }
}
