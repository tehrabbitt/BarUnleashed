// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using Avalonia.Controls;
using BarUnleashed.App.Pages;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BarUnleashed.App.Services;

public sealed class PageHost(PageDescriptor descriptor, PageViewModel viewModel, Control view)
{
    public PageDescriptor Descriptor { get; } = descriptor;
    public PageViewModel ViewModel { get; } = viewModel;
    public Control View { get; } = view;
}

public sealed partial class NavigationService : ObservableObject
{
    private readonly AppServices _services;
    private readonly Dictionary<string, PageDescriptor> _pages = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PageHost> _alive = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stack<(string Id, object? Parameter)> _history = new();

    public NavigationService(AppServices services)
    {
        _services = services;
        services.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsService.AdvancedMode)) RebuildLists();
        };
    }

    public ObservableCollection<PageDescriptor> NavigationPages { get; } = [];
    public ObservableCollection<PageDescriptor> HomeTiles { get; } = [];
    public IEnumerable<PageDescriptor> AllPages => _pages.Values.OrderBy(p => p.Order);

    [ObservableProperty] public partial PageHost? Current { get; private set; }
    [ObservableProperty] public partial bool CanGoBack { get; private set; }

    public string? CurrentId => Current?.Descriptor.Id;

    public event EventHandler<PageHost>? Navigated;

    /// <summary>Registers a page. A later registration with the same id replaces the earlier one (real pages replace placeholders).</summary>
    public void Register(PageDescriptor page)
    {
        _pages[page.Id] = page;
        RebuildLists();
    }

    public bool IsRegistered(string id) => _pages.TryGetValue(id, out var p) && !p.IsPlaceholder;

    public PageDescriptor? Find(string id) => _pages.GetValueOrDefault(id);

    public void RebuildLists()
    {
        var advanced = _services.Settings.AdvancedMode;
        Sync(NavigationPages, AllPages.Where(p => p.ShowInNavigation && !p.IsPlaceholder && (advanced || !p.AdvancedOnly)));
        Sync(HomeTiles, AllPages.Where(p => p.HomeTileText is not null && (advanced || !p.AdvancedOnly)));
    }

    private static void Sync(ObservableCollection<PageDescriptor> target, IEnumerable<PageDescriptor> source)
    {
        var list = source.ToList();
        if (target.SequenceEqual(list)) return;
        target.Clear();
        foreach (var p in list) target.Add(p);
    }

    /// <summary>Shows a page. Unknown ids show the placeholder page. Returns false only when the id is empty.</summary>
    public bool Navigate(string id, object? parameter = null) => NavigateCore(id, parameter, addToHistory: true);

    public void GoBack()
    {
        if (_history.Count == 0) return;
        var (id, parameter) = _history.Pop();
        NavigateCore(id, parameter, addToHistory: false);
        CanGoBack = _history.Count > 0;
    }

    private bool NavigateCore(string id, object? parameter, bool addToHistory)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        if (Current?.Descriptor.Id.Equals(id, StringComparison.OrdinalIgnoreCase) == true && parameter is null) return true;
        var descriptor = _pages.GetValueOrDefault(id) ?? PageDescriptor.Placeholder(id, id, "Icon.Sparkles", 1000);

        var previous = Current;
        if (previous is not null)
        {
            previous.ViewModel.Deactivate();
            if (addToHistory) _history.Push((previous.Descriptor.Id, null));
            if (!previous.Descriptor.KeepAlive)
            {
                _alive.Remove(previous.Descriptor.Id);
                previous.ViewModel.Dispose();
            }
        }

        if (!_alive.TryGetValue(descriptor.Id, out var host))
        {
            var vm = descriptor.CreateViewModel(_services);
            var view = descriptor.CreateView();
            view.DataContext = vm;
            host = new PageHost(descriptor, vm, view);
            if (descriptor.KeepAlive) _alive[descriptor.Id] = host;
        }

        while (_history.Count > 30) TrimHistory();
        CanGoBack = _history.Count > 0;
        Current = host;
        OnPropertyChanged(nameof(CurrentId));
        _ = host.ViewModel.ActivateAsync(parameter);
        Navigated?.Invoke(this, host);
        return true;
    }

    private void TrimHistory()
    {
        var items = _history.Reverse().Skip(1).ToList();
        _history.Clear();
        foreach (var i in items) _history.Push(i);
    }
}
