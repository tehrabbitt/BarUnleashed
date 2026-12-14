// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace BarUnleashed.App.Pages.Settings;

/// <summary>Draws <see cref="Text"/> as a QR code: dark modules on a white rounded tile with a quiet zone.</summary>
public sealed class QrCodeView : Control
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<QrCodeView, string?>(nameof(Text));

    private QrCode? _code;

    static QrCodeView()
    {
        AffectsRender<QrCodeView>(TextProperty);
        TextProperty.Changed.AddClassHandler<QrCodeView>((v, _) => v.Rebuild());
    }

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    private void Rebuild()
    {
        try { _code = string.IsNullOrEmpty(Text) ? null : QrCode.Encode(Text, QrErrorLevel.Medium); }
        catch (ArgumentException) { _code = null; }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var s = Math.Min(double.IsInfinity(availableSize.Width) ? 220 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 220 : availableSize.Height);
        return new Size(s, s);
    }

    public override void Render(DrawingContext context)
    {
        var side = Math.Min(Bounds.Width, Bounds.Height);
        if (side <= 0) return;
        var origin = new Point((Bounds.Width - side) / 2, (Bounds.Height - side) / 2);
        context.DrawRectangle(Brushes.White, null, new RoundedRect(new Rect(origin, new Size(side, side)), 16));
        if (_code is not { } q) return;

        const int quiet = 3;
        var cells = q.Size + quiet * 2;
        var cell = Math.Floor(side / cells);
        if (cell < 1) cell = side / cells;
        var offset = (side - cell * q.Size) / 2;
        var dark = new SolidColorBrush(Color.FromRgb(0x11, 0x11, 0x11));
        for (var y = 0; y < q.Size; y++)
            for (var x = 0; x < q.Size; x++)
                if (q[x, y])
                    context.DrawRectangle(dark, null, new Rect(origin.X + offset + x * cell, origin.Y + offset + y * cell, cell, cell));
    }
}
