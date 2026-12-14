// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using Google.Protobuf;
using BSBState;
using BSBUpdate;

namespace BarUnleashed.Simulator;

public static class StateMessages
{
    public static readonly StateKind[] FullSnapshotKinds =
    [
        StateKind.Brightness, StateKind.Power, StateKind.AudioVolume, StateKind.Matter, StateKind.AutoUpdate, StateKind.Timer,
        StateKind.TimerProfiles, StateKind.Ble, StateKind.DeviceName, StateKind.Timezone, StateKind.Wifi,
    ];

    static BSBUtil.Json JsonPayload(string text) => new() { Compression = BSBUtil.Compression.Plain, Data = ByteString.CopyFrom(Encoding.UTF8.GetBytes(text)) };

    /// <summary>Builds the stream update for one state kind. Caller holds DeviceState.Sync.</summary>
    public static StateUpdate? Build(DeviceState s, StateKind kind)
    {
        switch (kind)
        {
            case StateKind.DeviceName:
                return new StateUpdate { DeviceName = new DeviceName { Name = s.Name } };
            case StateKind.Power:
                return new StateUpdate
                {
                    Power = new Power
                    {
                        Known = new PowerState
                        {
                            BatteryStatus = s.Power.State switch { "charging" => BatteryStatus.Charging, "charged" => BatteryStatus.Charged, _ => BatteryStatus.Discharging },
                            BatteryChargePercent = (uint)s.Power.Charge,
                            BatteryVoltageMv = (uint)s.Power.VoltageMv,
                            BatteryCurrentMa = s.Power.CurrentMa,
                            UsbVoltageMv = (uint)s.Power.UsbMv,
                        },
                    },
                };
            case StateKind.Brightness:
            {
                var b = new Brightness { ActualBrightness = (uint)s.ActualBrightness };
                if (s.BrightnessAuto) b.Automatic = new BrightnessAutomatic();
                else b.Manual = new BrightnessManual { Brightness = (uint)s.Brightness };
                return new StateUpdate { Brightness = b };
            }
            case StateKind.AudioVolume:
                return new StateUpdate { AudioVolume = new AudioVolume { Volume = (uint)s.Volume } };
            case StateKind.Wifi:
                return new StateUpdate { Wifi = Wifi(s) };
            case StateKind.UpdateState:
                return new StateUpdate
                {
                    UpdateState = new UpdateState
                    {
                        Event = s.Update.Event switch
                        {
                            "session_start" => UpdateEvent.SessionStart,
                            "session_stop" => UpdateEvent.SessionStop,
                            "action_begin" => UpdateEvent.ActionBegin,
                            "action_done" => UpdateEvent.ActionDone,
                            "detail_change" => UpdateEvent.DetailChange,
                            "action_progress" => UpdateEvent.ActionProgress,
                            _ => UpdateEvent.EventNone,
                        },
                        Action = s.Update.Action switch
                        {
                            "download" => UpdateAction.Download,
                            "sha_verification" => UpdateAction.ShaVerification,
                            "unpack" => UpdateAction.Unpack,
                            "prepare" => UpdateAction.InstallationPrepare,
                            "apply" => UpdateAction.InstallationApply,
                            _ => UpdateAction.ActionNone,
                        },
                        Status = s.Update.Status switch
                        {
                            "ok" => UpdateStatus.Ok,
                            "battery_low" => UpdateStatus.BatteryLow,
                            "busy" => UpdateStatus.Busy,
                            "download_failure" => UpdateStatus.DownloadFailure,
                            "download_abort" => UpdateStatus.DownloadAbort,
                            "sha_mismatch" => UpdateStatus.ShaMismatch,
                            _ => UpdateStatus.UnknownFailure,
                        },
                    },
                };
            case StateKind.UpdateCheck:
            {
                var cs = new CheckState
                {
                    Event = s.Update.CheckEvent switch { "start" => CheckEvent.Start, "stop" => CheckEvent.Stop, _ => CheckEvent.None },
                };
                switch (s.Update.CheckStatus)
                {
                    case "available": cs.Available = new UpdateAvailable { Version = s.Update.AvailableVersion }; break;
                    case "not_available": cs.Unavailable = new UpdateUnavailable { Reason = CheckError.NotAvailable }; break;
                    case "failure": cs.Unavailable = new UpdateUnavailable { Reason = CheckError.Failure }; break;
                    default: cs.Unavailable = new UpdateUnavailable { Reason = CheckError.Idle }; break;
                }
                return new StateUpdate { UpdateCheck = cs };
            }
            case StateKind.Timezone:
                return new StateUpdate { Timezone = new Timezone { Name = s.TimeZone.Name, Offset = s.TimeZone.OffsetMinutes, Abbr = s.TimeZone.Abbr } };
            case StateKind.Matter:
                return new StateUpdate
                {
                    Matter = new Matter
                    {
                        FabricCount = (uint)s.MatterFabricCount,
                        State = new MatterCommissioningState
                        {
                            Status = s.MatterStatus switch
                            {
                                "started" => MatterCommissioningStatus.Started,
                                "completed_successfully" => MatterCommissioningStatus.CompletedSuccessfully,
                                "failed" => MatterCommissioningStatus.Failed,
                                _ => MatterCommissioningStatus.NeverStarted,
                            },
                            Timestamp = (ulong)(s.MatterStatusTimestampS ?? 0),
                        },
                    },
                };
            case StateKind.Timer:
                return new StateUpdate { Timer = new BSBTimer.Timer { Json = JsonPayload(s.Timer.ToJson().ToJsonString()) } };
            case StateKind.Ble:
            {
                var ble = new BSBState.Ble.Ble
                {
                    Status = s.BleStatus switch
                    {
                        "disabled" => BSBState.Ble.ServiceStatus.Ready,
                        "enabled" => BSBState.Ble.ServiceStatus.Advertising,
                        "connectable" => BSBState.Ble.ServiceStatus.Connectable,
                        "connected" => BSBState.Ble.ServiceStatus.Connected,
                        "reset" => BSBState.Ble.ServiceStatus.Reset,
                        "initialization" => BSBState.Ble.ServiceStatus.Initialization,
                        _ => BSBState.Ble.ServiceStatus.Error,
                    },
                };
                if (s.BleStatus == "connected" && s.BleRemoteAddress != null) ble.RemoteAddress = s.BleRemoteAddress;
                return new StateUpdate { Ble = ble };
            }
            case StateKind.AutoUpdate:
                return new StateUpdate
                {
                    AutoUpdateState = new AutoUpdateState
                    {
                        Enabled = s.Update.AutoEnabled,
                        Interval = new AutoUpdateInterval
                        {
                            Start = (uint)UpdateEngine.ParseHhMm(s.Update.IntervalStart),
                            End = (uint)UpdateEngine.ParseHhMm(s.Update.IntervalEnd),
                        },
                    },
                };
            case StateKind.TimerProfiles:
            {
                var p = new BSBTimer.Profiles();
                p.Profiles_.Add(new BSBTimer.Profile { Name = "busy", Json = JsonPayload(s.BusyProfile.ToJson().ToJsonString()) });
                p.Profiles_.Add(new BSBTimer.Profile { Name = "custom", Json = JsonPayload(s.CustomProfile.ToJson().ToJsonString()) });
                return new StateUpdate { TimerProfiles = p };
            }
            case StateKind.AppsState:
            {
                var item = s.Queue.FirstOrDefault(q => q.Status == "in_progress");
                if (item == null) return null;
                var detail = new BSBState.Apps.QueueOperationDetail { ItemId = item.ItemId, Step = item.Step ?? "" };
                if (item.Progress is int pr) detail.Progress = (uint)pr;
                return new StateUpdate { AppsState = new BSBState.Apps.State { QueueOperationDetail = detail } };
            }
            default:
                return null;
        }
    }

    static Wifi Wifi(DeviceState s)
    {
        var w = s.Wifi;
        var msg = new Wifi();
        switch (w.State)
        {
            case "disconnected":
                msg.Inactive = new WifiStateInactive();
                break;
            case "unknown":
                msg.Unknown = new WifiStateUnknown();
                break;
            default:
                msg.Active = new WifiStateActive
                {
                    Status = w.State switch
                    {
                        "connecting" => WifiConnectionStatus.Connecting,
                        "disconnecting" => WifiConnectionStatus.Disconnecting,
                        "reconnecting" => WifiConnectionStatus.Reconnecting,
                        _ => WifiConnectionStatus.Connected,
                    },
                    Ssid = w.Ssid,
                    Bssid = w.Bssid,
                    Channel = (uint)w.Channel,
                    Rssi = w.Rssi,
                    Security = w.Security switch
                    {
                        "Open" => WifiSecurity.Open,
                        "WPA" => WifiSecurity.Wpa,
                        "WPA2" => WifiSecurity.Wpa2,
                        "WEP" => WifiSecurity.Wep,
                        "WPA/WPA2" => WifiSecurity.WpaWpa2,
                        "WPA3" => WifiSecurity.Wpa3,
                        "WPA2/WPA3" => WifiSecurity.Wpa2Wpa3,
                        _ => WifiSecurity.Unknown,
                    },
                };
                if (w.State == "connected")
                    msg.IpAddresses.Add(new IpAddress
                    {
                        Protocol = IpProtocol.Ipv4,
                        Method = w.IpMethod == "static" ? IpConfigurationMethod.Static : IpConfigurationMethod.Dhcp,
                        Address = w.Address,
                        Gateway = w.Gateway,
                        Netmask = w.Mask,
                    });
                break;
        }
        return msg;
    }

    public static StateUpdate FrontFrame(byte[] bgr)
    {
        var rle = Rle.Encode(bgr, 3);
        bool useRle = rle.Length < bgr.Length;
        return new StateUpdate
        {
            Frame = new BSBFrame.Frame
            {
                Screen = BSBFrame.Screen.Front,
                Width = Renderer.FrontW,
                Height = Renderer.FrontH,
                PixelFormat = BSBFrame.PixelFormat.Rgb888,
                Encoding = useRle ? BSBFrame.Encoding.RunLength : BSBFrame.Encoding.Plain,
                Data = ByteString.CopyFrom(useRle ? rle : bgr),
            },
        };
    }

    public static byte[] ResourceLimitError(long nowMs) => new State
    {
        Timestamp = (ulong)nowMs,
        Error = new BSBError.Error { Cause = BSBError.Cause.ResourceLimit, Severity = BSBError.Severity.Fatal },
    }.ToByteArray();
}

public static class Rle
{
    public static byte[] Encode(byte[] data, int block)
    {
        int n = data.Length / block;
        var o = new List<byte>(data.Length / 2);
        bool Same(int a, int b) => data.AsSpan(a * block, block).SequenceEqual(data.AsSpan(b * block, block));
        int i = 0;
        while (i < n)
        {
            int run = 1;
            while (i + run < n && run < 127 && Same(i, i + run)) run++;
            if (run >= 2)
            {
                o.Add((byte)run);
                o.AddRange(data.AsSpan(i * block, block).ToArray());
                i += run;
                continue;
            }
            int start = i, lit = 0;
            while (i < n && lit < 127)
            {
                if (i + 1 < n && Same(i, i + 1)) break;
                i++;
                lit++;
            }
            o.Add((byte)(0x80 | lit));
            o.AddRange(data.AsSpan(start * block, lit * block).ToArray());
        }
        return o.ToArray();
    }

    public static byte[] Decode(ReadOnlySpan<byte> src, int block)
    {
        var o = new List<byte>();
        int i = 0;
        while (i < src.Length)
        {
            int op = src[i++], n = op & 0x7F;
            if ((op & 0x80) != 0)
            {
                o.AddRange(src.Slice(i, n * block).ToArray());
                i += n * block;
            }
            else
            {
                var b = src.Slice(i, block).ToArray();
                for (int k = 0; k < n; k++) o.AddRange(b);
                i += block;
            }
        }
        return o.ToArray();
    }
}
