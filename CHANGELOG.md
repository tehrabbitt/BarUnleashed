# Changelog

## 0.9.1 (2026-12-13)

First public release. Alpha: confirmed over USB on a real bar, Bluetooth and Wi-Fi control tested against a simulated bar only.

- USB, live mirror, timer, device settings, Wi-Fi setup, Wi-Fi control, Bluetooth transport, firmware update, apps, tray icon
- Local notification webhook API with adapters for GitHub, Home Assistant, Uptime Kuma, Grafana and Alertmanager
- Call status from microphone use, with heuristics for Microsoft Teams, Zoom and Webex
- Advanced mode: remote control, file manager, API console, logs, access tokens
- Built-in simulated bar (`--sim`)

Known issues

- Bluetooth and Wi-Fi control are not yet confirmed against real hardware
- Bars on firmware older than 1.2.4 do not connect by USB on Windows 11 with KB5124008 or later. See docs/TROUBLESHOOTING.md
- No draw tool yet
