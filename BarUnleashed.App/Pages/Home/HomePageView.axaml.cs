// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia;
using Avalonia.Controls;

namespace BarUnleashed.App.Pages.Home;

public partial class HomePageView : UserControl
{
    public HomePageView() => InitializeComponent();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty) Classes.Set("narrow", Bounds.Width < 900);
    }
}
