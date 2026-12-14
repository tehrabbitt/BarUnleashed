// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Reflection;
using System.Text;
using BarUnleashed.App.Services;
using BarUnleashed.App.Shell;
using BarUnleashed.Link.Screen;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.About;

public static class AboutPage
{
    public static PageDescriptor Descriptor { get; } =
        PageDescriptor.Create<AboutPageView, AboutPageViewModel>(PageIds.About, Strings.PageAbout, "Icon.Info", 900, s => new AboutPageViewModel(s))
        with { HomeTileText = Strings.HomeTileAbout };
}

public sealed record InfoRow(string Label, string Value, bool Mono = true);

public sealed class TextDocumentViewModel(string text)
{
    public string Text { get; } = text;

    public static string LoadResource(string name)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        if (s is null) return "";
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd();
    }
}

public sealed partial class AboutPageViewModel : PageViewModel
{
    public AboutPageViewModel(AppServices services) : base(services)
    {
        Session.PropertyChanged += OnSession;
        AppRows.Add(new InfoRow(Strings.AboutVersion, AppInfo.Version));
        AppRows.Add(new InfoRow(Strings.AboutLicence, Strings.Licence));
        AppRows.Add(new InfoRow(Strings.AboutRuntime, $".NET {Environment.Version.ToString(3)}"));
        Refresh();
    }

    public ObservableCollection<InfoRow> DeviceRows { get; } = [];
    public ObservableCollection<InfoRow> AppRows { get; } = [];

    [ObservableProperty] public partial bool HasDevice { get; private set; }

    public string AppName => Strings.AppName;
    public string Subtitle => Strings.AppSubtitle;
    public string Disclaimer => Strings.Disclaimer;

    protected override async Task OnNavigatedToAsync(object? parameter, CancellationToken ct)
    {
        if (Session.IsConnected) await Session.RefreshStatusAsync();
        Refresh();
    }

    private void OnSession(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DeviceSession.DeviceStatus) or nameof(DeviceSession.Status) or nameof(DeviceSession.DisplayName)) Refresh();
    }

    private void Refresh()
    {
        DeviceRows.Clear();
        var st = Session.DeviceStatus;
        HasDevice = Session.IsConnected && st is not null;
        if (!HasDevice || st is null) return;
        void Add(string label, string? value, bool mono = true)
        {
            if (!string.IsNullOrWhiteSpace(value)) DeviceRows.Add(new InfoRow(label, value, mono));
        }
        Add(Strings.AboutName, Session.DisplayName, false);
        Add(Strings.AboutModel, st.Device?.OtpModel);
        Add(Strings.AboutSerial, st.Device?.SerialNumber);
        Add(Strings.AboutFirmware, st.Firmware?.Version is { } v ? $"{v}{(st.Firmware.TargetName is { } t ? $" ({t})" : "")}" : null);
        Add(Strings.AboutApi, st.System?.ApiSemver ?? Session.Endpoint?.ApiVersion);
        Add(Strings.AboutBranch, st.Firmware?.Branch);
        Add(Strings.AboutBuildDate, st.Firmware?.BuildDate);
        Add(Strings.AboutCommit, st.Firmware?.CommitHash);
        Add(Strings.AboutMatter, st.Firmware?.MatterVersion);
        Add(Strings.AboutUsbMac, st.Device?.UsbMac);
        Add(Strings.AboutWifiMac, st.Device?.WifiMac);
        Add(Strings.AboutBleMac, st.Device?.BleMac);
        Add(Strings.AboutUptime, st.System?.Uptime);
        Add(Strings.AboutFront, $"{DisplayGeometry.FrontWidth} x {DisplayGeometry.FrontHeight} RGB");
        Add(Strings.AboutBack, $"{DisplayGeometry.BackWidth} x {DisplayGeometry.BackHeight} grey");
    }

    [RelayCommand]
    private Task ShowNotices() => Dialogs.ShowSheetAsync(Strings.AboutNotices, new TextDocumentViewModel(TextDocumentViewModel.LoadResource("THIRD-PARTY-NOTICES.md")), 760);

    [RelayCommand]
    private Task ShowLicence() => Dialogs.ShowSheetAsync(Strings.AboutLicenceView, new TextDocumentViewModel(TextDocumentViewModel.LoadResource("LICENSE")), 760);

    [RelayCommand]
    private async Task CopyDetails()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{Strings.AppName} {AppInfo.Version}");
        foreach (var r in DeviceRows) sb.AppendLine($"{r.Label}: {r.Value}");
        if (await UiHelpers.CopyTextAsync(sb.ToString())) Dialogs.ShowToast(Strings.Copied, ToastKind.Success);
    }

    public override void Dispose()
    {
        Session.PropertyChanged -= OnSession;
        base.Dispose();
    }
}
