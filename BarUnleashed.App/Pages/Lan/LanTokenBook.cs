// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Core.Settings;
using BarUnleashed.Link.Discovery;

namespace BarUnleashed.App.Pages.Lan;

/// <summary>
/// LAN tokens per bar serial. Persisted through the Core settings store (DPAPI on Windows); where secrets
/// cannot be protected the token is kept in memory for this run only and never written in clear text.
/// </summary>
public sealed class LanTokenBook(SettingsStore store, Action save)
{
    private const string MacPrefix = "lan.mac.";
    private readonly Dictionary<string, (string Token, string? ShortId)> _memory = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public event EventHandler? Changed;

    public bool CanPersist => store.CanStoreSecrets;

    /// <summary>Stores the token for the bar. Returns true when it was saved protected, false when it lives in memory only.</summary>
    public bool Save(string serial, string? usbMac, string token, string? shortId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        var persisted = false;
        lock (_gate)
        {
            if (store.CanStoreSecrets)
            {
                try
                {
                    store.SetApiToken(serial, token, shortId);
                    persisted = true;
                }
                catch (SecretProtectionUnavailableException) { }
            }
            if (persisted) _memory.Remove(serial);
            else _memory[serial] = (token, shortId);
            if (MacAddressText.Normalize(usbMac) is { } mac) store.Current.Preferences.Extra[MacPrefix + mac] = serial;
        }
        save();
        Changed?.Invoke(this, EventArgs.Empty);
        return persisted;
    }

    public string? Get(string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial)) return null;
        lock (_gate)
            return _memory.TryGetValue(serial, out var m) ? m.Token : store.GetApiToken(serial);
    }

    public string? ShortId(string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial)) return null;
        lock (_gate)
            return _memory.TryGetValue(serial, out var m) ? m.ShortId : store.FindDevice(serial)?.TokenShortId;
    }

    public bool Has(string? serial) => Get(serial) is not null;

    public string? SerialForMac(string? usbMac)
    {
        if (MacAddressText.Normalize(usbMac) is not { } mac) return null;
        lock (_gate)
            return store.Current.Preferences.Extra.TryGetValue(MacPrefix + mac, out var s) ? s : null;
    }

    public string? Find(string? serial, string? usbMac) => Get(serial) ?? Get(SerialForMac(usbMac));

    /// <summary>Token provider for <see cref="ConnectionManager.Attach(IMdnsBrowser, Func{MdnsDeviceInfo, string?}?, bool)"/>.</summary>
    public string? Provide(MdnsDeviceInfo info) => Find(null, info.UsbMac);

    public IReadOnlyList<string> PairedSerials
    {
        get
        {
            lock (_gate)
                return store.Current.Devices.Where(d => d.ApiToken is not null).Select(d => d.SerialNumber)
                    .Concat(_memory.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    public void Forget(string serial)
    {
        lock (_gate)
        {
            _memory.Remove(serial);
            if (store.FindDevice(serial) is { ApiToken: not null }) store.SetApiToken(serial, null);
        }
        save();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
