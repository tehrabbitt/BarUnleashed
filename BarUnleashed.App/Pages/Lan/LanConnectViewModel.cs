// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using BarUnleashed.Link.Discovery;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Lan;

public enum LanConnectState { Checking, NeedsSecret, WrongSecret, Connecting, Connected, Locked, Unreachable, Failed }

/// <summary>Sheet that connects to one bar over the LAN, asking for the password when the bar wants one.</summary>
public sealed partial class LanConnectViewModel : ObservableObject
{
    private readonly LanPairing _pairing;
    private readonly string? _storedToken;
    private readonly Func<DeviceEndpoint, Task>? _onConnected;
    private readonly Action<object?>? _close;
    private DeviceEndpoint? _endpoint;

    public LanConnectViewModel(LanPairing pairing, Uri baseUri, string? barName, string? storedToken,
        Func<DeviceEndpoint, Task>? onConnected = null, Action<object?>? close = null)
    {
        _pairing = pairing;
        BaseUri = baseUri;
        BarName = string.IsNullOrWhiteSpace(barName) ? baseUri.Authority : barName;
        _storedToken = storedToken;
        _onConnected = onConnected;
        _close = close;
    }

    public Uri BaseUri { get; }
    public string BarName { get; }
    public string Address => BaseUri.Authority;
    public DeviceEndpoint? Endpoint => _endpoint;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChecking), nameof(IsBusy), nameof(ShowSecret), nameof(IsWrong), nameof(IsConnected), nameof(IsLocked),
        nameof(IsUnreachable), nameof(IsFailed), nameof(ShowConnectButton), nameof(ShowRetry), nameof(CanSubmit))]
    public partial LanConnectState State { get; private set; } = LanConnectState.Checking;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSubmit))]
    public partial string Secret { get; set; } = "";

    [ObservableProperty] public partial string Message { get; private set; } = "";
    [ObservableProperty] public partial bool TokenSaved { get; private set; }
    [ObservableProperty] public partial bool IsOpen { get; private set; }

    public bool IsChecking => State is LanConnectState.Checking or LanConnectState.Connecting;
    public bool IsBusy => IsChecking;
    public bool ShowSecret => State is LanConnectState.NeedsSecret or LanConnectState.WrongSecret or LanConnectState.Connecting;
    public bool IsWrong => State == LanConnectState.WrongSecret;
    public bool IsConnected => State == LanConnectState.Connected;
    public bool IsLocked => State == LanConnectState.Locked;
    public bool IsUnreachable => State == LanConnectState.Unreachable;
    public bool IsFailed => State == LanConnectState.Failed;
    public bool ShowConnectButton => ShowSecret;
    public bool ShowRetry => State is LanConnectState.Locked or LanConnectState.Unreachable or LanConnectState.Failed;
    public bool CanSubmit => ShowSecret && State != LanConnectState.Connecting && Secret.Trim().Length >= 4;

    public string Title => string.Format(CultureInfo.CurrentCulture, LanStrings.SheetTitle, BarName);

    /// <summary>Checks the bar: open access connects at once, a stored token is tried, otherwise the password is asked for.</summary>
    public async Task StartAsync(CancellationToken ct = default)
    {
        State = LanConnectState.Checking;
        Message = LanStrings.SheetChecking;
        var r = await _pairing.ConnectAsync(BaseUri, _storedToken, ct);
        if (r.Outcome == LanConnectOutcome.WrongSecret && _storedToken is not null)
        {
            State = LanConnectState.NeedsSecret;
            Message = LanStrings.SheetSecretStale;
            return;
        }
        await ApplyAsync(r);
    }

    [RelayCommand]
    private async Task Submit()
    {
        if (!CanSubmit) return;
        State = LanConnectState.Connecting;
        Message = LanStrings.SheetConnecting;
        await ApplyAsync(await _pairing.ConnectAsync(BaseUri, Secret, CancellationToken.None));
    }

    [RelayCommand]
    private Task Retry() => StartAsync();

    [RelayCommand]
    private void Cancel() => _close?.Invoke(null);

    [RelayCommand]
    private void Done() => _close?.Invoke(_endpoint);

    private async Task ApplyAsync(LanConnectResult r)
    {
        switch (r.Outcome)
        {
            case LanConnectOutcome.Connected:
                _endpoint = r.Endpoint;
                TokenSaved = r.TokenSaved;
                IsOpen = r.IsOpen;
                Secret = "";
                Message = r.IsOpen ? LanStrings.SheetOpenNote
                    : r.TokenSaved ? LanStrings.SheetConnectedText : LanStrings.SheetConnectedMemory;
                State = LanConnectState.Connected;
                if (_onConnected is not null && r.Endpoint is not null) await _onConnected(r.Endpoint);
                break;
            case LanConnectOutcome.NeedsSecret:
                Message = LanStrings.SheetSecretHelp;
                State = LanConnectState.NeedsSecret;
                break;
            case LanConnectOutcome.WrongSecret:
                Message = LanStrings.SheetWrong;
                State = LanConnectState.WrongSecret;
                break;
            case LanConnectOutcome.Locked:
                Message = LanStrings.SheetLockedText;
                State = LanConnectState.Locked;
                break;
            case LanConnectOutcome.Unreachable:
                Message = LanStrings.SheetUnreachableText;
                State = LanConnectState.Unreachable;
                break;
            default:
                Message = string.Format(CultureInfo.CurrentCulture, LanStrings.SheetFailed, r.Detail);
                State = LanConnectState.Failed;
                break;
        }
    }
}
