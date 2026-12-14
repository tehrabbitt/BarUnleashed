// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using BarUnleashed.Core.Models;
using BarUnleashed.Link.Screen;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Tools;

public sealed record RemoteKey(InputKey Key, string Label, string? Icon, string Shortcut, RemoteToolViewModel Owner);

public sealed partial class RemoteToolViewModel : ToolViewModel
{
    public static readonly TimeSpan BackPollInterval = TimeSpan.FromSeconds(2.5);
    private CancellationTokenSource? _poll;

    public RemoteToolViewModel(ToolsPageViewModel owner) : base(owner)
    {
        NavKeys =
        [
            new(InputKey.Back, ToolsStrings.KeyBack, "Icon.ArrowBack", "Esc", this),
            new(InputKey.Up, ToolsStrings.KeyUp, null, "↑", this),
            new(InputKey.Ok, ToolsStrings.KeyOk, null, "Enter", this),
            new(InputKey.Down, ToolsStrings.KeyDown, null, "↓", this),
            new(InputKey.Start, ToolsStrings.KeyStart, "Icon.Play", "Space", this),
        ];
        SwitchKeys =
        [
            new(InputKey.Busy, ToolsStrings.KeyBusy, null, "1", this),
            new(InputKey.Custom, ToolsStrings.KeyCustom, null, "2", this),
            new(InputKey.Off, ToolsStrings.KeyOff, null, "3", this),
            new(InputKey.Apps, ToolsStrings.KeyApps, null, "4", this),
            new(InputKey.Settings, ToolsStrings.KeySettings, null, "5", this),
        ];
        Session.PropertyChanged += OnSession;
        Front = Session.FrontImage;
    }

    public IReadOnlyList<RemoteKey> NavKeys { get; }
    public IReadOnlyList<RemoteKey> SwitchKeys { get; }

    [ObservableProperty] public partial ScreenImage? Front { get; private set; }
    [ObservableProperty] public partial WriteableBitmap? Back { get; private set; }
    [ObservableProperty] public partial string? LastSent { get; private set; }

    public bool HasBack => Back is not null;
    public bool IsLive => Session.IsConnected;
    public override bool IsReady => !Session.IsConnected || (Front is not null && Back is not null);

    partial void OnBackChanged(WriteableBitmap? value) => OnPropertyChanged(nameof(HasBack));

    private void OnSession(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Session.FrontImage)) Front = Session.FrontImage;
    }

    internal override void OnConnectionChanged()
    {
        OnPropertyChanged(nameof(IsLive));
        if (IsActive && Session.IsConnected) StartPolling();
    }

    protected override Task OnActivatedAsync()
    {
        StartPolling();
        return Task.CompletedTask;
    }

    protected override void OnDeactivated() => _poll?.Cancel();

    private void StartPolling()
    {
        _poll?.Cancel();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(Token);
        _poll = cts;
        _ = PollAsync(cts.Token);
    }

    private async Task PollAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && Session.IsConnected)
        {
            var frame = await Session.RunAsync((c, t) => c.Screen.GetFrameAsync(DisplayId.Back, t), toastErrors: false, ct);
            if (frame is not null && !ct.IsCancellationRequested) Back = ToBitmap(frame);
            try { await Task.Delay(BackPollInterval, ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    internal static WriteableBitmap ToBitmap(ScreenFrame frame)
    {
        var rgba = frame.ToRgba();
        var bmp = new WriteableBitmap(new PixelSize(frame.Width, frame.Height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Premul);
        using var fb = bmp.Lock();
        for (var y = 0; y < frame.Height; y++)
            Marshal.Copy(rgba, y * frame.Width * 4, fb.Address + y * fb.RowBytes, frame.Width * 4);
        return bmp;
    }

    [RelayCommand]
    private async Task SendAsync(RemoteKey? key)
    {
        if (key is null) return;
        if (await Session.RunAsync((c, t) => c.Input.SendKeyAsync(key.Key, t), ct: Token))
            LastSent = string.Format(CultureInfo.CurrentCulture, ToolsStrings.Sent, key.Label);
    }

    public bool HandleKey(Key key)
    {
        InputKey? k = key switch
        {
            Key.Up => InputKey.Up,
            Key.Down => InputKey.Down,
            Key.Enter => InputKey.Ok,
            Key.Escape or Key.Back => InputKey.Back,
            Key.Space => InputKey.Start,
            Key.D1 or Key.NumPad1 => InputKey.Busy,
            Key.D2 or Key.NumPad2 => InputKey.Custom,
            Key.D3 or Key.NumPad3 => InputKey.Off,
            Key.D4 or Key.NumPad4 => InputKey.Apps,
            Key.D5 or Key.NumPad5 => InputKey.Settings,
            _ => null,
        };
        if (k is null || !Session.IsConnected) return false;
        var rk = NavKeys.Concat(SwitchKeys).First(x => x.Key == k);
        _ = SendCommand.ExecuteAsync(rk);
        return true;
    }
}
