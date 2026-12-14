// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.App.Modules;
using BarUnleashed.App.Pages;
using BarUnleashed.Link.Discovery;

namespace BarUnleashed.App.Services;

/// <summary>
/// Composition root. One instance per process, available as <see cref="Current"/> and passed to every page factory.
/// Modules add their own singletons with <see cref="Add{T}"/> and read others with <see cref="Get{T}"/>.
/// </summary>
public sealed class AppServices : IServiceProvider, IAsyncDisposable
{
    private readonly Dictionary<Type, object> _extra = new();
    private readonly List<IAppModule> _modules = [];

    private AppServices(AppOptions options, UsbProbeOptions? usb)
    {
        Options = options;
        Settings = new SettingsService(options.SettingsPath ?? (options.IsHeadless ? Path.Combine(Path.GetTempPath(), $"barunleashed-shot-{Environment.ProcessId}.json") : null),
            persist: !options.IsHeadless);
        if (options.Advanced) Settings.AdvancedMode = true;
        Dialogs = new DialogService();
        Session = new DeviceSession(Settings, Dialogs, usb);
        Timer = new TimerFacade(Session, Dialogs);
        Navigation = new NavigationService(this);
        Banners = new SessionBanners(this);
    }

    public static AppServices Current { get; private set; } = null!;

    public AppOptions Options { get; }
    public SettingsService Settings { get; }
    public DialogService Dialogs { get; }
    public DeviceSession Session { get; }
    public TimerFacade Timer { get; }
    public NavigationService Navigation { get; }
    public SessionBanners Banners { get; }
    public TrayService? Tray { get; internal set; }
    public IReadOnlyList<IAppModule> Modules => _modules;

    /// <summary>Builds every service, registers the pages and initialises the modules. Call on the UI thread.</summary>
    public static AppServices Create(AppOptions options, UsbProbeOptions? usb = null)
    {
        var s = new AppServices(options, usb);
        Current = s;
        RegisterCoreViews();
        foreach (var page in PageCatalog.All) s.Navigation.Register(page);
        foreach (var factory in ModuleCatalog.All)
        {
            IAppModule? module;
            try { module = factory(); }
            catch (Exception) { continue; }
            if (module is null) continue;
            module.Initialize(s);
            foreach (var page in module.Pages) s.Navigation.Register(page);
            s._modules.Add(module);
        }
        return s;
    }

    private static void RegisterCoreViews()
    {
        ViewRegistry.Register<ConfirmViewModel, Shell.ConfirmView>();
        ViewRegistry.Register<Pages.Timer.TimerProfileEditorViewModel, Pages.Timer.TimerProfileEditorView>();
        ViewRegistry.Register<Pages.About.TextDocumentViewModel, Pages.About.TextDocumentView>();
    }

    public async Task StartModulesAsync(CancellationToken ct)
    {
        foreach (var m in _modules)
        {
            try { await m.StartAsync(ct); }
            catch (Exception ex) { Dialogs.ShowError(ex); }
        }
    }

    public void Add<T>(T instance) where T : class => _extra[typeof(T)] = instance;

    public T Get<T>() where T : class => TryGet<T>() ?? throw new InvalidOperationException($"Service {typeof(T).Name} is not registered.");

    public T? TryGet<T>() where T : class => (T?)GetService(typeof(T));

    public object? GetService(Type serviceType)
    {
        if (_extra.TryGetValue(serviceType, out var o)) return o;
        object? core = serviceType switch
        {
            _ when serviceType == typeof(AppServices) => this,
            _ when serviceType == typeof(AppOptions) => Options,
            _ when serviceType == typeof(SettingsService) => Settings,
            _ when serviceType == typeof(DialogService) => Dialogs,
            _ when serviceType == typeof(DeviceSession) => Session,
            _ when serviceType == typeof(TimerFacade) => Timer,
            _ when serviceType == typeof(NavigationService) => Navigation,
            _ when serviceType == typeof(TrayService) => Tray,
            _ => null,
        };
        return core;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var m in _modules)
        {
            try { await m.DisposeAsync(); } catch (Exception) { }
        }
        Tray?.Dispose();
        await Session.DisposeAsync();
    }
}
