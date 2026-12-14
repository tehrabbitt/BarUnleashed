// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Avalonia.Platform.Storage;
using BarUnleashed.App.Pages.Apps;
using BarUnleashed.App.Services;
using BarUnleashed.App.Shell;
using BarUnleashed.Core.Api;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Tools;

public sealed partial class LogsToolViewModel(ToolsPageViewModel owner) : ToolViewModel(owner)
{
    public const string DefaultLogPath = StoragePaths.Root + "/log.txt";

    [ObservableProperty] public partial bool IsWorking { get; private set; }
    [ObservableProperty] public partial string? StepText { get; private set; }
    [ObservableProperty] public partial string? LastText { get; private set; }

    public bool CanDump => Session.Capabilities?.LogDump == true;
    public bool IsLegacy => Session.IsConnected && !CanDump;
    public bool CanSave => Session.IsConnected && !IsWorking;
    public bool HasLast => LastText is not null;

    partial void OnIsWorkingChanged(bool value) => OnPropertyChanged(nameof(CanSave));
    partial void OnLastTextChanged(string? value) => OnPropertyChanged(nameof(HasLast));

    internal override void OnConnectionChanged()
    {
        OnPropertyChanged(nameof(CanDump));
        OnPropertyChanged(nameof(IsLegacy));
        OnPropertyChanged(nameof(CanSave));
    }

    protected override Task OnActivatedAsync()
    {
        OnConnectionChanged();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        var sp = UiHelpers.MainTopLevel?.StorageProvider;
        if (sp is null || !sp.CanSave || !CanSave) return;
        var suggested = $"busybar-log-{DateTime.Now:yyyyMMdd-HHmmss}.txt";
        var file = await sp.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = ToolsStrings.LogsPick,
            SuggestedFileName = suggested,
            DefaultExtension = "txt",
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType("Text") { Patterns = ["*.txt", "*.log"] }],
        });
        if (file is null) return;
        await SaveToAsync(file);
    }

    public async Task SaveToAsync(IStorageFile file)
    {
        IsWorking = true;
        try
        {
            var path = DefaultLogPath;
            if (CanDump)
            {
                StepText = ToolsStrings.LogsDumping;
                var dump = await Session.RunAsync((c, t) => c.System.DumpLogAsync(null, t), ct: Token);
                if (dump is null) return;
                if (StoragePaths.IsValid(dump.Path)) path = dump.Path!;
            }
            StepText = string.Format(CultureInfo.CurrentCulture, ToolsStrings.LogsCopying, path);
            long bytes;
            await using (var stream = await file.OpenWriteAsync())
            {
                var r = await Session.RunAsync<object>(async (c, t) => await c.Storage.ReadToAsync(path, stream, null, t), ct: Token);
                if (r is not long n) return;
                bytes = n;
            }
            LastText = string.Format(CultureInfo.CurrentCulture, ToolsStrings.LogsLast, file.Name, AppInstallViewModel.FormatBytes(bytes));
            Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, ToolsStrings.LogsDone, file.Name), ToastKind.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Dialogs.ShowError(ex);
        }
        finally
        {
            StepText = null;
            IsWorking = false;
        }
    }
}
