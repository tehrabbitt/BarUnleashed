// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Services;

public enum ToastKind { Info, Success, Warning, Error }

public enum BannerKind { Info, Warning, Error, Accent }

public sealed partial class ToastItem : ObservableObject
{
    public required string Message { get; init; }
    public ToastKind Kind { get; init; }
    public string? ActionText { get; init; }
    public IRelayCommand? ActionCommand { get; init; }
    public IRelayCommand DismissCommand { get; internal set; } = null!;
    public bool HasAction => ActionText is not null;
    public string IconKey => Kind switch
    {
        ToastKind.Success => "Icon.CheckCircle",
        ToastKind.Warning => "Icon.Alert",
        ToastKind.Error => "Icon.Error",
        _ => "Icon.InfoFill",
    };
}

public sealed partial class BannerItem : ObservableObject
{
    public required string Id { get; init; }
    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Text { get; set; } = "";
    public BannerKind Kind { get; init; } = BannerKind.Warning;
    public string? ActionText { get; init; }
    public IRelayCommand? ActionCommand { get; init; }
    public bool CanDismiss { get; init; }
    public Action? OnDismiss { get; init; }
    public IRelayCommand DismissCommand { get; internal set; } = null!;
    public bool HasAction => ActionText is not null;
    public string IconKey => Kind switch
    {
        BannerKind.Error => "Icon.Error",
        BannerKind.Accent => "Icon.Sparkles",
        BannerKind.Info => "Icon.InfoFill",
        _ => "Icon.Alert",
    };
}

public sealed partial class SheetRequest : ObservableObject
{
    private readonly TaskCompletionSource<object?> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public required string Title { get; init; }
    public required object Content { get; init; }
    public double MaxWidth { get; init; } = 560;
    public Task<object?> Completion => _done.Task;
    public IRelayCommand CloseCommand { get; internal set; } = null!;
    internal void Complete(object? result) => _done.TrySetResult(result);
}

/// <summary>Toasts, banners, sheets and confirmations. Call from the UI thread.</summary>
public sealed partial class DialogService : ObservableObject
{
    private readonly Stack<SheetRequest> _sheets = new();

    public ObservableCollection<ToastItem> Toasts { get; } = [];
    public ObservableCollection<BannerItem> Banners { get; } = [];

    [ObservableProperty] public partial SheetRequest? CurrentSheet { get; private set; }

    public void ShowToast(string message, ToastKind kind = ToastKind.Info, string? actionText = null, Action? action = null, TimeSpan? duration = null)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => ShowToast(message, kind, actionText, action, duration));
            return;
        }
        if (Toasts.Any(t => t.Message == message)) return;
        ToastItem? item = null;
        item = new ToastItem
        {
            Message = message,
            Kind = kind,
            ActionText = actionText,
            ActionCommand = action is null ? null : new RelayCommand(() => { action(); Toasts.Remove(item!); }),
        };
        item.DismissCommand = new RelayCommand(() => Toasts.Remove(item));
        Toasts.Add(item);
        while (Toasts.Count > 4) Toasts.RemoveAt(0);
        var timer = new DispatcherTimer { Interval = duration ?? TimeSpan.FromSeconds(kind == ToastKind.Error ? 7 : 4) };
        timer.Tick += (_, _) => { timer.Stop(); Toasts.Remove(item); };
        timer.Start();
    }

    public void ShowError(Exception ex)
    {
        if (ErrorText.IsCancellation(ex)) return;
        ShowToast(ErrorText.Friendly(ex), ToastKind.Error);
    }

    /// <summary>Adds or replaces the banner with the same id.</summary>
    public void SetBanner(BannerItem banner)
    {
        banner.DismissCommand = new RelayCommand(() => { banner.OnDismiss?.Invoke(); ClearBanner(banner.Id); });
        var existing = Banners.FirstOrDefault(b => b.Id == banner.Id);
        if (existing is null) Banners.Add(banner);
        else if (existing.Title != banner.Title || existing.Text != banner.Text) Banners[Banners.IndexOf(existing)] = banner;
    }

    public void ClearBanner(string id)
    {
        var existing = Banners.FirstOrDefault(b => b.Id == id);
        if (existing is not null) Banners.Remove(existing);
    }

    public bool HasBanner(string id) => Banners.Any(b => b.Id == id);

    /// <summary>
    /// Shows content in a sheet over the window. Content is a Control or a view model registered in <see cref="ViewRegistry"/>.
    /// Completes with the value passed to <see cref="CloseSheet"/>, or null when dismissed.
    /// </summary>
    public Task<object?> ShowSheetAsync(string title, object content, double maxWidth = 560)
    {
        var sheet = new SheetRequest { Title = title, Content = content, MaxWidth = maxWidth };
        sheet.CloseCommand = new RelayCommand(() => CloseSheet(null));
        _sheets.Push(sheet);
        CurrentSheet = sheet;
        return sheet.Completion;
    }

    public void CloseSheet(object? result = null)
    {
        if (_sheets.Count == 0) return;
        var sheet = _sheets.Pop();
        CurrentSheet = _sheets.Count > 0 ? _sheets.Peek() : null;
        sheet.Complete(result);
    }

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText, string cancelText = Strings.TimerCancel, bool destructive = false)
    {
        var vm = new ConfirmViewModel(this) { Message = message, ConfirmText = confirmText, CancelText = cancelText, Destructive = destructive };
        return await ShowSheetAsync(title, vm, 440) is true;
    }
}

public sealed partial class ConfirmViewModel(DialogService dialogs) : ObservableObject
{
    public string Message { get; init; } = "";
    public string ConfirmText { get; init; } = "";
    public string CancelText { get; init; } = "";
    public bool Destructive { get; init; }

    [RelayCommand] private void Confirm() => dialogs.CloseSheet(true);
    [RelayCommand] private void Cancel() => dialogs.CloseSheet(false);
}
