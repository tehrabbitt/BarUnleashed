# Hardware test checklist (BLE on Windows)

For the owner, with a real BUSY Bar and a Windows 10 2004 or later PC with Bluetooth LE. Run the app with Advanced mode on so the log view shows the BLE diagnostics.

## Before you start

- Note the Windows build (`winver`), the Bluetooth adapter model and driver version (Device Manager), the bar firmware version and API version (Settings on the bar, or `GET /api/version` over USB).
- On the bar enable Bluetooth (Settings, or `POST /api/ble/enable` over USB). If it was paired with a phone, remove that pairing (on the bar, or `DELETE /api/ble/pairing`).
- Close the phone app so it does not grab the bar.

## 1. Adapter state

- [ ] Bluetooth on: the app reports the adapter as ready.
- [ ] Turn Bluetooth off in Windows settings: the app says Bluetooth is off. Turn it back on.
- [ ] Optional: in Privacy, deny apps access to Bluetooth (if the option exists on your build): note the message shown.

## 2. Scan

- [ ] The bar appears with its name and as "pairing mode" within 5 s.
- [ ] RSSI changes when you move the PC or the bar.
- [ ] Switch Bluetooth off on the bar: the entry disappears after about 15 s.

## 3. Pair

- [ ] Pair from the app. Expected: no PIN prompt, success within 10 s, the bar shows up in Windows Settings under Bluetooth devices.
- [ ] Note whether Windows showed any system dialog, and what the bar displayed.
- [ ] Pair again while already paired: reports success (already paired).

## 4. Connect and identify

- [ ] Connect. Expected: connected within 10 s, the app shows the serial number, API version and name.
- [ ] Note the MTU shown in the diagnostics (expected 240). If it is lower than 240, the live mirror will likely not work: report it.

## 5. Requests

- [ ] Change brightness to a fixed level and to auto. The bar changes within 1 to 2 s.
- [ ] Change the volume, rename the bar, read the time zone list.
- [ ] Start, pause and stop a timer.
- [ ] Open the Wi-Fi page: network scan and status load (the scan can take several seconds).
- [ ] Open the screen snapshot (front display). Note how long it takes.
- [ ] Draw or upload a small image (under 20 kB). Note the time and whether it arrives intact.
- [ ] Check that firmware upload is hidden or refused with a clear message.

## 6. Live state

- [ ] The live mirror shows the bar's screen and refreshes about once per second when it changes.
- [ ] Turn the encoder, press buttons, move the switch: brightness, timer and switch position update in the app within 5 s.
- [ ] Leave the app idle for 2 minutes: the connection stays up, no "no data" errors.

## 7. Out of range and back

- [ ] Walk away with the bar (or put it in a metal box) until the link drops. The app shows "reconnecting".
- [ ] Bring it back: reconnects without user action within about 30 s; requests and the live mirror work again.

## 8. Bar restart

- [ ] Restart the bar (`POST /api/reboot` over BLE or the bar menu). The app reconnects after the bar is up.

## 9. PC sleep

- [ ] Put the PC to sleep for a minute, wake it: the app reconnects.

## 10. Unplug the adapter (USB dongle only)

- [ ] Remove the dongle: the app reports no adapter. Plug it back: the adapter is ready again and connecting works.

## 11. Second host

- [ ] With the bar paired to the PC, try to pair the phone app: expected to be refused by the bar.
- [ ] Remove the PC pairing on the bar only, then connect from the PC: note the error (expected: not paired or pairing needed).
- [ ] Pair the bar with the phone, then try to pair from the PC: note the error text (expected: paired with another device).

## 12. Forget and re-pair

- [ ] Forget the bar in the app (removes the Windows bond). Remove the pairing on the bar.
- [ ] Pair and connect again from scratch. Everything in sections 4 to 6 works.

## What to capture when something fails

1. The step number and what you saw, with the exact error text.
2. The app log (Advanced, Logs) with the BLE diagnostics lines (session resets, retries, stray bytes, MTU).
3. Windows build, adapter model and driver version, bar firmware and API version.
4. Whether the bar showed as paired in Windows Settings at that moment.
5. For connection or pairing problems: Event Viewer entries from Bluetooth sources (System log and Applications and Services Logs, Microsoft, Windows, Bluetooth) around the time.
6. If possible, a Bluetooth trace, for example with the Bluetooth Virtual Sniffer from Microsoft's Bluetooth Test Platform viewed in Wireshark, started before the step. It shows the MTU exchange, CCCD writes, indications and their confirmations.
7. Over USB at the same time, `GET /api/ble/status` (shows connected, connectable or enabled and the remote address) and, if the bar became unresponsive, `GET /api/log` or the log dump.

Do not post serial numbers or Bluetooth addresses publicly; replace them with placeholders.
