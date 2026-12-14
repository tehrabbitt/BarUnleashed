// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using BarUnleashed.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BarUnleashed.App.Pages.Tools;

public static class ToolsPage
{
    static ToolsPage()
    {
        ViewRegistry.Register<NamePromptViewModel, NamePromptView>();
    }

    public static PageDescriptor Descriptor { get; } =
        PageDescriptor.Create<ToolsPageView, ToolsPageViewModel>(PageIds.Tools, ToolsStrings.Page, "Icon.Wrench", 850, s => new ToolsPageViewModel(s))
        with { AdvancedOnly = true };
}

public abstract partial class ToolViewModel(ToolsPageViewModel owner) : ObservableObject
{
    public ToolsPageViewModel Owner { get; } = owner;
    protected AppServices Services => Owner.Services;
    protected DeviceSession Session => Owner.Services.Session;
    protected DialogService Dialogs => Owner.Services.Dialogs;
    protected CancellationToken Token { get; private set; }

    [ObservableProperty] public partial bool IsActive { get; private set; }

    internal void Activate(CancellationToken token)
    {
        if (IsActive) return;
        Token = token;
        IsActive = true;
        _ = OnActivatedAsync();
    }

    internal void Deactivate()
    {
        if (!IsActive) return;
        IsActive = false;
        OnDeactivated();
    }

    protected virtual Task OnActivatedAsync() => Task.CompletedTask;
    protected virtual void OnDeactivated() { }
    internal virtual void OnConnectionChanged() { }
    public virtual bool IsReady => true;
}

public sealed partial class ToolsPageViewModel : PageViewModel
{
    private CancellationTokenSource? _tabCts;
    private bool _demoPending;

    public ToolsPageViewModel(AppServices services) : base(services)
    {
        Remote = new RemoteToolViewModel(this);
        Files = new FilesToolViewModel(this);
        Console = new ConsoleToolViewModel(this);
        Logs = new LogsToolViewModel(this);
        Session.PropertyChanged += OnSession;
        IsConnected = Session.IsConnected;
    }

    public RemoteToolViewModel Remote { get; }
    public FilesToolViewModel Files { get; }
    public ConsoleToolViewModel Console { get; }
    public LogsToolViewModel Logs { get; }

    public IReadOnlyList<string> TabNames { get; } = [ToolsStrings.TabRemote, ToolsStrings.TabFiles, ToolsStrings.TabConsole, ToolsStrings.TabLogs];

    [ObservableProperty] public partial int TabIndex { get; set; }
    [ObservableProperty] public partial bool IsConnected { get; private set; }

    public bool IsRemote => TabIndex == 0;
    public bool IsFiles => TabIndex == 1;
    public bool IsConsole => TabIndex == 2;
    public bool IsLogs => TabIndex == 3;
    public ToolViewModel CurrentTool => TabIndex switch { 1 => Files, 2 => Console, 3 => Logs, _ => Remote };

    public override bool IsReadyForScreenshot => IsLoaded && !_demoPending && CurrentTool.IsReady;

    partial void OnTabIndexChanged(int value)
    {
        foreach (var p in new[] { nameof(IsRemote), nameof(IsFiles), nameof(IsConsole), nameof(IsLogs), nameof(CurrentTool) }) OnPropertyChanged(p);
        if (IsLoaded) ActivateCurrent();
    }

    private void OnSession(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DeviceSession.Status)) return;
        IsConnected = Session.IsConnected;
        foreach (var t in new ToolViewModel[] { Remote, Files, Console, Logs }) t.OnConnectionChanged();
    }

    private void ActivateCurrent()
    {
        _tabCts?.Cancel();
        _tabCts = CancellationTokenSource.CreateLinkedTokenSource(PageToken);
        foreach (var t in new ToolViewModel[] { Remote, Files, Console, Logs })
            if (t != CurrentTool) t.Deactivate();
        CurrentTool.Activate(_tabCts.Token);
    }

    protected override async Task OnNavigatedToAsync(object? parameter, CancellationToken ct)
    {
        IsConnected = Session.IsConnected;
        var demo = Services.Options.Demo;
        if (demo is not null && demo.StartsWith("tools", StringComparison.Ordinal))
            TabIndex = demo switch
            {
                _ when demo.StartsWith("tools-files", StringComparison.Ordinal) => 1,
                _ when demo.StartsWith("tools-console", StringComparison.Ordinal) => 2,
                _ when demo.StartsWith("tools-logs", StringComparison.Ordinal) => 3,
                _ => 0,
            };
        if (demo is not null && Services.Options.Simulator && demo.StartsWith("tools", StringComparison.Ordinal))
        {
            _demoPending = true;
            try
            {
                for (var i = 0; i < 200 && !Session.IsConnected; i++) await Task.Delay(50, ct);
                await Task.Delay(300, ct);
                ActivateCurrent();
                await ToolsDemo.RunAsync(this, demo, ct);
            }
            finally
            {
                _demoPending = false;
            }
            return;
        }
        ActivateCurrent();
    }

    protected override void OnNavigatedFrom()
    {
        _tabCts?.Cancel();
        foreach (var t in new ToolViewModel[] { Remote, Files, Console, Logs }) t.Deactivate();
    }

    public override void Dispose()
    {
        Session.PropertyChanged -= OnSession;
        _tabCts?.Cancel();
        base.Dispose();
    }
}
