# 06. Device model

Facts about the BUSY Bar that a client UI needs. Citation prefix `repo/` is the firmware tree.

## 1. Hardware summary

| Item | Value | Source |
|---|---|---|
| Product model code | reported by `/api/status/device` field `otp_model`, example "BB.1" | `repo/applications/services/web_server/openapi/system.yaml` (StatusDevice) |
| Firmware targets | `f20`, `f21`, `f22`; the vendor firmware directory publishes files for f21 and f22 | service manifests (`targets=[...]` in `repo/applications/services/*/application.fam`), `kmp/components/cloud/rest/api/src/commonMain/kotlin/net/flipper/bsb/cloud/rest/model/BsbFirmwareUpdateTarget.kt` |
| Processors | a main MCU referred to as "U5" and a Silicon Labs Si917 wireless coprocessor (Wi-Fi, BLE, Matter); they talk over an internal link called intercom | file names `repo/applications/services/ble/ble_system_command_u5.c`, `ble_system_command_917.c`; `firmware_security` description in system.yaml. INFERRED: "U5" is an STM32U5 |
| Wi-Fi | 2.4 GHz only | app string `bsb_wifi_learnerrors_3_desc` |
| USB | CDC-NCM virtual Ethernet, VID 0x37C1 PID 0x6213 | document 01 |
| Storage | internal flash file system mounted at `/ext` | `repo/applications/services/storage/storage.h` |
| Battery | yes; charge %, voltage, current and USB voltage are reported | `/api/status/power` |
| Light sensor | yes, used for automatic brightness | `repo/applications/services/light_sensor`, `brightness_control` |
| Speaker | yes | `repo/applications/services/audio` |

The hardware documentation page in the repository is a stub (`repo/documentation/Hardware.dox.md`), so pin level and component details cannot be determined from the sources.

## 2. Displays

| | Front | Back |
|---|---|---|
| Role | large LED matrix facing visitors | small screen facing the owner |
| Resolution | 72 x 16 | 160 x 80 |
| Native format | RGB, 24 bits per pixel | 8 bit grey in the frame buffer, shown as 16 grey levels |
| Constants | `FRONT_DISPLAY_W`, `_H`, `_BPP` in `repo/applications/services/front_display/front_display.h:8-11` | `BACK_DISPLAY_W`, `_H`, `_BPP` in `repo/applications/services/back_display/back_display.h:13-16` |
| Frame buffer byte order | B, G, R per pixel (LVGL `RGB888`, `repo/applications/services/gui/gui_i.h:19`) | 1 byte per pixel (`L8`, `gui_i.h:23`), exported as 4 bit pairs |
| Snapshot | `GET /api/screen?display=0`, 3456 bytes before base64 | `GET /api/screen?display=1`, 6400 bytes, low nibble = first pixel of each pair |
| Live stream | yes, WebSocket and BLE | no |

Rendering advice for a faithful preview: the front display is an LED matrix with visible gaps. The web UI and the TypeScript library draw each pixel as a round or square dot on black (`ts/src/ScreenRenderer/LedRenderer.ts`). The vendor app overlays the frame on a picture of the bar (`Components_DeviceRender.bundle`). The port should draw its own bar outline and render 72 x 16 dots with a small gap; scale factors that give whole pixels (for example 6 px per dot with 1 px gap) look best.

Brightness: 0 to 100 or automatic (`repo/applications/services/brightness_control/brightness_control.h:9-10`). One value for both displays. The stream also reports `actual_brightness`.

## 3. Ways to put content on the displays

| Method | Use | Endpoint |
|---|---|---|
| Canvas draw with elements | Text, images, animations, countdowns, rectangles, XPM bitmaps layered over the current screen, on either display | `POST /api/display/draw`, document 02 section 2.5 |
| Upload then draw an image | Custom statuses (what the draw tool does) | `POST /api/assets/upload`, then draw with `type:"image"`, `path` |
| Timer themes | The BUSY screen background during a session | `busy_bar_settings.theme` in snapshot and profiles |
| On-device JavaScript app | Full custom behaviour | apps API |

There is no "push raw frame buffer" endpoint. Everything goes through the canvas elements or files.

### 3.1 Image formats accepted by the canvas

- PNG files are decoded on the device (the vendor draw tool uploads `temp.png`, `kmp/components/bridge/feature/draw-tool/impl/src/commonMain/kotlin/net/flipper/bridge/connection/feature/drawtool/impl/FDrawToolFeatureApiImpl.kt:141`; theme backgrounds accept `.bin`, `.png`, `.anim`, `repo/applications/main/busy/busy_theme.c:26-30`).
- LVGL binary images (`.image`, `.bin`) (`repo/documentation/File Formats.dox.md`, section Images).
- The image must not be larger than the target display or the draw is rejected with 400 (`repo/applications/services/web_server/http_api/api_display.c:297-323`).
- Recommended for the port: 72 x 16 PNG with 8 bit RGB or RGBA for the front, 160 x 80 greyscale PNG for the back. INFERRED: alpha is honoured because the canvas has an `opacity` field and animation files have an alpha colour format; verify on hardware.

### 3.2 Animation files (`.anim`, signature "bicycle1")

Described in `repo/documentation/File Formats.dox.md` and defined in `repo/lib/anim_file/anim_file_format.h`. Packed little endian header:

| Offset | Size | Field |
|---|---|---|
| 0 | 8 | signature `bicycle1` |
| 8 | 1 | flags |
| 9 | 1 | width |
| 10 | 1 | height |
| 11 | 1 | colour format: 0 = BGR888, 1 = Gray4 (two pixels per byte, high nibble first), 2 = BGRA8888 |
| 12 | 2 | max mask length |
| 14 | 2 | max pixel length |
| 16 | 1 | frames per second |
| 17 | 1 | unused |
| 18 | 4 | sections chunk length |
| 22 | 4 | frames chunk length |
| 26 | 4 | section count |
| 30 | 4 | frame count |

Then the sections chunk (each: `start` u32, `end` u32, `frame_offs` u32, NUL terminated name) and the frames chunk (each frame: 1 byte joint encoding with pixel encoding in the low 4 bits (0 raw, 1 run-length, 2 QOI-like) and mask encoding in the high 4 bits (0 nothing changed, 1 all pixels present, 2 and 3 binary run-length, 4 bitmap), `mask_length` u16 in bits, `pixel_length` u16 in bytes, then mask data and pixel data). Sections are named frame ranges that the canvas `section` field selects; "default" means the whole file.

Encoder references: `repo/scripts/seq2anim.py` and the web UI's `repo/assets/frontend/util/seq2anim.ts` (both GPL-2.0-or-later; see docs/LICENSING-NOTES.md before reusing code). Note the nibble order of Gray4 in animation files (high nibble first) is the opposite of the L4 order in screen snapshots (low nibble first, `repo/lib/toolbox/color.c:128`).

Recommendation: v1 does not need to write `.anim` files. Static PNG statuses cover the vendor app's draw tool. Animation authoring is a later feature.

### 3.3 Stock assets on the device

Referenced with `stock_path: "shared/<file name>"` (only the file name part is used, `api_display.c:263-285`).

- Animations (source names in `repo/assets/shared/animations/`, built to `.anim`): `back_soon_72x16`, `booked_72x16`, `chill_time_72x16`, `coding_72x16`, `dnd_72x16`, `flow_72x16`, `keep_out_72x16`, `low_social_battery_72x16`, `lunch_72x16`, `meeting_72x16`, `on_air_72x16`, `on_call_72x16`, `wave_invitation_72x16`, `transition_select_72x16`, `start_menu_31x16`, `azuki_16x16`, `calendar_event_16x16`, `calendar_reminder_16x16`, `spinner_back_16x16`, `spinner_front_8x8`.
- Sounds (built to `.snd`): `volume_change`, `calendar_event_starts`, `calendar_reminder_ends` (`repo/assets/shared/sounds/`).
- The exact file names on a given firmware should be confirmed with `GET /api/storage/list?path=/ext/apps_assets/shared/animations`.

### 3.4 Fonts

Text elements name one of nine bitmap fonts (`repo/applications/services/web_server/http_api/api_display.c:72-93`). Printable ASCII only (OpenAPI `TextElement.text` pattern).

| API name | Firmware font | Height | TTF for previews (OFL 1.1) |
|---|---|---|---|
| `tiny` | busy tiny | 4 px | `repo/assets/shared/fonts/ttf/busy_tiny.ttf` |
| `small` | busy regular 5 | 5 px | `busy_regular_5px.ttf` |
| `normal` | busy regular 7 | 7 px | `busy_regular_7px.ttf` |
| `condensed` | busy condensed 7 | 7 px | `busy_condensed_7px.ttf` |
| `bold` | busy bold 7 | 7 px | `busy_bold_7px.ttf` |
| `large` | busy regular 9 | 9 px | `busy_regular_9px.ttf` |
| `extra_large` | busy bold 10 | 10 px | `busy_bold_10px.ttf` |
| `global` | LanaPixel regular 11 (wide Unicode coverage in the TTF, but the API accepts ASCII only) | 11 px | `lana_pixel_regular_11px.ttf` |
| `superscript` | busy superscript 7 | 7 px | `busy_superscript_7px.ttf` |

Pixel heights are INFERRED from the file names. The TTF files let a Windows preview render text exactly as the bar will, when drawn at the nominal pixel size without anti-aliasing.

## 4. Controls and inputs

| Control | Events | HTTP key names | Source |
|---|---|---|---|
| Buttons OK, BACK, START | press, release, short, long, repeat | `ok`, `back`, `start` | `repo/applications/services/input/input_common.h`, `input.h` |
| Rotary encoder | step up, step down | `up`, `down` | `repo/applications/services/state_publisher/subscriptions.c:462-470` |
| Mode switch with five positions | BUSY, CUSTOM, OFF, APPS, SETTINGS | `busy`, `custom`, `off`, `apps`, `settings` | `repo/applications/services/web_server/http_api/api_input.c` (table `input_keys`) |

- Holding START and BACK for 3 seconds restarts the bar (app string `bsb_ble_learnerrors_7_desc`). This cannot be triggered over HTTP because the API only produces short presses.
- The switch position decides what the bar shows: BUSY and CUSTOM start the timer profile stored in the matching slot, APPS opens the app menu, SETTINGS the settings menu, OFF a low power state (INFERRED from the position names and the app strings "Switch to APPS, Setup").
- A client sees all physical input as stream events and can inject input with `POST /api/input`. Injecting a switch position changes the logical mode; the physical switch stays where it is, so the two can disagree until the user moves the switch (INFERRED).

Status light: an RGB status LED. The draw API can blink it once in a chosen colour (`led_notification_color`, handled at `repo/applications/services/web_server/http_api/api_display.c:821-841` with the notification preset). The timer drives it during sessions (`repo/applications/services/busy_timer/busy_timer_status_lights.c`). No endpoint sets it directly.

Audio: volume 0 to 100. Playable files are raw PCM, mono, 44100 Hz, signed 16 bit little endian, no header, extension `.snd` (`repo/applications/services/audio/audio.h:49-53`). Conversion recipe used by the vendor script: resample to 44.1 kHz mono and write `pcm_s16le` (`repo/scripts/audio.py:55-108`). In .NET this is a few lines with NAudio or by writing samples directly.

## 5. BUSY timer

### 5.1 Concepts

| Concept | Meaning | Source |
|---|---|---|
| Profile | A stored preset: title, id (UUID), sort order, timer settings, bar settings, timestamp. Two slots: `busy` and `custom`, matching the two timer positions of the switch | `repo/applications/services/busy_timer/busy_timer_profile.h:14-25` |
| Snapshot | The complete live state of the timer at one instant | `busy_timer_snapshot.h:14-52` |
| Card id | UUID that says which profile (or app-side mode card) a running session belongs to | `busy_timer_common.h:35`, validation `busy_timer_common.c:199-221` |
| Bar settings | `theme` (name, max 64 chars), `show_work_phase_only`, `trigger_smart_home` | `repo/applications/main/busy/busy_common.h` |

Timer modes (`busy_timer_common.h:42-47`): INFINITE (no countdown), SIMPLE (one countdown), INTERVAL (work and rest phases repeated).

Limits and defaults (`busy_timer_common.h:13-33`):

| Setting | Min | Max | Step on device | Default |
|---|---|---|---|---|
| Simple total time | 5 min | 24 h | 5 min | 20 min |
| Interval work | 5 min | 8 h | 5 min | 20 min |
| Interval rest | 5 min | 8 h | 5 min | 5 min |
| Work cycles | 2 | 35 | 1 | 3 |
| Autostart | | | | off |

Default theme for slot busy is `busy`, for slot custom `keep_out` (`busy_common.h`). Shipped themes (`repo/applications/main/busy/resources/apps_assets/busy/themes/`): `back_soon`, `booked`, `chill_time`, `coding`, `dnd`, `flow`, `keep_out`, `low_social_battery`, `lunch`, `meeting`, `on_air`, `on_call`, plus the built-in default `busy`. That is 13, matching the 13 theme images in the app (`Theme-1-Busy` to `Theme-13-Booked`). A theme is a directory `/ext/apps_assets/busy/themes/<name>/theme.json` with `{"bg_path": "<file>", "order": <int>}` where the file is `.bin`, `.png` or `.anim` (`repo/applications/main/busy/busy_theme.c:6-30`; example `.../themes/on_air/theme.json`). Custom themes can be created through the storage API; the web UI does this in `repo/assets/frontend/stores/busyThemeStore.ts:22-23`, `:267-271`. An unknown theme name falls back to the default (`repo/applications/main/busy/busy.c:328-330`).

### 5.2 State machine (firmware)

States (`repo/applications/services/busy_timer/busy_timer.h:19-24`): `Idle`, `Work`, `Rest`. Plus a running or paused flag.

Transitions (`busy_timer.c:205-235`, `:338-372`):

```
Idle --start--> Work
Work --time up or skip-->
        INFINITE or SIMPLE:           Idle (session ends)
        INTERVAL, more cycles left:   Rest
        INTERVAL, last work phase:    Idle
Rest --time up or skip--> Work        (INTERVAL only)
```

- Interval index: 0 based counter of phases, even = work, odd = rest. A session with N work cycles has indices 0 .. 2N-2; it ends after the work phase with index 2N-2 (`busy_timer.c:216-222`, `:278-288`). The rest after the last work phase does not exist.
- When a phase ends by time: with autostart on, the next phase starts running at once; with autostart off, the timer moves to the next phase and stops (paused at full time) until the user starts it, and an "interval ended" event fires (`busy_timer.c:347-371`, `:404-420`).
- Infinite mode has no ticking; remaining time is undefined (`busy_timer.c:248-249`, `:316-318`).
- Tick resolution is one second, evaluated 30 times per second against the real time clock (`busy_timer.c:11`, `:374-425`). A paused timer keeps its remaining time.
- Device-side actions: start by profile slot, stop, toggle pause, skip, finalize, add time in minutes (`busy_timer.h:94-104`). None of these has its own HTTP endpoint. Over HTTP every action is expressed by writing a new snapshot (below), or by injecting key presses.

### 5.3 Snapshot semantics for clients

How to read a snapshot (`busy_timer.c:432-476`):

| `type` | Meaning | Remaining time now |
|---|---|---|
| `NOT_STARTED` | idle | none |
| `INFINITE` | open-ended session, `is_paused` tells if it is paused | none; elapsed time is not tracked by the bar |
| `SIMPLE` | countdown | if paused: `time_left_ms`; if running: `time_left_ms - (now - snapshot_timestamp_ms)` |
| `INTERVAL` | phase `current_interval` (even work, odd rest) | same formula with `current_interval_time_left_ms`; phase length is `current_interval_time_total_ms` |

The bar publishes a new snapshot when something changes (start, pause, phase change, stop), not every second, with a 250 ms debounce (`busy_timer.c:12`, `:522-530`). The client must run its own display countdown from the last snapshot using the formula above and the offset between PC clock and bar clock. Take the clock offset from the `timestamp` of stream messages or `GET /api/time`.

How to command the timer by writing a snapshot (`busy_timer.c:547-621`): the bar stops its timer, adopts mode, phase, remaining time, card id and bar settings from the snapshot, starts counting from `snapshot_timestamp_ms` if `is_paused` is false, shows the BUSY screen with the given theme, and re-publishes the snapshot to its other links.

| Intent | Snapshot to write |
|---|---|
| Start simple timer of D ms | `type: SIMPLE`, `time_left_ms: D`, `is_paused: false` |
| Start interval session | `type: INTERVAL`, `current_interval: 0`, total and left = work length, `interval_settings`, `is_paused: false` |
| Start open-ended session | `type: INFINITE`, `is_paused: false` |
| Pause | same type and phase, current remaining time, `is_paused: true` |
| Resume | same with `is_paused: false` |
| Skip to next phase | `current_interval + 1`, total and left = length of that phase |
| Restart phase | same `current_interval`, left = total |
| Add time | larger `time_left_ms` (and total for interval) |
| Stop | `type: NOT_STARTED` |

Always include `card_id` (use the `id` of the profile being run, or a client generated UUID), `busy_bar_settings`, and `snapshot_timestamp_ms = current Unix time in ms` taken from a clock that agrees with the bar. Rules that bite (also in document 02): a timestamp not greater than the bar's last one is ignored with HTTP 200; more than 60 s in the future is rejected with 400.

Profiles: writing a profile changes what the physical switch position starts. Same timestamp rule (`busy_timer.c:623-666`). The stream field `timer_profiles` reports both slots after any change.

Smart home side effect: when `trigger_smart_home` is true the emulated Matter switch follows the session (on while busy), and a Matter controller toggling the switch can start or stop the timer (`repo/applications/services/busy_timer/busy_timer_smart_home.c`). Details beyond that were not traced.

### 5.4 Hardcore, Zen and other app-side notions

The firmware knows only the three timer types. "Hardcore mode" (no skip, no early stop), mode cards and their videos, focus music and app blocking are app-side rules. A Windows client can implement Hardcore as a client policy but cannot prevent the user from stopping the timer on the bar itself.

## 6. Firmware update

### 6.1 Version directory

`https://update.busy.app/busybar-firmware/directory.json`, public, no authentication (`repo/applications/system/updater/settings/interface_v2.h:10`). Shape (`repo/applications/system/updater/helpers/update_parser.c:11-34`, `kmp/components/cloud/rest/api/src/commonMain/kotlin/net/flipper/bsb/cloud/rest/model/`):

```
{ "channels": [ { "id": "release" | "release-candidate" | "development",
                  "title": string, "description": string,
                  "versions": [ { "version": string, "changelog": string, "timestamp": int,
                                  "files": [ { "url": string, "target": "f21" | "f22",
                                               "type": "update_signed_tgz" | "update_tgz" | other,
                                               "sha256": hex string } ] } ] } ] }
```

Selection rule used by the vendor library (`kmp/components/bridge/feature/firmware-update/impl/src/commonMain/kotlin/net/flipper/bridge/connection/feature/firmwareupdate/impl/LanUpdateVersionProvider.kt`): channel by id (release by default), newest version by `timestamp`, file whose `target` equals `"f" + /api/status/firmware.target` and whose `type` is `update_signed_tgz`.

### 6.2 Bundle format

A tar archive, optionally gzip compressed (auto-detected, `repo/applications/system/updater/updater_normal.c:329`). It contains a manifest `update.json` (`repo/lib/toolbox/update_lib/common_vals.h:3`) with keys `version`, `target`, `updater_stage`, `updater_stage_crc32`, `updater_resources`, `updater_sil_fw`, `updater_sil_radio_fw`, `updater_dfu`, `update_name`, `security_flags` (`repo/lib/toolbox/update_lib/update_manifest.c:84-114`) and the files those keys name. `security_flags` bits: 1 radio image signed, 2 application image signed, 4, 8, 16 encrypted images (`update_manifest.h:23-29`). Bundles are built by `repo/scripts/update_bundle.py`. A client never needs to build or open a bundle; it only moves the file.

### 6.3 Procedures

Path A, self update (needs the bar on Wi-Fi with internet):

1. `POST /api/update/check`
2. Watch `update_check` in the stream or poll `GET /api/update/status` until `check.status` is `available`
3. Optional: `GET /api/update/changelog?version=V`
4. `POST /api/update/install?version=V`
5. Follow `install.action` download, sha_verification, unpack, prepare, apply, with `download.received_bytes` and `total_bytes` for a progress bar
6. The bar reboots. Detect completion by a changed `boot_time` or `version`

Path B, push from the PC (USB or LAN; this is what the vendor desktop flow does over USB):

1. Download `directory.json`, pick the file, download it, verify SHA-256
2. Check `GET /api/update/status` `install.is_allowed` (battery at least 40 %, `updater_normal.c:17`)
3. `POST /api/update` with the file as body, `Content-Type: application/octet-stream`, `Content-Length` set, steady stream without pauses longer than 5 s. Max 100 MiB
4. Reply 200 means accepted; the bar unpacks and reboots. A dropped connection after the whole body was sent should be treated as probable success (the vendor library does: `kmp/components/tools/firmware-update/impl/src/commonMain/kotlin/net/flipper/bridge/device/firmwareupdate/uploader/api/FirmwareUploaderApiImpl.kt:101-104`)
5. Wait for the bar to come back (USB probe), compare versions. The vendor text says up to 3 to 5 minutes

Path C, local file: same as B with a file the user picked. Allows offline updates and downgrades; signature checking is the bar's job (`firmware_security` tells whether verification is active).

Auto update: `GET` and `POST /api/update/autoupdate` with a nightly window.

Risk note for the port: flashing is the only operation that can leave the bar unusable if interrupted. Show a clear "do not unplug" state, block other requests during upload, and never start with battery below 40 %.

## 7. JavaScript apps

Format (`repo/documentation/JavaScript Applications.dox.md:17-134`):

```
<app id>/                       directory name = manifest id, lowercase, at least three dot separated parts
  appmeta/manifest.json         required: format_version (1), id, name, version (x.y.z), api_version;
                                optional: description, author, heap_size_kib (default 128, max 512), debug
  appmeta/settings.json         optional settings schema: boolean, integer, string, enum, color, time, geolocation, group
  appmeta/icon_front_8x8.png    optional
  appmeta/icon_back_11x11.png   optional
  scripts/main.js               required entry point
  <other dirs>                  free form resources
```

Package: tar or tgz of that directory (`repo/applications/services/js_app_installer/js_app_installer.c:146-167`; the vendor CLI builds `dist/<id>.tgz`, `the busy-tools repository/README.md`). Installed location: `/ext/user_assets/<app id>/`.

Install from a local file: `POST /api/apps/stage` (body = package) returns `install_key` and the manifest summary, and `installed` if a version is already present; then `POST /api/apps/install?install_key=K`. Staging first lets the client show "Install X version Y by Z?" before committing.

Install from a URL (newer firmware): `POST /api/apps/queue` with `{type:"install", url, version?}`; progress arrives as `apps_state` and the result as `apps_event` in the stream.

Run and manage: launch, quit, running, delete, settings get, put, reset. Apps run at their own priority and can be refused while a timer session is active (409).

Apps talk to the bar through the same HTTP API with a restricted allow-list (`repo/applications/services/web_server/http_api/api_root.c:150-169`), which is why an app's display output looks exactly like canvas draws.

## 8. File system map

| Path | Content | Source |
|---|---|---|
| `/ext/user_assets/<name>/` | uploaded assets per application name; installed JS apps | `api_assets.c:5`, JS docs |
| `/ext/user_assets/draw_tool/` | draw tool statuses (`yyyy-MM-dd_HH-mm-ss.png`, `temp.png` preview, `.sync.tmp`) | `kmp/components/tools/drawtool/api/src/commonMain/kotlin/net/flipper/tools/drawtool/api/DrawToolStatusDirectoryLayout.kt:45-71` |
| `/ext/apps_assets/shared/{animations,images,sounds}/` | stock assets | `repo/applications/services/storage/storage.h:27-29`, theme example |
| `/ext/apps_assets/busy/themes/<name>/theme.json` | timer themes | `busy_theme.c` |
| `/ext/apps_data/` | per-service data, token list, JS app data under `js_apps` | `api_tokens.c:17`, `repo/lib/js_app/js_app_common.h:12-13` |
| `/ext/update/` | update download and staging | `repo/applications/system/updater/updater_paths.h` |
| `/ext/log.txt` | default log dump target | `api_log.c` |

A file manager in the client should treat everything outside `/ext/user_assets` as read-only by default. Deleting stock assets or service data can break built-in screens.
