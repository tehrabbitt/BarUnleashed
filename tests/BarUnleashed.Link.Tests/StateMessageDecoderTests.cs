// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Text;
using BarUnleashed.Link.Proto;
using BarUnleashed.Link.Screen;
using BarUnleashed.Link.Stream;
using Google.Protobuf;
using Frames = BarUnleashed.Link.Proto.Frames;
using Inputs = BarUnleashed.Link.Proto.Inputs;
using Timers = BarUnleashed.Link.Proto.Timers;
using Util = BarUnleashed.Link.Proto.Util;
using Errors = BarUnleashed.Link.Proto.Errors;
using Updates = BarUnleashed.Link.Proto.Updates;

namespace BarUnleashed.Link.Tests;

internal static class Messages
{
    public const ulong Time = 1_765_000_000_000;

    public static State With(params StateUpdate[] updates)
    {
        var s = new State { Timestamp = Time };
        s.Updates.AddRange(updates);
        return s;
    }

    public static StateUpdate Name(string name) => new() { DeviceName = new DeviceName { Name = name } };

    public static StateUpdate FrontFrame(ScreenImage image)
    {
        var enc = FrameEncoder.Encode(image);
        return new StateUpdate
        {
            Frame = new Frames.Frame
            {
                Screen = Frames.Screen.Front,
                Width = (uint)enc.Width,
                Height = (uint)enc.Height,
                Encoding = (Frames.Encoding)(int)enc.Encoding,
                PixelFormat = Frames.PixelFormat.Rgb888,
                Data = ByteString.CopyFrom(enc.Data),
            },
        };
    }

    public static State ClientLimit() => new()
    {
        Timestamp = Time,
        Error = new Errors.Error { Cause = Errors.Cause.ResourceLimit, Severity = Errors.Severity.Fatal },
    };
}

public class StateMessageDecoderTests
{
    private static DecodedStateMessage RoundTrip(State s) => StateMessageDecoder.Decode(s.ToByteArray());

    [Fact]
    public void Heartbeat_HasTimeAndNoChanges()
    {
        var m = RoundTrip(new State { Timestamp = Messages.Time });
        Assert.True(m.IsHeartbeat);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds((long)Messages.Time), m.DeviceTime);
    }

    [Fact]
    public void Power_KnownAndUnknown()
    {
        var known = new StateUpdate
        {
            Power = new Power
            {
                Known = new PowerState
                {
                    BatteryStatus = BatteryStatus.Charging,
                    BatteryChargePercent = 87,
                    BatteryVoltageMv = 4012,
                    BatteryCurrentMa = -120,
                    UsbVoltageMv = 5050,
                },
            },
        };
        var unknown = new StateUpdate { Power = new Power { Unknown = new UnknownPowerState() } };
        var m = RoundTrip(Messages.With(known, unknown));
        var p = Assert.IsType<PowerChanged>(m.Changes[0]);
        Assert.Equal(new PowerInfo(BatteryState.Charging, 87, 4012, -120, 5050), p.Power);
        Assert.Null(Assert.IsType<PowerChanged>(m.Changes[1]).Power);
        Assert.Equal(m.DeviceTime, p.DeviceTime);
    }

    [Fact]
    public void Brightness_Volume_Name_Timezone()
    {
        var m = RoundTrip(Messages.With(
            new StateUpdate { Brightness = new Brightness { Manual = new BrightnessManual { Brightness = 40 }, ActualBrightness = 38 } },
            new StateUpdate { Brightness = new Brightness { Automatic = new BrightnessAutomatic(), ActualBrightness = 12 } },
            new StateUpdate { AudioVolume = new AudioVolume { Volume = 65 } },
            Messages.Name("Desk Bar"),
            new StateUpdate { Timezone = new Timezone { Name = "Europe/Berlin", Offset = 60, Abbr = "CET" } }));
        Assert.Equal(new BrightnessInfo(false, 40, 38), Assert.IsType<BrightnessChanged>(m.Changes[0]).Brightness);
        Assert.Equal(new BrightnessInfo(true, null, 12), Assert.IsType<BrightnessChanged>(m.Changes[1]).Brightness);
        Assert.Equal(65, Assert.IsType<VolumeChanged>(m.Changes[2]).Volume);
        Assert.Equal("Desk Bar", Assert.IsType<NameChanged>(m.Changes[3]).Name);
        Assert.Equal(new TimezoneInfo("Europe/Berlin", 60, "CET"), Assert.IsType<TimezoneChanged>(m.Changes[4]).Timezone);
    }

    [Fact]
    public void Wifi_ActiveWithAddresses_AndInactive()
    {
        var wifi = new Wifi
        {
            Active = new WifiStateActive
            {
                Status = WifiConnectionStatus.Connected,
                Ssid = "TestNet",
                Bssid = "02:00:00:00:00:aa",
                Channel = 6,
                Rssi = -55,
                Security = Proto.WifiSecurity.Wpa2Wpa3,
            },
        };
        wifi.IpAddresses.Add(new IpAddress { Protocol = Proto.IpProtocol.Ipv4, Method = IpConfigurationMethod.Dhcp, Address = "192.0.2.10", Gateway = "192.0.2.1", Netmask = "255.255.255.0" });
        var m = RoundTrip(Messages.With(new StateUpdate { Wifi = wifi }, new StateUpdate { Wifi = new Wifi { Inactive = new WifiStateInactive() } }));
        var w = Assert.IsType<WifiChanged>(m.Changes[0]).Wifi;
        Assert.Equal(WifiLinkState.Connected, w.State);
        Assert.Equal("TestNet", w.Ssid);
        Assert.Equal(-55, w.Rssi);
        Assert.Equal(Stream.WifiSecurity.Wpa2Wpa3, w.Security);
        Assert.Equal("192.0.2.10", Assert.Single(w.Addresses).Address);
        Assert.Equal(WifiLinkState.Inactive, Assert.IsType<WifiChanged>(m.Changes[1]).Wifi.State);
    }

    [Fact]
    public void Timer_PlainAndGzip_AndProfiles()
    {
        const string json = "{\"type\":\"SIMPLE\",\"time_left_ms\":1500000}";
        byte[] gz;
        using (var ms = new MemoryStream())
        {
            using (var z = new GZipStream(ms, CompressionLevel.Fastest, true)) z.Write(Encoding.UTF8.GetBytes(json));
            gz = ms.ToArray();
        }
        var profiles = new Timers.Profiles();
        profiles.Profiles_.Add(new Timers.Profile { Name = "busy", Json = new Util.Json { Data = ByteString.CopyFromUtf8("{\"a\":1}") } });
        profiles.Profiles_.Add(new Timers.Profile { Name = "custom", Json = new Util.Json { Data = ByteString.CopyFromUtf8("{\"b\":2}") } });

        var m = RoundTrip(Messages.With(
            new StateUpdate { Timer = new Timers.Timer { Json = new Util.Json { Data = ByteString.CopyFromUtf8(json) } } },
            new StateUpdate { Timer = new Timers.Timer { Json = new Util.Json { Compression = Util.Compression.Gzip, Data = ByteString.CopyFrom(gz) } } },
            new StateUpdate { TimerProfiles = profiles }));

        Assert.Equal(json, Assert.IsType<TimerChanged>(m.Changes[0]).Json);
        Assert.Equal(json, Assert.IsType<TimerChanged>(m.Changes[1]).Json);
        var p = Assert.IsType<TimerProfilesChanged>(m.Changes[2]).Profiles;
        Assert.Equal([new TimerProfileJson("busy", "{\"a\":1}"), new TimerProfileJson("custom", "{\"b\":2}")], p);
    }

    [Fact]
    public void Input_AllKinds()
    {
        var m = RoundTrip(Messages.With(
            new StateUpdate { Input = new Inputs.InputEvent { ButtonEvent = new Inputs.ButtonEvent { Button = Inputs.Button.Start, Action = Inputs.ButtonAction.Release } } },
            new StateUpdate { Input = new Inputs.InputEvent { SwitchEvent = new Inputs.SwitchEvent { Position = Inputs.SwitchPosition.Apps } } },
            new StateUpdate { Input = new Inputs.InputEvent { EncoderEvent = new Inputs.EncoderEvent { Delta = -1 } } }));
        Assert.Equal(new ButtonInput(InputButton.Start, ButtonAction.Release), Assert.IsType<InputReceived>(m.Changes[0]).Input);
        Assert.Equal(new SwitchInput(Stream.SwitchPosition.Apps), Assert.IsType<InputReceived>(m.Changes[1]).Input);
        Assert.Equal(new EncoderInput(-1), Assert.IsType<InputReceived>(m.Changes[2]).Input);
    }

    [Fact]
    public void Update_Check_AutoUpdate_Matter_Ble_Apps()
    {
        var m = RoundTrip(Messages.With(
            new StateUpdate { UpdateState = new Updates.UpdateState { Event = Updates.UpdateEvent.ActionBegin, Action = Updates.UpdateAction.Download, Status = Updates.UpdateStatus.Ok } },
            new StateUpdate { UpdateCheck = new Updates.CheckState { Event = Updates.CheckEvent.Stop, Available = new Updates.UpdateAvailable { Version = "1.2.3" } } },
            new StateUpdate { UpdateCheck = new Updates.CheckState { Event = Updates.CheckEvent.Stop, Unavailable = new Updates.UpdateUnavailable { Reason = Updates.CheckError.NotAvailable } } },
            new StateUpdate { AutoUpdateState = new Updates.AutoUpdateState { Enabled = true, Interval = new Updates.AutoUpdateInterval { Start = 120, End = 300 } } },
            new StateUpdate { Matter = new Matter { FabricCount = 1, State = new MatterCommissioningState { Status = MatterCommissioningStatus.CompletedSuccessfully, Timestamp = Messages.Time } } },
            new StateUpdate { Ble = new Proto.BleState.Ble { Status = Proto.BleState.ServiceStatus.Advertising } },
            new StateUpdate { AppsState = new Proto.Apps.State { QueueOperationDetail = new Proto.Apps.QueueOperationDetail { ItemId = 4, Step = "download", Progress = 50 } } },
            new StateUpdate { AppsEvent = new Proto.Apps.Event { QueueOperationResult = new Proto.Apps.QueueOperationResult { ItemId = 4, Error = Proto.Apps.QueueError.Unpack } } }));

        Assert.Equal(new FirmwareUpdateInfo(FirmwareUpdateEvent.ActionBegin, FirmwareUpdateAction.Download, FirmwareUpdateStatus.Ok), Assert.IsType<FirmwareUpdateChanged>(m.Changes[0]).Update);
        Assert.Equal(new FirmwareCheckInfo(FirmwareCheckEvent.Stop, FirmwareCheckResult.Available, "1.2.3"), Assert.IsType<FirmwareCheckChanged>(m.Changes[1]).Check);
        Assert.Equal(FirmwareCheckResult.NotAvailable, Assert.IsType<FirmwareCheckChanged>(m.Changes[2]).Check.Result);
        Assert.Equal(new AutoUpdateInfo(true, 120, 300), Assert.IsType<AutoUpdateChanged>(m.Changes[3]).AutoUpdate);
        var matter = Assert.IsType<MatterChanged>(m.Changes[4]).Matter;
        Assert.Equal(MatterCommissioning.CompletedSuccessfully, matter.Commissioning);
        Assert.Equal(new BleInfo(BleStatus.Advertising, null), Assert.IsType<BleChanged>(m.Changes[5]).Ble);
        Assert.Equal(new AppQueueDetail(4, "download", 50), Assert.IsType<AppQueueProgressChanged>(m.Changes[6]).Detail);
        Assert.Equal(new AppQueueResult(4, AppQueueError.Unpack), Assert.IsType<AppQueueCompleted>(m.Changes[7]).Result);
    }

    [Fact]
    public void Frame_DecodedToImage()
    {
        var img = ScreenImage.CreateBlank(72, 16);
        img.SetPixel(5, 5, 200, 100, 50);
        var m = RoundTrip(Messages.With(Messages.FrontFrame(img)));
        var f = Assert.IsType<FrameReceived>(Assert.Single(m.Changes)).Frame;
        Assert.Equal(DisplayKind.Front, f.Display);
        Assert.Equal(FrameEncoding.RunLength, f.Encoding);
        Assert.True(img.ContentEquals(f.Image));
    }

    [Fact]
    public void CorruptFrame_IsSkipped_OtherUpdatesKept()
    {
        var bad = new StateUpdate
        {
            Frame = new Frames.Frame { Width = 72, Height = 16, Encoding = Frames.Encoding.RunLength, Data = ByteString.CopyFrom(0x83, 1) },
        };
        var m = RoundTrip(Messages.With(bad, Messages.Name("x")));
        Assert.Equal(1, m.SkippedUpdates);
        Assert.IsType<NameChanged>(Assert.Single(m.Changes));
    }

    [Fact]
    public void ResourceLimitError()
    {
        var m = RoundTrip(Messages.ClientLimit());
        Assert.NotNull(m.Error);
        Assert.True(m.Error!.IsClientLimit);
        Assert.Equal(DeviceErrorSeverity.Fatal, m.Error.Severity);
    }

    [Fact]
    public void InvalidBytes_Throw()
    {
        Assert.Throws<InvalidDataException>(() => StateMessageDecoder.Decode(new byte[] { 0xFF, 0xFF, 0xFF }));
    }

    [Fact]
    public void LiveState_AccumulatesAndMergesProfiles()
    {
        var s = DeviceLiveState.Empty
            .Apply(new NameChanged("A"))
            .Apply(new VolumeChanged(10))
            .Apply(new TimerProfilesChanged([new TimerProfileJson("busy", "1"), new TimerProfileJson("custom", "2")]))
            .Apply(new TimerProfilesChanged([new TimerProfileJson("custom", "3")]))
            .Apply(new PowerChanged(null));
        Assert.Equal("A", s.Name);
        Assert.Equal(10, s.Volume);
        Assert.False(s.PowerKnown);
        Assert.Equal("3", s.TimerProfiles!.Single(p => p.Slot == "custom").Json);
        Assert.Equal("1", s.TimerProfiles!.Single(p => p.Slot == "busy").Json);
    }
}
