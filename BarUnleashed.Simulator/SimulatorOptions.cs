// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.RegularExpressions;

namespace BarUnleashed.Simulator;

public sealed class SimulatorOptions
{
    public static readonly string[] Scenarios =
        ["default", "timer-running", "rest-phase", "low-battery", "update-available", "wifi-disconnected", "old-api", "locked-wifi"];

    public string Urls { get; set; } = "http://127.0.0.1:8480";
    public string Scenario { get; set; } = "default";
    public string? ApiVersion { get; set; }
    public string? AccessMode { get; set; }
    public string? AccessKey { get; set; }
    public string? Transport { get; set; }
    public long MaxPackageBytes { get; set; } = 100L * 1024 * 1024;
    public long? MaxStorageUploadBytes { get; set; }
    public long StorageCapacityBytes { get; set; } = 32L * 1024 * 1024;
    public TimeSpan RebootDuration { get; set; } = TimeSpan.FromSeconds(2);
    public double UpdateSpeedFactor { get; set; } = 1.0;
    public bool Verbose { get; set; }
    public bool SelfTest { get; set; }
    public bool ShowHelp { get; set; }

    public const string Usage = """
        Usage: BarUnleashed.Simulator [options]
          --urls <url>              Listen address (default http://127.0.0.1:8480)
          --scenario <name>         default | timer-running | rest-phase | low-battery | update-available |
                                    wifi-disconnected | old-api | locked-wifi
          --api-version <x.y.z>     Reported API version (default 29.1.0, old-api uses 18.3.0)
          --access <mode>           disabled | enabled | key
          --key <key>               Access key for mode key (4..32 letters and digits)
          --transport <t>           usb | wifi (how incoming connections are classified)
          --max-package-mb <n>      Firmware and app package limit in MiB (default 100)
          --max-storage-upload-kb <n>  Optional limit for storage and asset uploads
          --storage-mb <n>          Size of the fake /ext file system (default 32)
          --reboot-seconds <n>      Simulated reboot downtime (default 2)
          --update-speed <factor>   Speed factor for simulated update steps (default 1)
          --verbose                 Enable ASP.NET Core request logging
          --selftest                Start on a free loopback port, run checks, exit
          --help                    Show this text
        """;

    public static SimulatorOptions Parse(string[] args)
    {
        var o = new SimulatorOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string? inlineValue = null;
            int eq = a.IndexOf('=');
            if (a.StartsWith("--") && eq > 0)
            {
                inlineValue = a[(eq + 1)..];
                a = a[..eq];
            }
            string Next()
            {
                if (inlineValue != null) return inlineValue;
                if (i + 1 >= args.Length) throw new ArgumentException($"missing value for {a}");
                return args[++i];
            }
            switch (a)
            {
                case "--urls": o.Urls = Next(); break;
                case "--scenario": o.Scenario = Next(); break;
                case "--api-version": o.ApiVersion = Next(); break;
                case "--access": o.AccessMode = Next(); break;
                case "--key": o.AccessKey = Next(); break;
                case "--transport": o.Transport = Next(); break;
                case "--max-package-mb": o.MaxPackageBytes = (long)(double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture) * 1024 * 1024); break;
                case "--max-storage-upload-kb": o.MaxStorageUploadBytes = (long)(double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture) * 1024); break;
                case "--storage-mb": o.StorageCapacityBytes = (long)(double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture) * 1024 * 1024); break;
                case "--reboot-seconds": o.RebootDuration = TimeSpan.FromSeconds(double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture)); break;
                case "--update-speed": o.UpdateSpeedFactor = double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                case "--verbose": o.Verbose = true; break;
                case "--selftest": o.SelfTest = true; break;
                case "--help" or "-h" or "-?": o.ShowHelp = true; break;
                default: throw new ArgumentException($"unknown option {a}");
            }
        }
        o.Validate();
        return o;
    }

    public void Validate()
    {
        if (!Scenarios.Contains(Scenario)) throw new ArgumentException($"unknown scenario {Scenario}");
        if (ApiVersion != null && !SemVer.TryParse(ApiVersion, out _)) throw new ArgumentException("api version must be MAJOR.MINOR.PATCH");
        if (AccessMode != null && AccessMode is not ("disabled" or "enabled" or "key")) throw new ArgumentException("access must be disabled, enabled or key");
        if (AccessKey != null && !Regex.IsMatch(AccessKey, "^[A-Za-z0-9]{4,32}$")) throw new ArgumentException("key must be 4 to 32 letters and digits");
        if (AccessMode == "key" && AccessKey == null) throw new ArgumentException("--access key needs --key");
        if (Transport != null && Transport is not ("usb" or "wifi")) throw new ArgumentException("transport must be usb or wifi");
        if (MaxPackageBytes <= 0) throw new ArgumentException("package limit must be positive");
        if (UpdateSpeedFactor <= 0) throw new ArgumentException("update speed must be positive");
    }
}

public readonly record struct SemVer(int Major, int Minor, int Patch) : IComparable<SemVer>
{
    public static bool TryParse(string? s, out SemVer v)
    {
        v = default;
        if (s == null) return false;
        var m = Regex.Match(s, @"^(\d{1,9})\.(\d{1,9})\.(\d{1,9})$");
        if (!m.Success) return false;
        v = new SemVer(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
        return true;
    }

    public static SemVer Parse(string s) => TryParse(s, out var v) ? v : throw new FormatException(s);

    public int CompareTo(SemVer o) =>
        Major != o.Major ? Major.CompareTo(o.Major) : Minor != o.Minor ? Minor.CompareTo(o.Minor) : Patch.CompareTo(o.Patch);

    public static bool operator <(SemVer a, SemVer b) => a.CompareTo(b) < 0;
    public static bool operator >(SemVer a, SemVer b) => a.CompareTo(b) > 0;
    public static bool operator <=(SemVer a, SemVer b) => a.CompareTo(b) <= 0;
    public static bool operator >=(SemVer a, SemVer b) => a.CompareTo(b) >= 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}";
}
