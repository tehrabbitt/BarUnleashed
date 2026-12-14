# Simulator decisions on ambiguous or INFERRED spec points

Each item records what the specs leave open and which behaviour the simulator chose.

## Auth and request pipeline

1. Decision table row 5 (peer 127.0.0.1 is always allowed) is not emulated. The simulator binds to loopback, so every peer is 127.0.0.1 and the row would allow everything. `--transport` decides instead: `usb` means rows 6 and 7 are skipped, `wifi` applies the access mode.
2. Row 4 (on-device JavaScript marker header) is not emulated.
3. "Authenticated with a minted token" is decided by the `X-API-Token` value matching a minted token, whichever row allowed the request (also in Wi-Fi mode `enabled`). Such callers cannot mint, cannot revoke all, and can revoke only their own token.
4. `last_used_at` is updated whenever a minted token is presented and starts as `"0"`.
5. Check order: `..` in decoded path or query (403, `Connection: close`), OPTIONS (200, empty body, `Allow`), auth (403, `Connection: close`), `X-API-Sem-Ver` (400 malformed, 405 major mismatch, `GET /api/version` exempt), route lookup (400 unknown path, 405 wrong method with `Allow`, 400 when the endpoint is newer than the reported API version).
6. `x-api-token` and `x-api-sem-ver` query parameters are honoured only on `/api/status/ws`.
7. `minApiSemver` values: `newer than 27.14.0 INFERRED` is treated as 28.0.0, `0.3.0 INFERRED` as 0.3.0, null as always available.
8. Access key comparisons accept the key whenever one is stored, in any mode (consistent with "a key supplied with mode disabled/enabled is still stored").
9. `localOnly` has no effect: there is no cloud proxy.
10. Overload 508 is never produced.

## Uploads

11. Missing `Content-Length` or `Transfer-Encoding: chunked` gives 400 `Bad Request` with `Connection: close`. The spec says the length is mandatory but gives no status code.
12. Storage and asset uploads have no size limit unless `--max-storage-upload-kb` is set (firmware behaviour). Exceeding the fake file system capacity gives 508 `Failed to write file: no space` (text invented).
13. Idle timeouts: 3 s for storage and assets, 5 s for firmware and app packages, 408 `Upload timeout`.
14. Firmware bundles must be tar or tar.gz. Invalid archive: 400 `Update bundle unpack failed: archive open failure`. No `update.json`: 400 `Update installation preparation failed: manifest not found`. The manifest `version` becomes the firmware version after the simulated reboot.
15. The firmware unpacks before replying; the simulator replies after inspecting the archive, then runs unpack, prepare and apply (about 2.2 s at speed 1) and a reboot.

## Firmware update

16. Self update error texts are invented, the `error_code` values follow the spec: `Version parameter is missing`, `No update available`, `Version does not match the available version`, `Update already in progress` (409), `Battery level too low` (503).
17. `POST /api/update/check` while a check or install runs gives 409 `Update check already in progress`. Without Wi-Fi the call returns 200 and the check ends with status `failure` (instead of 503).
18. `GET /api/update/changelog` answers only for the current `available_version`, otherwise 400 `Bad Request`.
19. Reboot emulation: for `--reboot-seconds` all HTTP requests are aborted (connection reset) and WebSocket clients are dropped. Afterwards `boot_time` is the new boot moment and uptime restarts. Draw state, running app and audio are cleared; the timer is kept.

## Timer

20. Validation order: parse and bounds, then more than 60 s ahead (400 `Failed to parse snapshot`), then not newer than the last known timestamp (ignored, 200).
21. Interval bounds 5 min to 8 h and 2 to 35 cycles are enforced for snapshots and profiles (the vendor library example uses 2 min and 1 min, which the spec bounds reject). Simple profile total is 5 min to 24 h. Snapshot `time_left_ms` has no lower bound, so short test timers work.
22. `current_interval` is checked only against the 68 limit, not against the cycle count. A session ends after the work phase with index 2N-2 or any later work phase.
23. Snapshots the bar produces itself (phase change, end, input driven pause or start) update the last known timestamp. A client must stamp newer than the bar's last published snapshot.
24. `busy_bar_settings` is optional in profiles too, with the slot defaults (`busy`, `keep_out`).
25. Default profiles: busy = INTERVAL 20/5 min x3 without autostart, custom = SIMPLE 20 min, fake UUIDs.
26. Input side effects (INFERRED): switch `busy`/`custom` starts that slot's profile, `off`/`apps`/`settings` stops a running timer, `start` toggles pause or starts the current slot's profile when idle. `ok`, `back`, `up`, `down` only produce stream events.
27. With `trigger_smart_home` the emulated Matter switch follows the session.

## Display and drawing

28. Draw field errors use `elements[N].<field> is missing` and `elements[N].<field> value is invalid` (the second matches the documented example); other element texts are invented. `Nothing to display` is not produced.
29. Any active timer session (type other than NOT_STARTED) blocks draws with 409. If a drawing exists when a session starts, the timer screen takes precedence.
30. Only one application draws at a time, so `DELETE /api/display/draw` never returns 409; a name that is not drawing gives 400 `this application_name is currently not displaying anything`.
31. PNG images are size checked (400 `elements[N].path image is larger than the display`) and decoded for the screen. Other image formats are accepted and drawn as a placeholder box. Animations are drawn as a placeholder box sized from a `_WxH` suffix in the name.
32. Text uses two built-in bitmap fonts: 3x5 for `tiny` and `small`, 5x7 for all others. Scrolling and rounded corners are not rendered.
33. Front display content: timer screen (label in 3x5, remaining time in 5x7, progress bar; red work, green rest, amber paused) when a session is visible, else canvas, else mode screen (`APPS`, `SETTINGS`, black for `off`), else a clock. `show_work_phase_only` hides the timer during rest phases. The back display shows a text status page.

## Other endpoints

34. Device name length is counted in characters; allowed characters are printable ASCII except backtick and tilde.
35. `POST /api/time/timestamp`: a space in the value (a `+` decoded by query parsing) is turned back into `+`.
36. Wi-Fi connect: `Key <k> is missing` for missing top-level keys and for missing static `address`, `mask`, `gateway`; `ip_config` that is not an object or lacks a valid `ip_method` gives `ip_config is missing`. Connecting takes 1.2 s. Fake access points and passwords are listed in README.md.
37. BLE `disabled` is streamed as `READY`, `enabled` as `ADVERTISING`.
38. Matter: the commissioning window lasts 15 min, never completes, and ends as `failed`. The stream `timestamp` is in seconds (unit not specified). `DELETE /api/smart_home/pairing` reboots.
39. Account: `status` is `connected` when Wi-Fi is connected. `link` returns a fake code that never completes.
40. Apps: unknown `app_id` gives 404 `Not Found`. Settings PUT requires every key of the defaults with the same JSON type and the same `version`. Stage errors return 400 for `unpack_error`, `manifest_error`, `api_mismatch`. Queue installs never download anything (no outbound traffic): steps are simulated, and the item fails with `QUEUE_ERROR_DOWNLOAD` without Wi-Fi. Queue holds at most 16 items, then `queue_full`.
41. `DELETE /api/assets/upload` for a missing directory returns OK.
42. Storage: `mkdir` of an existing path, `rename` onto an existing path and removing `/ext` give 400.
43. `POST /api/audio/volume` without `silent=1` only increments `DeviceState.SoundEffectsPlayed`.
44. `GET /api/status/ws` without an upgrade gives 400 `Bad Request`.

## WebSocket

45. Messages: state-like kinds are coalesced per client, `input` and `apps_event` are queued (128, then dropped as a whole). Heartbeat at 991 ms without changes, at most 11 messages per second, frames at most every 100 ms and only when changed. `{"send":"all"}` always includes a frame. Enabling resets the per-client frame cache so a frame follows promptly.
46. Server pings every 10 s via ASP.NET Core keep-alive with a 10 s timeout.
47. The fifth client gets one `State` with `error {RESOURCE_LIMIT, FATAL}` and a normal close (1000).
