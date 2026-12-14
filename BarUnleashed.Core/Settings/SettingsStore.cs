// SPDX-License-Identifier: GPL-3.0-or-later
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BarUnleashed.Core.Models;

namespace BarUnleashed.Core.Settings;

public sealed class AppSettings
{
    public int Version { get; set; } = 1;
    public string? LastDeviceSerial { get; set; }
    public List<KnownDevice> Devices { get; set; } = [];
    public ClientPreferences Preferences { get; set; } = new();
}

public sealed class KnownDevice
{
    public string SerialNumber { get; set; } = "";
    public string? Name { get; set; }
    /// <summary>Last address used, for example "10.0.4.20" (USB) or a LAN address.</summary>
    public string? LastHost { get; set; }
    public TransportType? LastTransport { get; set; }
    public string? LastFirmwareVersion { get; set; }
    public string? LastApiSemver { get; set; }
    public DateTimeOffset? LastSeen { get; set; }
    /// <summary>Encrypted API token or access key for Wi-Fi access. Never stored in clear text.</summary>
    public ProtectedSecret? ApiToken { get; set; }
    /// <summary>short_id of the minted token, so it can be revoked later.</summary>
    public string? TokenShortId { get; set; }
}

public sealed class ProtectedSecret
{
    public string Scheme { get; set; } = "";
    /// <summary>Base64 of the protected bytes.</summary>
    public string Data { get; set; } = "";
}

public sealed class ClientPreferences
{
    public bool AdvancedMode { get; set; }
    /// <summary>Set the device clock automatically when it drifts (otherwise only on request).</summary>
    public bool AutoSetDeviceClock { get; set; }
    public bool StartWithWindows { get; set; }
    /// <summary>Free form values for UI state, keyed by name.</summary>
    public Dictionary<string, string> Extra { get; set; } = new(StringComparer.Ordinal);
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;

/// <summary>
/// JSON settings file for a portable app. Default location is next to the executable.
/// Tokens are protected through <see cref="ISecretProtector"/>; without one, storing a token throws.
/// </summary>
public sealed class SettingsStore
{
    public const string DefaultFileName = "BusyBarSettings.json";

    private readonly object _lock = new();
    private readonly ISecretProtector _protector;

    public SettingsStore(string? filePath = null, ISecretProtector? protector = null)
    {
        FilePath = Path.GetFullPath(filePath ?? DefaultPath);
        _protector = protector ?? SecretProtectors.CreateDefault();
    }

    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, DefaultFileName);

    public string FilePath { get; }
    public AppSettings Current { get; private set; } = new();
    public bool CanStoreSecrets => _protector.IsAvailable;

    /// <summary>Loads the file. A missing file gives defaults; an unreadable one is renamed to *.bad and replaced by defaults.</summary>
    public AppSettings Load()
    {
        lock (_lock)
        {
            if (!File.Exists(FilePath))
                return Current = new AppSettings();
            try
            {
                var json = File.ReadAllText(FilePath, Encoding.UTF8);
                Current = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings) ?? new AppSettings();
            }
            catch (JsonException)
            {
                File.Move(FilePath, FilePath + ".bad", overwrite: true);
                Current = new AppSettings();
            }
            Current.Devices ??= [];
            Current.Preferences ??= new ClientPreferences();
            return Current;
        }
    }

    /// <summary>Writes atomically (temporary file, then replace).</summary>
    public void Save()
    {
        lock (_lock)
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Current, SettingsJsonContext.Default.AppSettings), new UTF8Encoding(false));
            File.Move(tmp, FilePath, overwrite: true);
        }
    }

    public KnownDevice? FindDevice(string serialNumber)
    {
        lock (_lock)
            return Current.Devices.FirstOrDefault(d => string.Equals(d.SerialNumber, serialNumber, StringComparison.OrdinalIgnoreCase));
    }

    public KnownDevice GetOrAddDevice(string serialNumber)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serialNumber);
        lock (_lock)
        {
            var d = FindDevice(serialNumber);
            if (d is not null) return d;
            d = new KnownDevice { SerialNumber = serialNumber };
            Current.Devices.Add(d);
            return d;
        }
    }

    public bool RemoveDevice(string serialNumber)
    {
        lock (_lock)
        {
            var removed = Current.Devices.RemoveAll(d => string.Equals(d.SerialNumber, serialNumber, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed && string.Equals(Current.LastDeviceSerial, serialNumber, StringComparison.OrdinalIgnoreCase))
                Current.LastDeviceSerial = null;
            return removed;
        }
    }

    /// <summary>Stores (or with null clears) the device's API token. Throws <see cref="SecretProtectionUnavailableException"/> when secrets cannot be protected.</summary>
    public void SetApiToken(string serialNumber, string? token, string? tokenShortId = null)
    {
        lock (_lock)
        {
            var d = GetOrAddDevice(serialNumber);
            if (string.IsNullOrEmpty(token))
            {
                d.ApiToken = null;
                d.TokenShortId = null;
                return;
            }
            var protectedBytes = _protector.Protect(Encoding.UTF8.GetBytes(token));
            d.ApiToken = new ProtectedSecret { Scheme = _protector.Scheme, Data = Convert.ToBase64String(protectedBytes) };
            d.TokenShortId = tokenShortId;
        }
    }

    /// <summary>Returns the stored token, or null when none is stored or it cannot be decrypted here (other user, other machine, other scheme).</summary>
    public string? GetApiToken(string serialNumber)
    {
        lock (_lock)
        {
            var secret = FindDevice(serialNumber)?.ApiToken;
            if (secret is null || !_protector.IsAvailable || secret.Scheme != _protector.Scheme) return null;
            try
            {
                return Encoding.UTF8.GetString(_protector.Unprotect(Convert.FromBase64String(secret.Data)));
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                return null;
            }
        }
    }
}
