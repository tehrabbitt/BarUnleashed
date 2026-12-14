// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Net;
using System.Text;
using Avalonia.Media.Imaging;
using BarUnleashed.App.Services;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Apps;

public sealed partial class AppDetailViewModel : ObservableObject
{
    private readonly AppsPageViewModel _owner;
    private string _savedJson = "";
    private int _documentVersion;
    private bool _savedWhileRunning;

    public AppDetailViewModel(AppsPageViewModel owner, AppInfo info, Bitmap? icon)
    {
        _owner = owner;
        Info = info;
        Icon = icon;
        OnRunningChanged();
    }

    private AppServices Services => _owner.Services;
    private DeviceSession Session => _owner.Services.Session;
    private DialogService Dialogs => _owner.Services.Dialogs;

    [ObservableProperty] public partial AppInfo Info { get; private set; }
    [ObservableProperty] public partial Bitmap? Icon { get; private set; }
    [ObservableProperty] public partial bool IsRunning { get; private set; }
    [ObservableProperty] public partial bool IsWorking { get; private set; }
    [ObservableProperty] public partial bool IsLoadingSettings { get; private set; } = true;
    [ObservableProperty] public partial SettingsForm? Form { get; private set; }
    [ObservableProperty] public partial string? SettingsMessage { get; private set; }
    [ObservableProperty] public partial bool IsDirty { get; private set; }
    [ObservableProperty] public partial bool IsValid { get; private set; } = true;
    [ObservableProperty] public partial bool IsSaving { get; private set; }
    [ObservableProperty] public partial bool NeedsRestart { get; private set; }

    public string AppId => Info.Id;
    public string Name => string.IsNullOrWhiteSpace(Info.Name) ? Info.Id : Info.Name!;
    public string VersionText => string.IsNullOrWhiteSpace(Info.Version) ? "" : string.Format(CultureInfo.CurrentCulture, AppsStrings.VersionFormat, Info.Version);
    public string AuthorText => string.IsNullOrWhiteSpace(Info.Author) ? "" : string.Format(CultureInfo.CurrentCulture, AppsStrings.ByAuthor, Info.Author);
    public bool HasAuthor => !string.IsNullOrWhiteSpace(Info.Author);
    public string Description => string.IsNullOrWhiteSpace(Info.Description) ? AppsStrings.NoDescription : Info.Description!;
    public bool IsDebug => Info.IsDebug;
    public bool HasIcon => Icon is not null;
    public bool HasForm => Form is { IsEmpty: false };
    public bool HasSettingsMessage => SettingsMessage is not null;
    public bool CanSave => IsDirty && IsValid && !IsSaving;
    public bool IsReady => !IsLoadingSettings;
    public bool ShowNotRunning => !IsRunning;

    partial void OnIconChanged(Bitmap? value) => OnPropertyChanged(nameof(HasIcon));
    partial void OnFormChanged(SettingsForm? value) => OnPropertyChanged(nameof(HasForm));
    partial void OnSettingsMessageChanged(string? value) => OnPropertyChanged(nameof(HasSettingsMessage));
    partial void OnIsDirtyChanged(bool value) => OnPropertyChanged(nameof(CanSave));
    partial void OnIsValidChanged(bool value) => OnPropertyChanged(nameof(CanSave));
    partial void OnIsSavingChanged(bool value) => OnPropertyChanged(nameof(CanSave));
    partial void OnIsLoadingSettingsChanged(bool value) => OnPropertyChanged(nameof(IsReady));
    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(ShowNotRunning));
    partial void OnInfoChanged(AppInfo value)
    {
        foreach (var p in new[] { nameof(Name), nameof(VersionText), nameof(AuthorText), nameof(HasAuthor), nameof(Description), nameof(IsDebug) })
            OnPropertyChanged(p);
    }

    internal void UpdateInfo(AppInfo info, Bitmap? icon)
    {
        Info = info;
        if (icon is not null) Icon = icon;
    }

    internal void OnRunningChanged()
    {
        IsRunning = _owner.RunningAppId == Info.Id;
        if (!IsRunning) _savedWhileRunning = false;
        NeedsRestart = IsRunning && _savedWhileRunning;
    }

    internal void Leave() { }

    [RelayCommand]
    private void Close() => _owner.CloseDetailCommand.Execute(null);

    public async Task LoadAsync(CancellationToken ct)
    {
        IsLoadingSettings = true;
        SettingsMessage = null;
        try
        {
            var values = await Session.TryAsync((c, t) => c.Apps.GetSettingsAsync(Info.Id, t), ct);
            if (!values.Ok)
            {
                SettingsMessage = values.ApiError is { StatusCode: HttpStatusCode.NotFound } ? AppsStrings.NoSettings
                    : values.Error is OperationCanceledException ? null
                    : ErrorText.Friendly(values.Error!);
                Form = null;
                return;
            }
            var path = $"{StoragePaths.UserAssets}/{Info.Id}/appmeta/settings.json";
            var schema = await Session.TryAsync((c, t) => c.Storage.ReadAsync(path, t), ct);
            if (!schema.Ok || schema.Value is null)
            {
                SettingsMessage = AppsStrings.SettingsUnreadable;
                Form = null;
                return;
            }
            SettingsForm form;
            try { form = SettingsForm.Parse(Encoding.UTF8.GetString(schema.Value)); }
            catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException)
            {
                SettingsMessage = AppsStrings.SettingsUnreadable;
                Form = null;
                return;
            }
            _documentVersion = values.Value!.Version;
            form.Load(values.Value.Values);
            form.Changed += (_, _) => Recheck();
            _savedJson = form.ToValues().ToJsonString();
            Form = form;
            if (form.IsEmpty) SettingsMessage = AppsStrings.NoSettings;
            Recheck();
        }
        finally
        {
            IsLoadingSettings = false;
        }
    }

    private void Recheck()
    {
        if (Form is null) return;
        IsValid = Form.IsValid;
        IsDirty = Form.ToValues().ToJsonString() != _savedJson;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (Form is null) return;
        if (!Form.IsValid) { Dialogs.ShowToast(AppsStrings.SettingsFix, ToastKind.Warning); return; }
        IsSaving = true;
        try
        {
            var values = Form.ToValues();
            var doc = new AppSettingsDocument { Version = _documentVersion == 0 ? Form.Version : _documentVersion, Values = values };
            if (!await Session.RunAsync((c, t) => c.Apps.SetSettingsAsync(Info.Id, doc, t))) return;
            _savedJson = values.ToJsonString();
            Recheck();
            if (IsRunning) _savedWhileRunning = true;
            NeedsRestart = IsRunning && _savedWhileRunning;
            Dialogs.ShowToast(AppsStrings.SettingsSaved, ToastKind.Success);
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private void Discard()
    {
        if (Form is null) return;
        Form.Load(System.Text.Json.Nodes.JsonNode.Parse(_savedJson) as System.Text.Json.Nodes.JsonObject);
        Recheck();
    }

    [RelayCommand]
    private async Task ResetAsync()
    {
        if (Form is null) return;
        if (!await Dialogs.ConfirmAsync(AppsStrings.ResetTitle, string.Format(CultureInfo.CurrentCulture, AppsStrings.ResetText, Name), AppsStrings.ResetAction)) return;
        IsSaving = true;
        try
        {
            if (!await Session.RunAsync((c, t) => c.Apps.ResetSettingsAsync(Info.Id, t))) return;
            var values = await Session.RunAsync((c, t) => c.Apps.GetSettingsAsync(Info.Id, t), toastErrors: false);
            if (values is not null) Form.Load(values.Values);
            else Form.ResetToDefaults();
            _savedJson = Form.ToValues().ToJsonString();
            Recheck();
            if (IsRunning) _savedWhileRunning = true;
            NeedsRestart = IsRunning && _savedWhileRunning;
            Dialogs.ShowToast(AppsStrings.SettingsReset, ToastKind.Success);
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private async Task StartAsync()
    {
        IsWorking = true;
        try
        {
            if (await LaunchAsync()) Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, AppsStrings.Started, Name), ToastKind.Success);
        }
        finally { IsWorking = false; }
    }

    [RelayCommand]
    private async Task StopAsync()
    {
        IsWorking = true;
        try
        {
            if (await QuitAsync()) Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, AppsStrings.Stopped, Name), ToastKind.Info);
        }
        finally { IsWorking = false; }
    }

    [RelayCommand]
    private async Task RestartAsync()
    {
        IsWorking = true;
        try
        {
            if (!await QuitAsync()) return;
            if (await LaunchAsync())
            {
                _savedWhileRunning = false;
                NeedsRestart = false;
                Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, AppsStrings.Restarted, Name), ToastKind.Success);
            }
        }
        finally { IsWorking = false; }
    }

    private async Task<bool> LaunchAsync()
    {
        var r = await Session.TryAsync((c, t) => c.Apps.LaunchAsync(Info.Id, t));
        if (!r.Ok)
        {
            ShowActionError(r.Error!);
            return false;
        }
        _savedWhileRunning = false;
        _owner.SetRunning(Info.Id, launchedHere: true);
        return true;
    }

    private async Task<bool> QuitAsync()
    {
        var r = await Session.TryAsync((c, t) => c.Apps.QuitAsync(t));
        if (!r.Ok && !(r.ApiError is { StatusCode: HttpStatusCode.Conflict } api && api.ErrorIs("application is not running")))
        {
            ShowActionError(r.Error!);
            return false;
        }
        _owner.SetRunning(null, launchedHere: true);
        return true;
    }

    private void ShowActionError(Exception ex)
    {
        if (ex is OperationCanceledException) return;
        var text = ex switch
        {
            BusyBarApiException api when api.ErrorIs("API version mismatch, please update firmware") => AppsStrings.LaunchVersion,
            BusyBarApiException api when api.ErrorIs("not started due to low priority") => AppsStrings.LaunchPriority,
            BusyBarApiException api when api.ErrorIs("Operations Queued") => AppsStrings.DeleteQueued,
            _ => ErrorText.Friendly(ex),
        };
        Dialogs.ShowToast(text, ToastKind.Error);
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        var ok = await Dialogs.ConfirmAsync(string.Format(CultureInfo.CurrentCulture, AppsStrings.DeleteTitle, Name), AppsStrings.DeleteText, AppsStrings.Delete, destructive: true);
        if (!ok) return;
        IsWorking = true;
        try
        {
            var r = await Session.TryAsync((c, t) => c.Apps.DeleteAsync(Info.Id, t));
            if (!r.Ok)
            {
                ShowActionError(r.Error!);
                return;
            }
            if (IsRunning) _owner.SetRunning(null, launchedHere: true);
            Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, AppsStrings.Deleted, Name), ToastKind.Success);
            await _owner.OnAppDeletedAsync();
        }
        finally { IsWorking = false; }
    }
}
