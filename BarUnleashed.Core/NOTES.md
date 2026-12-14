# BarUnleashed.Core implementation notes

Assumptions taken where the specification (`work/specs`) is ambiguous or marked INFERRED. Each one is implemented leniently and can be revisited once verified on hardware.

## HTTP client

1. **Overload handling.** A 508 whose error text is exactly `Resource Limit Reached` is retried (default 2 times, 1 s apart). Other 508 replies (storage errors) and all uploads are never retried. Spec 02 section 3 row 16 says "treat 508 as retry after a pause" without numbers.
2. **Rate limit.** Default spacing between request starts is 250 ms (4 per second). The vendor library uses 2 per second; the firmware documents no limit. Configurable through `BusyBarClientOptions.MinRequestInterval`.
3. **Timeouts.** 15 s default, 120 s "long" for calls that block on the device (Wi-Fi connect and scan, log dump, storage read and remove, app install and delete, audio stop which can take 30 s). Uploads have no overall timeout because the device aborts after 3 to 5 s of idle time itself. The caller should set `HttpClient.Timeout` to infinite so these values govern.
4. **Firmware upload drop.** A connection error or timeout after the whole body was written is returned as `FirmwareUploadOutcome.ProbablyAccepted` (spec 06 section 6.3 step 4).
5. **BLE status 503** is returned as `BleState.Error` instead of throwing (spec 02 section 3 row 5).
6. **Audio stop 410** returns `false`; **apps/running 404** returns `null`.
7. **Error body.** Non JSON error bodies become the error text. `error_code` is read when present on any endpoint, not only update install and app stage.
8. **Draw clear.** With only an application name the query form is used; when element ids are given the JSON body form is used (spec: giving the name in both places is an error).
9. **Wi-Fi connect** always sends all four fields; `password` defaults to an empty string; `Unknown` or `Unsupported` security is rejected client side.
10. **Time set** is sent as UTC with `Z` (avoids `+` in the query). `ClockSync.SetDeviceTimeToPcAsync` adds 500 ms so the whole second format rounds instead of truncating.
11. **Storage paths** are validated client side (`/ext` prefix, letters, digits, `. _ - /`, max 255, no `..`). The device returns a bare 400 for violations.
12. **Name length** (max 20) is not enforced client side so the device's specific error text reaches the UI.
13. **Query encoding** uses `Uri.EscapeDataString` (so `/` becomes `%2F`, `:` becomes `%3A`). The firmware URL decodes query values; verify on hardware.
14. **WebSocket** `/api/status/ws` is covered only by `ISystemApi.GetStateStreamUri()`; the stream itself belongs to BarUnleashed.Link.

## JSON

15. DTO properties use `set`, not `init`: System.Text.Json source generation treats init-only properties like constructor arguments and resets missing ones to `default`, which would discard defaults such as empty lists.
16. Every enum has `Unknown = 0`; unknown wire values map to it. Numbers are accepted as strings for numeric fields, and numbers or booleans are accepted for string fields (`FlexibleStringConverter`). A JSON `null` for a list property still yields `null`.
17. `busy_bar_settings` missing from a snapshot or profile is parsed as the device defaults (theme `busy`, smart home on, show work only off), matching spec 02 section 2.7 item 4.

## Timer

18. **Skip with autostart off.** The firmware state machine shares the transition for "time up or skip" (spec 06 section 5.2). The controller therefore applies the autostart rule to skip as well: with autostart off the next phase waits paused at full length; with autostart on it keeps the current running or paused state. INFERRED.
19. **Restart phase for SIMPLE.** The snapshot has no total. The controller remembers totals of sessions it started (per card id), otherwise the caller must pass `simpleTotal`.
20. **Timestamp rule.** Each document is stamped `max(device now, last observed or issued + 1)`. Generation fails with `TimerTimestampException` when that would exceed device now + 60 s minus a 5 s safety margin (`FutureSafetyMarginMs`) that absorbs the 1 s resolution of `GET /api/time`.
21. **Commands project first.** Pause, resume, skip, restart and add time first advance the given snapshot to the new timestamp with the firmware state machine, so a stale UI snapshot does not resurrect time that has already run. Pausing a session that has already ended produces a stop.
22. **Confirmation.** `TimerService` reads back after writing and reports `Confirmed` when the read back timestamp is at least the sent one and the type matches. This assumes the device keeps the client's `snapshot_timestamp_ms` when it adopts a snapshot (spec says it re-publishes it).
23. **NOT_STARTED** documents include `busy_bar_settings` (the TypeScript model has it on every variant; the firmware tolerates it).
24. **Profiles.** A profile timestamp in the future is accepted and re-stamped by the device, so profiles are only stamped `max(now, last + 1)` per slot without a future check. Step of 5 minutes (device pickers) is not enforced.
25. **Clock offset** from `GET /api/time`: device time is truncated to whole seconds, so 500 ms is added and the PC reference is the request midpoint. Several samples are taken and the shortest round trip wins.
26. **Local countdown** ticks with millisecond precision; the device's tick is one second evaluated against its RTC. Display text rounds up to whole seconds.

## Capabilities

27. `minApiSemver` null means "present in every known version". `0.3.0 INFERRED` is treated as 0.3.0.
28. App queue endpoints (`apps/running`, `apps/queue`, `apps/queue/cancel`, "newer than 27.14.0 INFERRED"): unsupported at or below 27.14.0, supported at or above 29.1.0 (the analysed firmware), unknown in between. The probe is `GET /api/apps/queue`: 400 `Bad Request` or 404 `Not Found` means absent, success or 500/503 means present. One probe result is applied to all three.
29. The class is named `DeviceCapabilities` (not `Capabilities`) to avoid clashing with the `BarUnleashed.Core.Capabilities` namespace.

## Firmware

30. Preflight blocks below 40 % battery, when `install.is_allowed` is false, and when an install action appears to be in progress (action not `none` and event not `session_stop`/`none`). The in-progress heuristic is INFERRED from the enum names.
31. Self update (path A) polls `GET /api/update/status` until the action reaches `apply`, a failure status appears, or the connection drops, then waits for a new `boot_time`. INFERRED from spec 06 section 6.3.
32. `FirmwareDirectory` only parses directory JSON. The library performs no network calls other than to the device; downloading the directory or bundles is the application's decision (owner question 6).

## Draw and settings

33. `StatusImagePublisher` uses application name `busybar_win` (not the vendor's `draw_tool`) and file `status.png`. Back display images are written as 8 bit greyscale PNG; front as RGBA. Alpha handling on the device is INFERRED.
34. `align` is left unset unless given (device default INFERRED top_left).
35. Settings tokens are protected with DPAPI (current user, fixed non secret entropy) on Windows. Elsewhere `PlaintextRefusingSecretProtector` throws on store. A token stored under another scheme, user or machine reads back as `null`.
36. A corrupt settings file is renamed to `*.bad` and replaced by defaults; writes go through a temporary file and an atomic replace.
