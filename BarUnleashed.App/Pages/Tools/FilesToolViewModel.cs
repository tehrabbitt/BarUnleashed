// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Platform.Storage;
using BarUnleashed.App.Pages.Apps;
using BarUnleashed.App.Services;
using BarUnleashed.App.Shell;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Tools;

public sealed record Breadcrumb(string Name, string Path, bool IsLast, FilesToolViewModel Owner);

public sealed partial class FileEntryViewModel(StorageEntry entry, string path, FilesToolViewModel owner) : ObservableObject
{
    public string Name { get; } = entry.Name;
    public string Path { get; } = path;
    public bool IsDirectory { get; } = entry.Type == StorageEntryType.Directory;
    public long? Size { get; } = entry.Size;
    public FilesToolViewModel Owner { get; } = owner;
    public string SizeText => IsDirectory ? ToolsStrings.FilesFolder : Size is { } s ? AppInstallViewModel.FormatBytes(s) : "";
    public string Icon => IsDirectory ? "Tools.Folder" : "Tools.File";
    public bool CanModify => Owner.CanModifyEntry(Path);
    public bool CanRename => CanModify && Owner.RenameSupported;
    public bool CanDownload => !IsDirectory;

    internal void Refresh()
    {
        OnPropertyChanged(nameof(CanModify));
        OnPropertyChanged(nameof(CanRename));
    }
}

public sealed partial class FilesToolViewModel : ToolViewModel
{
    private bool _loadedOnce;

    public FilesToolViewModel(ToolsPageViewModel owner) : base(owner) => SetPath(StoragePaths.Root);

    public ObservableCollection<FileEntryViewModel> Entries { get; } = [];
    public ObservableCollection<Breadcrumb> Crumbs { get; } = [];

    [ObservableProperty] public partial string CurrentPath { get; private set; } = StoragePaths.Root;
    [ObservableProperty] public partial bool Unlocked { get; private set; }
    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial bool IsTransferring { get; private set; }
    [ObservableProperty] public partial double TransferProgress { get; private set; }
    [ObservableProperty] public partial string TransferText { get; private set; } = "";
    [ObservableProperty] public partial string? UsageText { get; private set; }
    [ObservableProperty] public partial double UsageFraction { get; private set; }
    [ObservableProperty] public partial bool IsDragOver { get; set; }

    public bool RenameSupported => Session.Capabilities?.StorageRename == true;
    public bool CanWriteHere => StorageGuard.CanCreateIn(CurrentPath, Unlocked) && Session.IsConnected && !IsTransferring;
    public bool IsReadOnlyHere => !StorageGuard.CanCreateIn(CurrentPath, Unlocked);
    public bool CanGoUp => CurrentPath != StoragePaths.Root;
    public bool IsEmpty => !IsLoading && Entries.Count == 0 && Session.IsConnected;
    public bool HasUsage => UsageText is not null;
    public string DropText => string.Format(CultureInfo.CurrentCulture, ToolsStrings.FilesDropHere, CurrentPath);
    public override bool IsReady => !Session.IsConnected || (_loadedOnce && !IsLoading);

    public bool CanModifyEntry(string path) => StorageGuard.CanModify(path, Unlocked) && Session.IsConnected;

    partial void OnCurrentPathChanged(string value) => RaiseWritable();
    partial void OnUnlockedChanged(bool value)
    {
        RaiseWritable();
        foreach (var e in Entries) e.Refresh();
    }
    partial void OnIsTransferringChanged(bool value) => RaiseWritable();
    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(IsEmpty));
    partial void OnUsageTextChanged(string? value) => OnPropertyChanged(nameof(HasUsage));

    private void RaiseWritable()
    {
        foreach (var p in new[] { nameof(CanWriteHere), nameof(IsReadOnlyHere), nameof(CanGoUp), nameof(DropText) }) OnPropertyChanged(p);
    }

    private void SetPath(string path)
    {
        CurrentPath = path;
        Crumbs.Clear();
        var segs = StorageGuard.Segments(path);
        for (var i = 0; i < segs.Count; i++) Crumbs.Add(new Breadcrumb(segs[i].Name, segs[i].Path, i == segs.Count - 1, this));
    }

    internal override void OnConnectionChanged()
    {
        RaiseWritable();
        if (!Session.IsConnected)
        {
            Entries.Clear();
            OnPropertyChanged(nameof(IsEmpty));
        }
        else if (IsActive) _ = LoadAsync();
    }

    protected override Task OnActivatedAsync() => LoadAsync();

    public async Task NavigateAsync(string path)
    {
        if (!StoragePaths.IsValid(path)) return;
        SetPath(path);
        await LoadAsync();
    }

    [RelayCommand]
    private Task Refresh() => LoadAsync();

    [RelayCommand]
    private Task Up() => NavigateAsync(StorageGuard.Parent(CurrentPath));

    [RelayCommand]
    private Task GoTo(Breadcrumb? crumb) => crumb is null ? Task.CompletedTask : NavigateAsync(crumb.Path);

    [RelayCommand]
    private async Task OpenAsync(FileEntryViewModel? entry)
    {
        if (entry is null) return;
        if (entry.IsDirectory) await NavigateAsync(entry.Path);
        else await DownloadAsync(entry);
    }

    public async Task LoadAsync()
    {
        if (!Session.IsConnected) return;
        IsLoading = true;
        try
        {
            var path = CurrentPath;
            var list = await Session.RunAsync((c, t) => c.Storage.ListAsync(path, t), ct: Token);
            if (path != CurrentPath) return;
            Entries.Clear();
            if (list is not null)
                foreach (var e in list.OrderByDescending(e => e.Type == StorageEntryType.Directory).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
                    if (StorageGuard.Combine(path, e.Name) is { } full) Entries.Add(new FileEntryViewModel(e, full, this));
            _loadedOnce = true;
            await RefreshUsageAsync();
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(IsReady));
        }
    }

    private async Task RefreshUsageAsync()
    {
        if (Session.Capabilities?.StorageStatus != true) return;
        var st = await Session.RunAsync((c, t) => c.Storage.GetStatusAsync(t), toastErrors: false, Token);
        if (st is null || st.TotalBytes <= 0) return;
        UsageText = string.Format(CultureInfo.CurrentCulture, ToolsStrings.FilesUsage, AppInstallViewModel.FormatBytes(st.UsedBytes), AppInstallViewModel.FormatBytes(st.FreeBytes));
        UsageFraction = Math.Clamp(st.UsedBytes * 100.0 / st.TotalBytes, 0, 100);
    }

    [RelayCommand]
    private async Task ToggleUnlockAsync()
    {
        if (Unlocked) { Unlocked = false; return; }
        if (await Dialogs.ConfirmAsync(ToolsStrings.FilesUnlockTitle, ToolsStrings.FilesUnlockText, ToolsStrings.FilesUnlockAction, destructive: true))
        {
            Unlocked = true;
            Dialogs.ShowToast(ToolsStrings.FilesUnlocked, ToastKind.Warning);
        }
    }

    private HashSet<string> TakenNames() => Entries.Select(e => e.Name).ToHashSet(StringComparer.Ordinal);

    [RelayCommand]
    private async Task NewFolderAsync()
    {
        if (!CanWriteHere) return;
        var vm = new NamePromptViewModel(Dialogs, ToolsStrings.FilesFolderName, ToolsStrings.FilesCreate, "", TakenNames());
        if (await Dialogs.ShowSheetAsync(ToolsStrings.FilesNewFolder, vm, maxWidth: 440) is not string name) return;
        if (StorageGuard.Combine(CurrentPath, name) is not { } path) return;
        if (await Session.RunAsync((c, t) => c.Storage.MakeDirectoryAsync(path, t), ct: Token))
            Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, ToolsStrings.FilesCreated, name), ToastKind.Success);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RenameAsync(FileEntryViewModel? entry)
    {
        if (entry is null || !entry.CanRename) return;
        var vm = new NamePromptViewModel(Dialogs, ToolsStrings.FilesNewName, ToolsStrings.FilesRename, entry.Name, TakenNames());
        if (await Dialogs.ShowSheetAsync(ToolsStrings.FilesRename, vm, maxWidth: 440) is not string name) return;
        var dir = StorageGuard.Parent(entry.Path);
        if (StorageGuard.Combine(dir, name) is not { } target || !StorageGuard.CanModify(target, Unlocked)) return;
        if (await Session.RunAsync((c, t) => c.Storage.RenameAsync(entry.Path, target, t), ct: Token))
            Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, ToolsStrings.FilesRenamed, name), ToastKind.Success);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task DeleteAsync(FileEntryViewModel? entry)
    {
        if (entry is null || !entry.CanModify) return;
        var ok = await Dialogs.ConfirmAsync(string.Format(CultureInfo.CurrentCulture, ToolsStrings.FilesDeleteTitle, entry.Name),
            entry.IsDirectory ? ToolsStrings.FilesDeleteFolderText : ToolsStrings.FilesDeleteFileText, ToolsStrings.FilesDelete, destructive: true);
        if (!ok) return;
        if (await Session.RunAsync((c, t) => c.Storage.RemoveAsync(entry.Path, t), ct: Token))
            Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, ToolsStrings.FilesDeleted, entry.Name), ToastKind.Success);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task DownloadAsync(FileEntryViewModel? entry)
    {
        if (entry is null || entry.IsDirectory || IsTransferring) return;
        var sp = UiHelpers.MainTopLevel?.StorageProvider;
        if (sp is null || !sp.CanSave) return;
        var file = await sp.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = entry.Name, ShowOverwritePrompt = true });
        if (file is null) return;
        await DownloadToAsync(entry.Path, entry.Name, entry.Size, file);
    }

    public async Task<bool> DownloadToAsync(string devicePath, string displayName, long? size, IStorageFile file)
    {
        IsTransferring = true;
        TransferProgress = 0;
        TransferText = string.Format(CultureInfo.CurrentCulture, ToolsStrings.FilesDownloading, displayName);
        try
        {
            await using var stream = await file.OpenWriteAsync();
            var progress = new Progress<long>(n => TransferProgress = size is > 0 ? Math.Min(100, n * 100.0 / size.Value) : 50);
            var ok = await Session.RunAsync<object>(async (c, t) => await c.Storage.ReadToAsync(devicePath, stream, progress, t), ct: Token);
            if (ok is not null) Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, ToolsStrings.FilesSaved, file.Name), ToastKind.Success);
            return ok is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Dialogs.ShowError(ex);
            return false;
        }
        finally
        {
            IsTransferring = false;
        }
    }

    [RelayCommand]
    private async Task UploadAsync()
    {
        if (!CanWriteHere) return;
        var sp = UiHelpers.MainTopLevel?.StorageProvider;
        if (sp is null || !sp.CanOpen) return;
        var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions { Title = ToolsStrings.FilesPickUpload, AllowMultiple = true });
        await UploadFilesAsync(files);
    }

    public async Task UploadFilesAsync(IEnumerable<IStorageItem> items)
    {
        if (!CanWriteHere) return;
        var list = items.ToList();
        if (list.Any(i => i is IStorageFolder)) Dialogs.ShowToast(ToolsStrings.FilesSkippedFolder, ToastKind.Warning);
        foreach (var file in list.OfType<IStorageFile>())
        {
            if (!await UploadOneAsync(file)) break;
        }
        await LoadAsync();
    }

    private async Task<bool> UploadOneAsync(IStorageFile file)
    {
        var name = StorageGuard.SanitizeName(file.Name);
        if (StorageGuard.Combine(CurrentPath, name) is not { } target) return true;
        byte[] data;
        try
        {
            await using var s = await file.OpenReadAsync();
            using var ms = new MemoryStream();
            await s.CopyToAsync(ms, Token);
            data = ms.ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Dialogs.ShowError(ex);
            return false;
        }
        if (Session.Capabilities?.StorageStatus == true)
        {
            var st = await Session.RunAsync((c, t) => c.Storage.GetStatusAsync(t), toastErrors: false, Token);
            if (st is not null && st.FreeBytes < data.LongLength)
            {
                Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, ToolsStrings.FilesNoSpace, name), ToastKind.Error);
                return false;
            }
        }
        IsTransferring = true;
        TransferProgress = 0;
        TransferText = string.Format(CultureInfo.CurrentCulture, ToolsStrings.FilesUploading, name);
        try
        {
            var progress = new Progress<long>(n => TransferProgress = data.Length == 0 ? 100 : n * 100.0 / data.Length);
            var ok = await Session.RunAsync((c, t) => c.Storage.WriteAsync(target, new MemoryStream(data, false), data.LongLength, false, progress, t), ct: Token);
            if (!ok) return false;
            Dialogs.ShowToast(name == file.Name
                ? string.Format(CultureInfo.CurrentCulture, ToolsStrings.FilesUploaded, name)
                : string.Format(CultureInfo.CurrentCulture, ToolsStrings.FilesNameChanged, file.Name, name), ToastKind.Success);
            return true;
        }
        finally
        {
            IsTransferring = false;
        }
    }

    /// <summary>Demo only: show the transfer strip.</summary>
    internal void ShowTransfer(string text, double progress)
    {
        IsTransferring = true;
        TransferText = text;
        TransferProgress = progress;
    }
}
