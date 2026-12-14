// SPDX-License-Identifier: GPL-3.0-or-later
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;

namespace BarUnleashed.App.Pages.Apps;

public partial class AppsPageView : UserControl
{
    public AppsPageView()
    {
        InitializeComponent();
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => SetOver(false));
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private AppsPageViewModel? Vm => DataContext as AppsPageViewModel;

    private static IStorageFile? PackageFrom(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.OfType<IStorageFile>().FirstOrDefault(f => AppsPageViewModel.IsPackageName(f.Name));

    private void SetOver(bool over)
    {
        if (Vm is { } vm) vm.IsDragOver = over;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var ok = Vm is { IsConnected: true, ShowGrid: true } && PackageFrom(e) is not null;
        e.DragEffects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        SetOver(ok);
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        SetOver(false);
        if (Vm is not { IsConnected: true } vm || PackageFrom(e) is not { } file) return;
        e.Handled = true;
        await vm.InstallFileAsync(file);
    }
}
