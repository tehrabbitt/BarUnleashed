// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Text;
using BarUnleashed.Link.Screen;
using Google.Protobuf;
using P = BarUnleashed.Link.Proto;

namespace BarUnleashed.Link.Stream;

/// <summary>Turns one serialized BSB_State.State into immutable records.</summary>
public static class StateMessageDecoder
{
    public static DecodedStateMessage Decode(ReadOnlySpan<byte> payload)
    {
        P.State msg;
        try
        {
            msg = P.State.Parser.ParseFrom(payload);
        }
        catch (InvalidProtocolBufferException ex)
        {
            throw new InvalidDataException("State message is not valid protobuf.", ex);
        }
        return Map(msg);
    }

    public static DecodedStateMessage Map(P.State msg)
    {
        var time = ToTime(msg.Timestamp);
        var changes = new List<StateChange>(msg.Updates.Count);
        var skipped = 0;
        foreach (var u in msg.Updates)
        {
            StateChange? c;
            try
            {
                c = MapUpdate(u, time);
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IOException)
            {
                skipped++;
                continue;
            }
            if (c is not null) changes.Add(c with { DeviceTime = time });
        }
        DeviceError? error = msg.Error is not null
            ? new DeviceError((DeviceErrorCause)(int)msg.Error.Cause, (DeviceErrorSeverity)(int)msg.Error.Severity)
            : null;
        return new DecodedStateMessage(time, changes, error) { SkippedUpdates = skipped };
    }

    internal static DateTimeOffset ToTime(ulong unixMs) =>
        unixMs > (ulong)DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()
            ? DateTimeOffset.MaxValue
            : DateTimeOffset.FromUnixTimeMilliseconds((long)unixMs);

    private static StateChange? MapUpdate(P.StateUpdate u, DateTimeOffset time) => u.StateCase switch
    {
        P.StateUpdate.StateOneofCase.DeviceName => new NameChanged(u.DeviceName.Name),
        P.StateUpdate.StateOneofCase.Power => new PowerChanged(MapPower(u.Power)),
        P.StateUpdate.StateOneofCase.Brightness => new BrightnessChanged(new BrightnessInfo(
            u.Brightness.SettingCase == P.Brightness.SettingOneofCase.Automatic,
            u.Brightness.SettingCase == P.Brightness.SettingOneofCase.Manual ? (int)u.Brightness.Manual.Brightness : null,
            (int)u.Brightness.ActualBrightness)),
        P.StateUpdate.StateOneofCase.AudioVolume => new VolumeChanged((int)u.AudioVolume.Volume),
        P.StateUpdate.StateOneofCase.Wifi => new WifiChanged(MapWifi(u.Wifi)),
        P.StateUpdate.StateOneofCase.UpdateState => new FirmwareUpdateChanged(new FirmwareUpdateInfo(
            (FirmwareUpdateEvent)(int)u.UpdateState.Event,
            (FirmwareUpdateAction)(int)u.UpdateState.Action,
            (FirmwareUpdateStatus)(int)u.UpdateState.Status)),
        P.StateUpdate.StateOneofCase.UpdateCheck => new FirmwareCheckChanged(MapCheck(u.UpdateCheck)),
        P.StateUpdate.StateOneofCase.Timezone => new TimezoneChanged(new TimezoneInfo(u.Timezone.Name, u.Timezone.Offset, u.Timezone.Abbr)),
        P.StateUpdate.StateOneofCase.Matter => new MatterChanged(new MatterInfo(
            (int)u.Matter.FabricCount,
            (MatterCommissioning)(int)(u.Matter.State?.Status ?? P.MatterCommissioningStatus.NeverStarted),
            u.Matter.State is { Timestamp: > 0 } st ? ToTime(st.Timestamp) : null)),
        P.StateUpdate.StateOneofCase.Frame => MapFrame(u.Frame, time) is { } f ? new FrameReceived(f) : null,
        P.StateUpdate.StateOneofCase.Input => MapInput(u.Input) is { } i ? new InputReceived(i) : null,
        P.StateUpdate.StateOneofCase.Timer => new TimerChanged(DecodeJson(u.Timer.Json)),
        P.StateUpdate.StateOneofCase.Ble => new BleChanged(new BleInfo(
            (BleStatus)(int)u.Ble.Status, u.Ble.HasRemoteAddress ? u.Ble.RemoteAddress : null)),
        P.StateUpdate.StateOneofCase.AutoUpdateState => new AutoUpdateChanged(new AutoUpdateInfo(
            u.AutoUpdateState.Enabled,
            (int)(u.AutoUpdateState.Interval?.Start ?? 0),
            (int)(u.AutoUpdateState.Interval?.End ?? 0))),
        P.StateUpdate.StateOneofCase.TimerProfiles => new TimerProfilesChanged(
            u.TimerProfiles.Profiles_.Select(p => new TimerProfileJson(p.Name, DecodeJson(p.Json))).ToArray()),
        P.StateUpdate.StateOneofCase.AppsState when u.AppsState.ValueCase == P.Apps.State.ValueOneofCase.QueueOperationDetail =>
            new AppQueueProgressChanged(new AppQueueDetail(
                u.AppsState.QueueOperationDetail.ItemId,
                u.AppsState.QueueOperationDetail.Step,
                u.AppsState.QueueOperationDetail.HasProgress ? (int)u.AppsState.QueueOperationDetail.Progress : null)),
        P.StateUpdate.StateOneofCase.AppsEvent when u.AppsEvent.ValueCase == P.Apps.Event.ValueOneofCase.QueueOperationResult =>
            new AppQueueCompleted(new AppQueueResult(
                u.AppsEvent.QueueOperationResult.ItemId,
                (AppQueueError)(int)u.AppsEvent.QueueOperationResult.Error)),
        _ => null,
    };

    private static PowerInfo? MapPower(P.Power p) => p.StateCase == P.Power.StateOneofCase.Known
        ? new PowerInfo(
            (BatteryState)(int)p.Known.BatteryStatus,
            (int)p.Known.BatteryChargePercent,
            (int)p.Known.BatteryVoltageMv,
            p.Known.BatteryCurrentMa,
            (int)p.Known.UsbVoltageMv)
        : null;

    private static WifiInfo MapWifi(P.Wifi w)
    {
        var addresses = w.IpAddresses
            .Select(a => new WifiIpAddress((IpProtocol)(int)a.Protocol, (IpMethod)(int)a.Method, a.Address, a.Gateway, a.Netmask))
            .ToArray();
        if (w.WifiStateCase == P.Wifi.WifiStateOneofCase.Active)
        {
            var a = w.Active;
            var state = a.Status switch
            {
                P.WifiConnectionStatus.Connected => WifiLinkState.Connected,
                P.WifiConnectionStatus.Connecting => WifiLinkState.Connecting,
                P.WifiConnectionStatus.Disconnecting => WifiLinkState.Disconnecting,
                P.WifiConnectionStatus.Reconnecting => WifiLinkState.Reconnecting,
                _ => WifiLinkState.Unknown,
            };
            return new WifiInfo(state, a.Ssid, a.Bssid, (int)a.Channel, a.Rssi, (WifiSecurity)(int)a.Security, addresses);
        }
        var s = w.WifiStateCase == P.Wifi.WifiStateOneofCase.Inactive ? WifiLinkState.Inactive : WifiLinkState.Unknown;
        return new WifiInfo(s, null, null, 0, 0, WifiSecurity.Unknown, addresses);
    }

    private static FirmwareCheckInfo MapCheck(Proto.Updates.CheckState c)
    {
        var ev = (FirmwareCheckEvent)(int)c.Event;
        return c.StatusCase switch
        {
            Proto.Updates.CheckState.StatusOneofCase.Available => new FirmwareCheckInfo(ev, FirmwareCheckResult.Available, c.Available.Version),
            Proto.Updates.CheckState.StatusOneofCase.Unavailable => new FirmwareCheckInfo(ev, c.Unavailable.Reason switch
            {
                Proto.Updates.CheckError.NotAvailable => FirmwareCheckResult.NotAvailable,
                Proto.Updates.CheckError.Failure => FirmwareCheckResult.Failure,
                Proto.Updates.CheckError.Idle => FirmwareCheckResult.Idle,
                _ => FirmwareCheckResult.Unknown,
            }, null),
            _ => new FirmwareCheckInfo(ev, FirmwareCheckResult.Unknown, null),
        };
    }

    private static DeviceInput? MapInput(Proto.Inputs.InputEvent i) => i.EventCase switch
    {
        Proto.Inputs.InputEvent.EventOneofCase.ButtonEvent =>
            new ButtonInput((InputButton)(int)i.ButtonEvent.Button, (ButtonAction)(int)i.ButtonEvent.Action),
        Proto.Inputs.InputEvent.EventOneofCase.SwitchEvent => new SwitchInput((SwitchPosition)(int)i.SwitchEvent.Position),
        Proto.Inputs.InputEvent.EventOneofCase.EncoderEvent => new EncoderInput(i.EncoderEvent.Delta),
        _ => null,
    };

    internal static ScreenFrame? MapFrame(Proto.Frames.Frame f, DateTimeOffset time)
    {
        if (f.Width == 0 || f.Height == 0 || f.Width > 1024 || f.Height > 1024) return null;
        var image = FrameDecoder.Decode(
            (FrameEncoding)(int)f.Encoding,
            (FramePixelFormat)(int)f.PixelFormat,
            (int)f.Width,
            (int)f.Height,
            f.Data.Span);
        return new ScreenFrame((DisplayKind)(int)f.Screen, image, (FrameEncoding)(int)f.Encoding, time);
    }

    internal static string DecodeJson(Proto.Util.Json? json)
    {
        if (json is null) return string.Empty;
        var bytes = json.Data.Span;
        var gzip = json.Compression == Proto.Util.Compression.Gzip || (bytes.Length > 2 && bytes[0] == 0x1F && bytes[1] == 0x8B);
        if (!gzip) return Encoding.UTF8.GetString(bytes);
        using var input = new MemoryStream(bytes.ToArray());
        using var z = new GZipStream(input, CompressionMode.Decompress);
        using var reader = new StreamReader(z, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
