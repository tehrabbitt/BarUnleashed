// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Threading;

namespace BarUnleashed.App.Pages.Tools;

public partial class NamePromptView : UserControl
{
    public NamePromptView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            Input.Focus();
            Input.SelectAll();
        }, DispatcherPriority.Input);
    }
}
