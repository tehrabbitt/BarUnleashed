# Security

## Reporting a vulnerability

Please report security problems privately through GitHub: Security tab, "Report a vulnerability". Do not open a public issue for something exploitable.

## What to know

- BarUnleashed talks to the bar over plain HTTP, because the bar offers nothing else. On USB and Bluetooth this stays between your PC and the bar. On Wi-Fi it crosses your local network unencrypted, including the access token.
- The notification API is off by default and listens on `127.0.0.1` only. Opening it to your network requires a token. Its threat model is in [BarUnleashed.Automation/SECURITY.md](BarUnleashed.Automation/SECURITY.md).
- Access tokens are stored with Windows DPAPI under your user account, in the settings file next to the exe.
- Release binaries are built by GitHub Actions from the tagged source and are not code signed. Each release lists SHA-256 checksums.

Problems in the bar's own firmware should go to Flipper.
