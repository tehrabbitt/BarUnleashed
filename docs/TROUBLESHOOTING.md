# Troubleshooting

## The bar is not found over USB

Check what Windows sees. In PowerShell, with the bar plugged in:

```powershell
Get-PnpDevice -PresentOnly | Where-Object { $_.InstanceId -match 'VID_37C1' } | Format-Table Status, Class, FriendlyName
Get-NetIPAddress -AddressFamily IPv4 | Where-Object IPAddress -like '10.0.4.*'
curl.exe -m 3 http://10.0.4.20/api/version
```

| What you see | Meaning |
|---|---|
| Nothing listed for `VID_37C1` | Windows does not see the bar. Try another cable (some are charge only) and a port directly on the PC |
| `Net` line with Status `Error` | The Windows driver refused the bar. See the next section |
| `Net` line `OK`, a `10.0.4.x` address, and curl prints a version | Windows is fine. If BarUnleashed still does not connect, please open an issue |
| `Net` line `OK` but no `10.0.4.x` address | The bar did not hand out an address. Unplug, wait five seconds, replug |

### Code 10 on "Flipper FZCO Network Interface"

This is the common one on an up to date Windows 11.

The bar presents itself to the PC as a USB network adapter (CDC-NCM) and uses the driver built into Windows, `usbncm.sys`. The September 2026 cumulative update, KB5124008, turned on a stricter check in that driver. Firmware built on the older TinyUSB USB stack reports a value the new check rejects, so the adapter fails to start with Code 10 (`STATUS_DEVICE_HARDWARE_ERROR`).

Flipper fixed this in BUSY Bar firmware **1.2.4** (released 2026-09-11, "Windows 11 USB Network Compatibility Fix"). Firmware 1.2.3 and older is affected. This fix is confirmed: a bar that showed Code 10 connected normally after its firmware was updated.

To confirm, check the version on the bar: Settings, Firmware, Version info.

Reinstalling the driver or picking a driver by hand does not help: the right driver is already bound. The bar needs newer firmware.

### Updating a bar that cannot connect to Windows

The bar can update itself from its own menu (Settings, Firmware, Check for update), but only when it is on Wi-Fi, and it has no way to type a Wi-Fi password. So something has to set up Wi-Fi first. Options that need no Mac or iPhone:

1. **A Linux machine over USB.** The Linux USB network driver has no such check. Plug the bar in, confirm with `curl -m 3 http://10.0.4.20/api/version`, then open `http://10.0.4.20` in a browser. That page is served by the bar itself and has a Network tab to join Wi-Fi and a Firmware tab to update. A Linux virtual machine with the bar's USB device passed through works too.
2. **Bluetooth in BarUnleashed.** On the bar: Settings, Bluetooth, on. In BarUnleashed: Bluetooth, scan, pair, connect, then Wi-Fi to join your network, then update from the bar's menu or the Firmware page. The Bluetooth transport is new and not yet confirmed on hardware.
3. **A Windows PC that has not received the update**, if you have one.

If the bar is already on 1.2.4 or newer and still shows Code 10, please open an issue with your Windows build number (`winver`) and the bar's firmware version.

## The timer does nothing on the bar

The bar ignores timer commands whose timestamp is older than its own, and it answers "OK" anyway. If the bar's clock is wrong this looks like the app doing nothing. Go to Settings, Bar clock, and choose "Set bar time from this PC".

## The live mirror is blank or says too many viewers

The bar allows four live connections at once. A browser tab left open on `http://10.0.4.20` counts as one. Close other clients.

## Pair this PC says "Bad Request"

Fixed in 0.9.2. Firmware 1.5.1 and older only accepts an access password of 4 to 10 digits. Version 0.9.1 generated a longer password with letters, which the bar refused. Update BarUnleashed, or type a password of 4 to 10 digits yourself.

## Wi-Fi control says access is disabled

Network access to the bar is off from the factory and can only be turned on from a trusted connection. Connect by USB or Bluetooth once and use Wi-Fi control, Pair this PC.

## Windows SmartScreen blocks the exe

The exe is not code signed. Compare the SHA-256 on the release page with `Get-FileHash BarUnleashed.exe`, then choose More info, Run anyway.

## Reporting a problem

Open an issue and include: BarUnleashed version (About page), Windows build (`winver`), bar firmware version, how the bar is connected, and what the page said. In Advanced mode, Tools has a log export.
