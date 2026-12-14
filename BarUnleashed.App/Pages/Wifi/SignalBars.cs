// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace BarUnleashed.App.Pages.Wifi;

/// <summary>Four rising bars for Wi-Fi signal strength. Level 0 to 4.</summary>
public sealed class SignalBars : Control
{
    public static readonly StyledProperty<int> LevelProperty = AvaloniaProperty.Register<SignalBars, int>(nameof(Level));
    public static readonly StyledProperty<IBrush?> ForegroundProperty = AvaloniaProperty.Register<SignalBars, IBrush?>(nameof(Foreground), Brushes.White);

    static SignalBars() => AffectsRender<SignalBars>(LevelProperty, ForegroundProperty);

    public SignalBars()
    {
        Width = 18;
        Height = 14;
    }

    public int Level { get => GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    public static int FromRssi(int? rssi) => rssi switch
    {
        null or 0 => 0,
        >= -55 => 4,
        >= -65 => 3,
        >= -75 => 2,
        _ => 1,
    };

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        const int count = 4;
        var gap = Math.Max(1.5, w * 0.1);
        var bar = (w - gap * (count - 1)) / count;
        var on = Foreground ?? Brushes.White;
        var off = new SolidColorBrush(Colors.White, 0.18);
        for (var i = 0; i < count; i++)
        {
            var bh = h * (i + 1) / count;
            var rect = new Rect(i * (bar + gap), h - bh, bar, bh);
            context.DrawRectangle(i < Level ? on : off, null, rect, bar / 2.5, bar / 2.5);
        }
    }
}
