// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using BarUnleashed.App.Services;
using BarUnleashed.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Timer;

/// <summary>Sheet content for editing what a switch position starts.</summary>
public sealed partial class TimerProfileEditorViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly BusyProfile? _basis;

    public TimerProfileEditorViewModel(AppServices services, ProfileSlot slot, BusyProfile? basis)
    {
        _services = services;
        _basis = basis;
        Slot = slot;
        if (basis is not null) Editor.Load(basis);
        else Editor.SelectedTheme = Editor.Themes.First(t => t.Id == (slot == ProfileSlot.Busy ? "busy" : "keep_out"));
    }

    public ProfileSlot Slot { get; }
    public TimerSettingsEditorViewModel Editor { get; } = new();
    public string SlotName => Slot == ProfileSlot.Busy ? Strings.TimerSlotBusy : Strings.TimerSlotCustom;

    [ObservableProperty] public partial bool IsSaving { get; private set; }

    [RelayCommand]
    private async Task Save()
    {
        IsSaving = true;
        var stored = await _services.Timer.SaveProfileAsync(Slot, Editor.ToProfile(_basis));
        IsSaving = false;
        if (stored is null) return;
        _services.Dialogs.CloseSheet(stored);
        _services.Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, Strings.TimerProfileSaved, SlotName), ToastKind.Success);
    }

    [RelayCommand]
    private void Cancel() => _services.Dialogs.CloseSheet();
}
