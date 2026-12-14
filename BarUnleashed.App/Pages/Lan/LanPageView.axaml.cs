// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;

namespace BarUnleashed.App.Pages.Lan;

public partial class LanPageView : UserControl
{
    private LanPageViewModel? _vm;

    public LanPageView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.ScrollToDiscoveryRequested -= OnScroll;
        _vm = DataContext as LanPageViewModel;
        if (_vm is not null) _vm.ScrollToDiscoveryRequested += OnScroll;
    }

    private void OnScroll(object? sender, EventArgs e) => Scroller.ScrollToEnd();
}
