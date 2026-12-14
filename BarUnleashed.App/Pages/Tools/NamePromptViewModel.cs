// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Tools;

/// <summary>Sheet asking for a device file or folder name. Closes with the name, or null.</summary>
public sealed partial class NamePromptViewModel(DialogService dialogs, string label, string confirmText, string initial, IReadOnlySet<string> taken) : ObservableObject
{
    private readonly string _initial = initial;
    private readonly IReadOnlySet<string> _taken = taken;

    public string Label { get; } = label;
    public string ConfirmText { get; } = confirmText;
    public string Help => ToolsStrings.FilesNameHelp;

    [ObservableProperty] public partial string Name { get; set; } = initial;

    public string? Error => Name.Length == 0 ? null
        : !StorageGuard.IsValidName(Name) ? ToolsStrings.FilesBadName
        : Name != _initial && _taken.Contains(Name) ? ToolsStrings.FilesExists
        : null;

    public bool HasError => Error is not null;
    public bool CanConfirm => Name.Length > 0 && Error is null && Name != _initial;

    partial void OnNameChanged(string value)
    {
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(CanConfirm));
    }

    [RelayCommand]
    private void Confirm()
    {
        if (CanConfirm) dialogs.CloseSheet(Name);
    }

    [RelayCommand]
    private void Cancel() => dialogs.CloseSheet();
}
