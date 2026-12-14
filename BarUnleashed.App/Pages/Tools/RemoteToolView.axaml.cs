// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Input;

namespace BarUnleashed.App.Pages.Tools;

public partial class RemoteToolView : UserControl
{
    public RemoteToolView()
    {
        InitializeComponent();
        AddHandler(PointerPressedEvent, (_, _) => Focus(), handledEventsToo: true);
        AddHandler(KeyDownEvent, OnKey, handledEventsToo: false);
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || DataContext is not RemoteToolViewModel vm || !IsEffectivelyVisible) return;
        if (vm.HandleKey(e.Key)) e.Handled = true;
    }
}
