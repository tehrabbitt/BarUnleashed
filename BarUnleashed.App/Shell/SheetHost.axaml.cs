// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Input;
using BarUnleashed.App.Services;

namespace BarUnleashed.App.Shell;

public partial class SheetHost : UserControl
{
    public SheetHost() => InitializeComponent();

    private void OnScrimPressed(object? sender, PointerPressedEventArgs e) => (DataContext as DialogService)?.CloseSheet();
}
