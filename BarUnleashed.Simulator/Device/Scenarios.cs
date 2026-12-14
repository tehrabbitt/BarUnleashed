// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Simulator;

public static class Scenarios
{
    public static void Apply(DeviceState s, SimulatorOptions o)
    {
        long now = s.NowMs;
        switch (o.Scenario)
        {
            case "timer-running":
                s.InitTimer(new TimerSnapshot("SIMPLE", s.CustomProfile.Id, false, 25 * TimerRules.Minute, 0, 0, 0, null,
                    BarSettings.Default("busy"), now - 5 * TimerRules.Minute));
                s.Mode = "custom";
                break;
            case "rest-phase":
                var iset = new IntervalSettings(25 * TimerRules.Minute, 5 * TimerRules.Minute, 4, true);
                s.InitTimer(new TimerSnapshot("INTERVAL", s.BusyProfile.Id, false, 0, 1, iset.RestMs, iset.RestMs, iset,
                    BarSettings.Default("busy"), now - TimerRules.Minute));
                break;
            case "low-battery":
                s.Power.State = "discharging";
                s.Power.Charge = 12;
                s.Power.VoltageMv = 3410;
                s.Power.CurrentMa = -240;
                s.Power.UsbMv = 0;
                break;
            case "update-available":
                s.Update.SetAvailable("1.2.0");
                break;
            case "wifi-disconnected":
                s.SetWifiDisconnected();
                break;
            case "old-api":
                s.ApiVersion = "18.3.0";
                break;
            case "locked-wifi":
                s.Transport = "wifi";
                s.AccessMode = "disabled";
                break;
        }
        if (o.ApiVersion != null) s.ApiVersion = o.ApiVersion;
        if (o.Transport != null) s.Transport = o.Transport;
        if (o.AccessKey != null) s.AccessKey = o.AccessKey;
        if (o.AccessMode != null) s.AccessMode = o.AccessMode;
    }
}
