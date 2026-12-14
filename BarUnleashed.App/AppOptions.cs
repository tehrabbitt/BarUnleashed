// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;

namespace BarUnleashed.App;

public sealed class AppOptions
{
    public bool Simulator { get; set; }
    public string SimulatorScenario { get; set; } = "default";
    public string? Screen { get; set; }
    public bool Advanced { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public string? Screenshot { get; set; }
    public bool StartMinimized { get; set; }
    public string? SettingsPath { get; set; }
    public string? Demo { get; set; }
    public bool AllowMultipleInstances { get; set; }
    public double ScreenshotWaitSeconds { get; set; } = 1.5;

    public bool IsHeadless => Screenshot is not null;

    public const string Usage = """
        BarUnleashed [options]
          --sim [scenario]       Run against a built-in simulated bar (default, timer-running, rest-phase,
                                 low-battery, update-available, wifi-disconnected, old-api)
          --screen <pageId>      Open this page first (connect, home, timer, about, ...)
          --advanced             Start in Advanced mode
          --size WxH             Window size, for example 1280x800
          --screenshot <file>    Render headless, save a PNG once the page and live data are ready, exit
          --demo <state>         With --sim: paused, phase-end, done, interval, infinite, profile-sheet
          --minimized            Start in the notification area
          --settings <file>      Use this settings file instead of the one next to the exe
          --multi                Allow a second instance
        """;

    public static AppOptions Parse(string[] args)
    {
        var o = new AppOptions();
        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            string? Next() => i + 1 < args.Length ? args[++i] : null;
            string? Peek() => i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : null;
            switch (a)
            {
                case "--sim":
                    o.Simulator = true;
                    o.SimulatorScenario = Peek() ?? "default";
                    break;
                case "--screen": o.Screen = Next(); break;
                case "--advanced": o.Advanced = true; break;
                case "--size":
                    var parts = (Next() ?? "").Split('x', 'X');
                    if (parts.Length == 2
                        && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var w)
                        && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var h))
                    {
                        o.Width = Math.Clamp(w, 400, 4000);
                        o.Height = Math.Clamp(h, 300, 3000);
                    }
                    break;
                case "--screenshot": o.Screenshot = Next(); break;
                case "--demo": o.Demo = Next(); break;
                case "--wait":
                    if (double.TryParse(Next(), NumberStyles.Float, CultureInfo.InvariantCulture, out var s)) o.ScreenshotWaitSeconds = s;
                    break;
                case "--minimized": o.StartMinimized = true; break;
                case "--settings": o.SettingsPath = Next(); break;
                case "--multi": o.AllowMultipleInstances = true; break;
            }
        }
        return o;
    }
}
