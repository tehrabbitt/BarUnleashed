// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text.RegularExpressions;
using BarUnleashed.App.Services;
using BarUnleashed.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Apps;

/// <summary>Sheet: POST /api/apps/queue with an install operation (newer firmware, Advanced mode).</summary>
public sealed partial class AppUrlInstallViewModel(AppServices services) : ObservableObject
{
    private static readonly Regex IdPattern = new("^[a-z0-9_-]+(\\.[a-z0-9_-]+){2,}$", RegexOptions.CultureInvariant);
    private static readonly Regex VersionPattern = new("^[0-9]+\\.[0-9]+\\.[0-9]+$", RegexOptions.CultureInvariant);

    [ObservableProperty] public partial string AppId { get; set; } = "";
    [ObservableProperty] public partial string Url { get; set; } = "";
    [ObservableProperty] public partial string Version { get; set; } = "";
    [ObservableProperty] public partial bool IsSending { get; private set; }

    public string? AppIdError => AppId.Length == 0 || IsValidId(AppId) ? null : AppsStrings.UrlBadId;
    public string? UrlError => Url.Length == 0 || IsValidUrl(Url) ? null : AppsStrings.UrlBadAddress;
    public string? VersionError => Version.Length == 0 || VersionPattern.IsMatch(Version.Trim()) ? null : AppsStrings.UrlBadVersion;
    public bool CanSend => !IsSending && IsValidId(AppId) && IsValidUrl(Url) && VersionError is null;

    public static bool IsValidId(string id) => id.Length <= 63 && IdPattern.IsMatch(id.Trim());
    public static bool IsValidUrl(string url) =>
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && !string.IsNullOrEmpty(u.Host);

    partial void OnAppIdChanged(string value) => Raise(nameof(AppIdError));
    partial void OnUrlChanged(string value) => Raise(nameof(UrlError));
    partial void OnVersionChanged(string value) => Raise(nameof(VersionError));
    partial void OnIsSendingChanged(bool value) => Raise(null);

    private void Raise(string? name)
    {
        if (name is not null) OnPropertyChanged(name);
        OnPropertyChanged(nameof(CanSend));
    }

    [RelayCommand]
    private async Task SendAsync()
    {
        if (!CanSend) return;
        IsSending = true;
        try
        {
            var id = AppId.Trim();
            var request = new AppQueueAddRequest
            {
                Operations = [new AppQueueRequestEntry { AppId = id, Operation = AppQueueOperation.InstallFrom(Url.Trim(), Version.Trim() is { Length: > 0 } v ? v : null) }],
            };
            var result = await services.Session.RunAsync((c, t) => c.Apps.EnqueueAsync(request, t));
            if (result is null) return;
            var entry = result.Result.FirstOrDefault();
            if (entry?.Error is { Length: > 0 } err)
            {
                services.Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, AppsStrings.UrlRefused, err.Replace('_', ' ')), ToastKind.Error);
                return;
            }
            services.Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, AppsStrings.UrlQueued, id), ToastKind.Success);
            services.Dialogs.CloseSheet(true);
        }
        finally
        {
            IsSending = false;
        }
    }

    [RelayCommand]
    private void Cancel() => services.Dialogs.CloseSheet();
}
