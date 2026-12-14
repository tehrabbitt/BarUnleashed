// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Input;

namespace BarUnleashed.App.Pages.Tools;

public partial class FilesToolView : UserControl
{
    public FilesToolView()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => SetOver(false));
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private FilesToolViewModel? Vm => DataContext as FilesToolViewModel;

    private void SetOver(bool over)
    {
        if (Vm is { } vm) vm.IsDragOver = over;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var ok = Vm is { CanWriteHere: true } && e.DataTransfer.TryGetFiles() is { Length: > 0 };
        e.DragEffects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        SetOver(ok);
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        SetOver(false);
        if (Vm is not { CanWriteHere: true } vm || e.DataTransfer.TryGetFiles() is not { Length: > 0 } items) return;
        e.Handled = true;
        await vm.UploadFilesAsync(items);
    }
}
