// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Net;
using BarUnleashed.App.Services;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Wifi;

public sealed record SecurityOption(WifiSecurity Value, string Name)
{
    public static IReadOnlyList<SecurityOption> Requestable { get; } =
    [
        new(WifiSecurity.Wpa2, "WPA2"),
        new(WifiSecurity.Wpa2Wpa3, "WPA2/WPA3"),
        new(WifiSecurity.Wpa3, "WPA3"),
        new(WifiSecurity.WpaWpa2, "WPA/WPA2"),
        new(WifiSecurity.Wpa, "WPA"),
        new(WifiSecurity.Wep, "WEP"),
        new(WifiSecurity.Open, "Open (no password)"),
    ];

    public override string ToString() => Name;
}

/// <summary>Sheet to join a listed or hidden network, with optional fixed IP settings in Advanced mode.</summary>
public sealed partial class WifiConnectViewModel : ObservableObject
{
    private readonly AppServices _services;

    public WifiConnectViewModel(AppServices services, string? ssid, WifiSecurity security)
    {
        _services = services;
        IsHidden = ssid is null;
        Ssid = ssid ?? "";
        SelectedSecurity = SecurityOption.Requestable.FirstOrDefault(o => o.Value == security) ?? SecurityOption.Requestable[0];
    }

    public bool IsHidden { get; }
    public bool IsAdvanced => _services.Settings.AdvancedMode;
    public bool ViaLan => _services.Session.IsLan;
    public IReadOnlyList<SecurityOption> SecurityOptions => SecurityOption.Requestable;
    public string Title => IsHidden ? WifiStrings.SheetHiddenTitle : string.Format(CultureInfo.CurrentCulture, WifiStrings.SheetJoinTitle, Ssid);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanJoin))]
    public partial string Ssid { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen), nameof(NeedsPassword), nameof(PasswordRule), nameof(CanJoin), nameof(PasswordError))]
    public partial SecurityOption SelectedSecurity { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanJoin), nameof(PasswordError))]
    public partial string Password { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PasswordChar), nameof(RevealText))]
    public partial bool RevealPassword { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanJoin), nameof(IpError))]
    public partial bool UseStaticIp { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanJoin), nameof(IpError))]
    public partial string StaticAddress { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanJoin), nameof(IpError))]
    public partial string StaticMask { get; set; } = "255.255.255.0";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanJoin), nameof(IpError))]
    public partial string StaticGateway { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanJoin), nameof(IsIdle))]
    public partial bool IsJoining { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; private set; }

    [ObservableProperty] public partial bool IsWrongPassword { get; private set; }

    public bool IsIdle => !IsJoining;
    public bool HasError => !string.IsNullOrEmpty(Error);
    public bool IsOpen => SelectedSecurity.Value == WifiSecurity.Open;
    public bool NeedsPassword => !IsOpen;
    public char PasswordChar => RevealPassword ? '\0' : '•';
    public string RevealText => RevealPassword ? WifiStrings.HidePassword : WifiStrings.ShowPassword;
    public string PasswordRule => SelectedSecurity.Value == WifiSecurity.Wep ? WifiStrings.PasswordRuleWep : WifiStrings.PasswordRuleWpa;
    public string? PasswordError => Password.Length > 0 && !PasswordValid ? PasswordRule : null;
    public string? IpError => UseStaticIp && (StaticAddress.Length > 0 || StaticGateway.Length > 0) && !IpValid ? WifiStrings.InvalidIp : null;

    public bool CanJoin => !IsJoining && Ssid.Trim().Length > 0 && PasswordValid && (!UseStaticIp || IpValid);

    private bool PasswordValid => SelectedSecurity.Value switch
    {
        WifiSecurity.Open => true,
        WifiSecurity.Wep => Password.Length is 5 or 13 || (Password.Length is 10 or 26 && Password.All(Uri.IsHexDigit)),
        _ => Password.Length is >= 8 and <= 63 || (Password.Length == 64 && Password.All(Uri.IsHexDigit)),
    };

    private bool IpValid => IsIpv4(StaticAddress) && IsIpv4(StaticMask) && IsIpv4(StaticGateway);

    private static bool IsIpv4(string s) =>
        s.Count(c => c == '.') == 3 && IPAddress.TryParse(s.Trim(), out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork;

    [RelayCommand]
    private void ToggleReveal() => RevealPassword = !RevealPassword;

    [RelayCommand]
    private void Cancel() => _services.Dialogs.CloseSheet();

    [RelayCommand]
    private async Task Join()
    {
        if (!CanJoin) return;
        Error = null;
        IsWrongPassword = false;
        IsJoining = true;
        var request = new WifiConnectRequest
        {
            Ssid = Ssid.Trim(),
            Password = IsOpen ? "" : Password,
            Security = SelectedSecurity.Value,
            IpConfig = UseStaticIp ? WifiIpConfig.Static(StaticAddress.Trim(), StaticMask.Trim(), StaticGateway.Trim()) : WifiIpConfig.Dhcp,
        };
        var outcome = await _services.Session.RunAsync<string>(async (c, ct) =>
        {
            try
            {
                await c.Wifi.ConnectAsync(request, ct);
                return "";
            }
            catch (BusyBarApiException ex)
            {
                return Map(ex);
            }
        }, toastErrors: false);
        IsJoining = false;
        if (outcome is null)
        {
            Error = WifiStrings.ErrLostConnection;
            return;
        }
        if (outcome.Length > 0)
        {
            IsWrongPassword = outcome == WifiStrings.ErrWrongPassword;
            Error = outcome;
            return;
        }
        _services.Dialogs.CloseSheet(true);
        _services.Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, WifiStrings.Joined, request.Ssid), ToastKind.Success);
    }

    /// <summary>Shows the wrong password state without talking to the bar (used for screenshots).</summary>
    internal void ShowDemoError(string password)
    {
        Password = password;
        IsWrongPassword = true;
        Error = WifiStrings.ErrWrongPassword;
    }

    public static string Map(BusyBarApiException ex)
    {
        if (ex.ErrorIs("Authentication failed")) return WifiStrings.ErrWrongPassword;
        if (ex.ErrorIs("Access point not found")) return WifiStrings.ErrNotFound;
        if (ex.ErrorIs("DHCP error")) return WifiStrings.ErrDhcp;
        if (ex.ErrorIs("Command timed out")) return WifiStrings.ErrTimeout;
        if (ex.ErrorIs("Already connected")) return WifiStrings.ErrAlreadyConnected;
        return string.Format(CultureInfo.CurrentCulture, WifiStrings.ErrGeneric, ex.Error ?? ex.Message);
    }
}
