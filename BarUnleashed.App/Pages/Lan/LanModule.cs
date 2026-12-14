// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.App.Modules;
using BarUnleashed.App.Services;
using BarUnleashed.Link.Discovery;

namespace BarUnleashed.App.Pages.Lan;

/// <summary>
/// Background part of Wi-Fi control: owns the token book, keeps unpaired LAN bars from being opened automatically,
/// and at start-up reconnects paired bars over the LAN (mDNS plus the last known address).
/// </summary>
public sealed class LanModule : IAppModule
{
    private const string HostPrefix = "lan.host.";
    private AppServices? _services;

    public string Id => "lan";

    public static LanPairing Pairing(AppServices services)
    {
        if (services.TryGet<LanPairing>() is { } p) return p;
        var book = new LanTokenBook(services.Settings.Store, services.Settings.Save);
        p = new LanPairing(book);
        services.Add(book);
        services.Add(p);
        return p;
    }

    public void Initialize(AppServices services)
    {
        _services = services;
        Pairing(services);
        services.Session.AutoOpenFilter = CanAutoOpen;
    }

    private static bool CanAutoOpen(KnownDevice d) =>
        d.Preferred.Transport != TransportKind.Lan || d.Preferred.IsIdentified;

    public Task StartAsync(CancellationToken ct)
    {
        if (_services is not { } s || s.Options.IsHeadless) return Task.CompletedTask;
        var book = Pairing(s).Tokens;
        var paired = book.PairedSerials;
        if (paired.Count == 0) return Task.CompletedTask;
        StartDiscovery(s);
        foreach (var serial in paired)
        {
            if (s.Settings.Get(HostPrefix + serial) is not { Length: > 0 } host || book.Get(serial) is not { } token) continue;
            _ = TryAddAsync(s, host, token, ct);
        }
        return Task.CompletedTask;
    }

    public static void StartDiscovery(AppServices s)
    {
        if (s.Session.Mdns is not null) return;
        try { s.Session.StartLanDiscovery(Pairing(s).Tokens.Provide); }
        catch (Exception) { /* no multicast on this machine: manual entry still works */ }
    }

    public static void RememberHost(AppServices s, DeviceEndpoint ep)
    {
        if (ep.Transport == TransportKind.Lan && ep.SerialNumber is { Length: > 0 } serial)
            s.Settings.Set(HostPrefix + serial, ep.BaseUri.GetLeftPart(UriPartial.Authority));
    }

    private static async Task TryAddAsync(AppServices s, string host, string token, CancellationToken ct)
    {
        try { await s.Session.Connections.AddManualEndpointAsync(host, token, ct); }
        catch (Exception) { /* not on this network right now */ }
    }
}
