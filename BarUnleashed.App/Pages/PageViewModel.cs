// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BarUnleashed.App.Pages;

/// <summary>Base class for page view models. Override the navigation hooks; use <see cref="PageToken"/> for calls.</summary>
public abstract partial class PageViewModel(AppServices services) : ObservableObject, IDisposable
{
    private CancellationTokenSource _cts = new();

    public AppServices Services { get; } = services;
    public DeviceSession Session => Services.Session;
    public DialogService Dialogs => Services.Dialogs;
    public NavigationService Navigation => Services.Navigation;

    /// <summary>Cancelled when the user leaves the page.</summary>
    protected CancellationToken PageToken => _cts.Token;

    [ObservableProperty] public partial bool IsBusy { get; protected set; }

    /// <summary>True once <see cref="OnNavigatedToAsync"/> finished. The screenshot switch waits for it.</summary>
    [ObservableProperty] public partial bool IsLoaded { get; private set; }

    /// <summary>Override when the page needs more than loading to look complete (for example live data).</summary>
    public virtual bool IsReadyForScreenshot => IsLoaded;

    internal async Task ActivateAsync(object? parameter)
    {
        if (_cts.IsCancellationRequested) _cts = new CancellationTokenSource();
        try
        {
            await OnNavigatedToAsync(parameter, _cts.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Dialogs.ShowError(ex);
        }
        catch (OperationCanceledException) { }
        IsLoaded = true;
    }

    internal void Deactivate()
    {
        _cts.Cancel();
        OnNavigatedFrom();
    }

    protected virtual Task OnNavigatedToAsync(object? parameter, CancellationToken ct) => Task.CompletedTask;

    protected virtual void OnNavigatedFrom() { }

    public virtual void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
        GC.SuppressFinalize(this);
    }
}
