// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Net;
using Avalonia.Media.Imaging;
using BarUnleashed.App.Services;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Apps;

public enum InstallStage { Uploading, Checking, Review, Installing, Failed }

public sealed record InstallFailure(string Message, IReadOnlyList<string> Steps);

/// <summary>Maps stage and install errors (error_code from POST /api/apps/stage, see spec 02 section 2.13) to friendly text.</summary>
public static class InstallErrors
{
    public static InstallFailure From(Exception ex) => ex switch
    {
        BusyBarApiException api => FromApi(api),
        BusyBarTimeoutException => new(AppsStrings.ErrTimeout, [AppsStrings.StepCable]),
        BusyBarConnectionException or HttpRequestException or IOException => new(AppsStrings.ErrConnection, [AppsStrings.StepCable]),
        _ => new(ErrorText.Friendly(ex), [AppsStrings.StepRetry]),
    };

    private static InstallFailure FromApi(BusyBarApiException api) => api.ErrorCode switch
    {
        "unpack_error" => new(AppsStrings.ErrUnpack, [AppsStrings.StepRebuild]),
        "manifest_error" => new(AppsStrings.ErrManifest, [AppsStrings.StepManifest]),
        "api_mismatch" => new(AppsStrings.ErrApi, [AppsStrings.StepFirmware, AppsStrings.StepApi]),
        "storage_error" => new(AppsStrings.ErrStorage, [AppsStrings.StepSpace]),
        "timeout" => new(AppsStrings.ErrTimeout, [AppsStrings.StepCable]),
        "app_running" => new(AppsStrings.ErrRunning, [AppsStrings.StepStop]),
        "queue_full" => new(AppsStrings.ErrQueueFull, [AppsStrings.StepRetry]),
        "not_found" or "cancelled" => new(AppsStrings.ErrExpired, [AppsStrings.StepRetry]),
        _ when api.StatusCode == HttpStatusCode.RequestEntityTooLarge => new(AppsStrings.ErrTooLarge, [AppsStrings.StepRebuild]),
        _ when api.StatusCode == HttpStatusCode.RequestTimeout => new(AppsStrings.ErrTimeout, [AppsStrings.StepCable]),
        _ when api.StatusCode == (HttpStatusCode)508 => new(AppsStrings.ErrStorage, [AppsStrings.StepSpace]),
        _ => new(string.Format(CultureInfo.CurrentCulture, AppsStrings.ErrGeneric, api.ErrorCode ?? api.Error ?? ((int)api.StatusCode).ToString(CultureInfo.InvariantCulture)), [AppsStrings.StepRetry]),
    };

    public static int CompareVersions(string? a, string? b)
    {
        static int[] Parts(string? v) => (v ?? "").Split('.').Select(p => int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0).Concat([0, 0, 0]).Take(3).ToArray();
        var x = Parts(a);
        var y = Parts(b);
        for (var i = 0; i < 3; i++)
            if (x[i] != y[i]) return x[i].CompareTo(y[i]);
        return 0;
    }
}

/// <summary>Sheet: upload (stage), review the manifest, install.</summary>
public sealed partial class AppInstallViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly byte[] _data;
    private readonly CancellationTokenSource _cts = new();
    private long _installKey;

    public AppInstallViewModel(AppServices services, string fileName, byte[] data)
    {
        _services = services;
        _data = data;
        FileName = fileName;
        TotalText = FormatBytes(data.LongLength);
    }

    /// <summary>Demo only: stop at the upload state.</summary>
    internal bool HoldUpload { get; init; }

    public string FileName { get; }
    public string TotalText { get; }

    [ObservableProperty] public partial InstallStage Stage { get; private set; } = InstallStage.Uploading;
    [ObservableProperty] public partial double Progress { get; private set; }
    [ObservableProperty] public partial string ProgressText { get; private set; } = "";
    [ObservableProperty] public partial AppInfo? Staged { get; private set; }
    [ObservableProperty] public partial AppInfo? Existing { get; private set; }
    [ObservableProperty] public partial Bitmap? Icon { get; private set; }
    [ObservableProperty] public partial InstallFailure? Failure { get; private set; }

    public bool IsUploading => Stage is InstallStage.Uploading or InstallStage.Checking;
    public bool IsReview => Stage is InstallStage.Review or InstallStage.Installing;
    public bool IsInstalling => Stage == InstallStage.Installing;
    public bool IsFailed => Stage == InstallStage.Failed;
    public bool CanInstall => Stage == InstallStage.Review;
    public string UploadTitle => Stage == InstallStage.Checking ? AppsStrings.Checking : AppsStrings.Uploading;
    public bool IsIndeterminate => Stage == InstallStage.Checking;

    public string AppName => Staged is { } s ? (string.IsNullOrWhiteSpace(s.Name) ? s.Id : s.Name!) : "";
    public string AppId => Staged?.Id ?? "";
    public string AppAuthor => string.IsNullOrWhiteSpace(Staged?.Author) ? "" : Staged!.Author!;
    public bool HasAuthor => AppAuthor.Length > 0;
    public string AppApi => Staged?.ApiVersion ?? "";
    public bool HasApi => AppApi.Length > 0;
    public string AppDescription => string.IsNullOrWhiteSpace(Staged?.Description) ? AppsStrings.NoDescription : Staged!.Description!;
    public bool IsDebug => Staged?.IsDebug == true;
    public bool IsUpdate => Existing is not null;
    public bool HasIcon => Icon is not null;
    public string KindText => Existing is null ? AppsStrings.ReviewNew
        : InstallErrors.CompareVersions(Staged?.Version, Existing.Version) switch
        {
            > 0 => AppsStrings.ReviewUpdate,
            0 => AppsStrings.ReviewReinstall,
            _ => AppsStrings.ReviewDowngrade,
        };
    public string VersionText => Existing is null
        ? Staged?.Version ?? ""
        : string.Format(CultureInfo.CurrentCulture, AppsStrings.ReviewVersionChange, Existing.Version, Staged?.Version);
    public string InstallText => Existing is null ? AppsStrings.Install : AppsStrings.UpdateAction;
    public string FailureMessage => Failure?.Message ?? "";
    public IReadOnlyList<string> FailureSteps => Failure?.Steps ?? [];

    partial void OnStageChanged(InstallStage value)
    {
        foreach (var p in new[] { nameof(IsUploading), nameof(IsReview), nameof(IsInstalling), nameof(IsFailed), nameof(CanInstall), nameof(UploadTitle), nameof(IsIndeterminate) })
            OnPropertyChanged(p);
    }

    partial void OnStagedChanged(AppInfo? value) => RaiseManifest();
    partial void OnExistingChanged(AppInfo? value) => RaiseManifest();
    partial void OnIconChanged(Bitmap? value) => OnPropertyChanged(nameof(HasIcon));
    partial void OnFailureChanged(InstallFailure? value)
    {
        OnPropertyChanged(nameof(FailureMessage));
        OnPropertyChanged(nameof(FailureSteps));
    }

    private void RaiseManifest()
    {
        foreach (var p in new[] { nameof(AppName), nameof(AppId), nameof(AppAuthor), nameof(HasAuthor), nameof(AppApi), nameof(HasApi), nameof(AppDescription),
                     nameof(IsDebug), nameof(IsUpdate), nameof(KindText), nameof(VersionText), nameof(InstallText) })
            OnPropertyChanged(p);
    }

    public async Task StartAsync()
    {
        Stage = InstallStage.Uploading;
        Progress = 0;
        ProgressText = string.Format(CultureInfo.CurrentCulture, AppsStrings.ProgressFormat, FormatBytes(0), TotalText);
        if (HoldUpload)
        {
            Progress = 42;
            ProgressText = string.Format(CultureInfo.CurrentCulture, AppsStrings.ProgressFormat, FormatBytes(_data.LongLength * 42 / 100), TotalText);
            return;
        }
        var progress = new Progress<long>(sent =>
        {
            Progress = _data.Length == 0 ? 100 : sent * 100.0 / _data.Length;
            ProgressText = string.Format(CultureInfo.CurrentCulture, AppsStrings.ProgressFormat, FormatBytes(sent), TotalText);
            if (sent >= _data.Length && Stage == InstallStage.Uploading) Stage = InstallStage.Checking;
        });
        var r = await _services.Session.TryAsync((c, t) => c.Apps.StageAsync(new MemoryStream(_data, writable: false), _data.LongLength, progress, t), _cts.Token);
        if (_cts.IsCancellationRequested) return;
        if (!r.Ok || r.Value is null)
        {
            Fail(r.Error ?? new InvalidOperationException(Strings.ErrorNoDevice));
            return;
        }
        _installKey = r.Value.InstallKey;
        Staged = r.Value.Staged ?? new AppInfo { Id = "?" };
        Existing = r.Value.Installed;
        Stage = InstallStage.Review;
        Icon = await AppIcons.LoadAsync(_services.Session, Staged.IconPath, "staged-" + _installKey, _cts.Token);
    }

    private void Fail(Exception ex)
    {
        Failure = ex is OperationCanceledException ? new InstallFailure(AppsStrings.ErrConnection, [AppsStrings.StepCable]) : InstallErrors.From(ex);
        Stage = InstallStage.Failed;
    }

    /// <summary>Demo only.</summary>
    internal void ShowFailure(InstallFailure failure)
    {
        Failure = failure;
        Stage = InstallStage.Failed;
    }

    [RelayCommand]
    private async Task InstallAsync()
    {
        if (Stage != InstallStage.Review || Staged is null) return;
        Stage = InstallStage.Installing;
        var r = await _services.Session.TryAsync((c, t) => c.Apps.InstallAsync(_installKey, t), _cts.Token);
        if (_cts.IsCancellationRequested) return;
        if (!r.Ok)
        {
            Failure = r.ApiError is { StatusCode: HttpStatusCode.BadRequest, ErrorCode: null }
                ? new InstallFailure(AppsStrings.ErrExpired, [AppsStrings.StepRetry])
                : InstallErrors.From(r.Error!);
            Stage = InstallStage.Failed;
            return;
        }
        var name = AppName;
        _services.Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, Existing is null ? AppsStrings.InstalledToast : AppsStrings.UpdatedToast, name), ToastKind.Success);
        _services.Dialogs.CloseSheet(Staged);
    }

    [RelayCommand]
    private void Cancel()
    {
        _cts.Cancel();
        _services.Dialogs.CloseSheet();
    }

    internal void Abort()
    {
        if (!_cts.IsCancellationRequested) _cts.Cancel();
    }

    public static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => string.Format(CultureInfo.CurrentCulture, "{0} B", bytes),
        < 1024 * 1024 => string.Format(CultureInfo.CurrentCulture, "{0:0.#} KB", bytes / 1024.0),
        _ => string.Format(CultureInfo.CurrentCulture, "{0:0.#} MB", bytes / (1024.0 * 1024)),
    };
}
