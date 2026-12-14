// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using BarUnleashed.Link.Screen;

namespace BarUnleashed.App.Pages.Notifications;

/// <summary>Draws a small pixel image (an icon glyph) as crisp square dots; black pixels stay transparent.</summary>
public sealed class PixelImageView : Control
{
    public static readonly StyledProperty<ScreenImage?> ImageProperty =
        AvaloniaProperty.Register<PixelImageView, ScreenImage?>(nameof(Image));

    static PixelImageView() => AffectsRender<PixelImageView>(ImageProperty);

    public ScreenImage? Image { get => GetValue(ImageProperty); set => SetValue(ImageProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        if (Image is not { } img || img.Width == 0) return;
        var unit = Math.Floor(Math.Min(Bounds.Width / img.Width, Bounds.Height / img.Height));
        if (unit < 1) unit = Math.Min(Bounds.Width / img.Width, Bounds.Height / img.Height);
        var ox = Math.Round((Bounds.Width - unit * img.Width) / 2);
        var oy = Math.Round((Bounds.Height - unit * img.Height) / 2);
        for (var y = 0; y < img.Height; y++)
            for (var x = 0; x < img.Width; x++)
            {
                var (r, g, b) = img.GetPixel(x, y);
                if (r < 8 && g < 8 && b < 8) continue;
                ctx.FillRectangle(new SolidColorBrush(Color.FromRgb(r, g, b)), new Rect(ox + x * unit, oy + y * unit, unit, unit));
            }
    }
}
