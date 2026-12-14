# BarUnleashed.Automation: notes and assumptions

Research done on 2026-12-12. Everything about third party apps below is from public sources listed per section; nothing here was tested on a real Windows machine with Teams, Zoom or Webex, so every detector is marked with its expected reliability.

## 1. HTTP server choice

Chosen: a small HTTP/1.1 server on `System.Net.Sockets.TcpListener` (`Server/HttpWire.cs`, `Server/NotificationApiServer.cs`).

- `HttpListener` (http.sys) needs a URL ACL reservation (`netsh http add urlacl`, admin) for anything except `localhost`, which breaks the "no admin rights" rule for LAN mode.
- Kestrel would need `<FrameworkReference Include="Microsoft.AspNetCore.App" />` in this library and therefore in the app. In a self contained single file win-x64 build that pulls the ASP.NET Core shared framework assemblies into the exe (several MB even after trimming, and the Avalonia app is not expected to trim aggressively). The API is eight routes with JSON bodies, so a full web stack buys little.
- TcpListener gives exact control over the security relevant parts: header and body size limits, timeouts, rejecting `Transfer-Encoding`, duplicate `Host`, absolute form targets and `..` paths, `Connection: close` on every reply, and a connection cap (16).
- Limits: one request per connection, `Content-Length` bodies only, no TLS (loopback by default; LAN traffic is plain HTTP, see SECURITY.md), no HTTP/2.

## 2. Draw behaviour used by the renderer

- Text scrolls on the device only when `scroll_rate` is set and `width` is set smaller than the text; the label uses LVGL circular scrolling (`repo/applications/services/canvas/canvas_widgets.c`, `canvas_text_update`). The renderer decides with `FontMetrics`, ASCII advance widths taken from the OFL TTF files in `repo/assets/shared/fonts/ttf` at the sizes in `convert_all.sh` (16 px for the busy fonts, 6 for tiny, 11 for LanaPixel).
- Vertical placement uses `mid_left` with the wanted centre line (y 8 for one line, 3 and 11 for title and text). INFERRED: the line box is ascent plus descent of the converted font (for example 11 px for the 7 px fonts), so glyphs may sit one pixel off; verify on hardware.
- Draws of the same application name merge elements, so the presenter deletes element ids that the next message does not use (DELETE with `element_ids`) instead of clearing first (no flicker).
- Element `timeout` is the safety net: the bar removes the message even if the app dies. Sticky messages use a 60 s lease renewed at 30 s, as the vendor library's on call loop does (30 s timeout, redraw every 10 s, `OnCallDisplayLoop.kt`).
- During a BUSY or CUSTOM timer session every draw is refused with 409 (spec 06, `oas/assets.yaml`). 409 is also the answer for "another app has higher priority"; the presenter reads `GET /api/busy/snapshot` (cached 2 s) or the app's stream hint to tell the two apart.
- Stock sounds: `stock_path` keeps only the file name and resolves it in the shared sound folder; the presenter sends `shared/<name>.snd`. INFERRED that the extension is required; the simulator accepts it.
- The draw API cannot read back the current canvas of another application, so "restore the previous canvas" is implemented as: lower priority or sticky messages in our own queue come back after a higher one ends, and `EndBehavior.Restore` calls back into the app to redraw its own status.
- The vendor app draws the on call status at priority 70 with app id `busy_lib_on_call`. Our default presence priority is 80 (queue priority) and device draw priority 60 for all our messages.

## 3. Microphone in use (all apps)

Approach: the Windows privacy consent store, `HKCU\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone`. Each app that used the microphone has a subkey (package family name for Store apps; under `NonPackaged` the executable path with `#` for `\`) with `LastUsedTimeStart` and `LastUsedTimeStop` (FILETIME QWORDs). Start set and stop zero means in use now. Read only, per user, no admin, no consent prompt.

- Sources: busylib-kmp `JvmMicrophoneUsageDetector.kt` (MIT, same keys and rule; reimplemented, not copied), Velociraptor artifact `Windows.Registry.CapabilityAccessManager` (key layout, `#` encoding, FILETIME values: https://docs.velociraptor.app/exchange/artifacts/pages/windows.registry.capabilityaccessmanager), WindowsForum article on reading last microphone use (registry still current in September 2026: https://windowsforum.com/windows-news.4/windows-11-check-last-recorded-camera-and-microphone-use.442164/).
- Reliability: high for "some app has the microphone open". It is the same data that drives the microphone icon in the Windows taskbar.
- Limits: it says nothing about mute (most meeting apps keep the device open while muted); apps that always listen (voice assistants, some audio tools, OBS) look like calls, hence `ignored_microphone_apps`. A crashed app can leave `LastUsedTimeStop` at zero (the Teams2HA project reports such phantom states); non packaged holders whose process is not running are therefore ignored. Packaged apps cannot be matched to a process generically and are trusted.

## 4. Microsoft Teams

Verdict: no supported local, account free API exists any more. The detector combines process, microphone and the client's own logs. Reliability: medium for "in a call" (microphone plus log marker), low to medium for meeting and presenting (undocumented log text).

What was checked:

| Option | Status (December 2026) | Needs | Used |
|---|---|---|---|
| Third party app API (local WebSocket, pairing in Settings, Privacy) | Retired. Message center MC1266901: "Retirement of legacy third party meeting and call control APIs", retirement date June 30 2026; the Privacy setting is removed and external mute, camera, reactions and leave controls stop working. Stream Deck integrations lost state feedback | was: user pairing per device | No |
| Microsoft Graph `GET /me/presence` | Works, documented | Entra ID app registration, delegated `Presence.Read` (work or school account only, personal accounts not supported), user sign in and possibly tenant admin consent, cloud calls | No (cloud, off by policy). Could be an optional, off by default module later |
| New Teams log files | Undocumented but used by several community tools in 2026 | nothing (files in the user's profile) | Yes |
| Microphone consent store | see section 3 | nothing | Yes |

Log details implemented (`TeamsPresenceSource`):
- Folder `%LOCALAPPDATA%\Packages\MSTeams_8wekyb3d8bbwe\LocalCache\Microsoft\MSTeams\Logs` (overridable in settings). Main logs `MSTeams_yyyy-MM-dd_HH-mm-ss.NN.log`, rotating at about 2 MB; media logs `MSTeamsNM_SlimCore_*.log`.
- Availability: the taskbar badge line `... overlay description:No items, status Busy` (also `overlay: 2 items, status ...`), fallback `availability: <Value>` in `BroadcastGlobalState` and similar lines. Values mapped: `InACall`, `InAConferenceCall`, `OnThePhone`, "In a call" to InCall; `InAMeeting`, "In a meeting" to InMeeting; `Presenting`; everything else (Available, Busy, Do not disturb, Away, Be right back, Offline) to Idle with the value kept in `Detail`.
- Call markers in the SlimCore log: `WindowContentProtectionProvider: SetWindowContentProtection` (call started) and `WindowContentProtectionProvider: UnregisterCall` (call ended).
- On first read the last 512 KB of the newest file are scanned; afterwards only new bytes. Lines are matched by original regular expressions written for this project.
- Sources: tetsuo13/TeamsStatusPub availability handler notes (log path, file names, `BroadcastGlobalState` availability field, 2 MB rotation: https://github.com/tetsuo13/TeamsStatusPub/blob/main/src/TeamsStatusPub.Core/Services/AvailabilityHandlers/README.md); Home Assistant community post of April 2026 using `SetTaskbarIconOverlay ... status Busy` (https://community.home-assistant.io/t/setup-a-microsoft-teams-status-light-from-your-virtual-desktop-without-graphapi-app-registration-or-admin-rights/1006237); uncannyowly/pyTeamsStatus (taskbar status line, availability block, SlimCore call markers: https://github.com/uncannyowly/pyTeamsStatus); Teams2HA fork announcement of July 2026, which also moved to logs, the camera consent store and UI Automation after the API retirement (https://community.home-assistant.io/t/teams2ha-microsoft-teams-ha-bridge/1017233); MC1266901 (https://mc.merill.net/message/MC1266901, https://windowsforum.com/windows-news.4/teams-stream-deck-controls-end-after-june-30-api-retirement.442758/); Graph presence permissions (https://learn.microsoft.com/en-us/graph/api/presence-get?view=graph-rest-1.0).
- Limits: log text can change in any Teams update without notice; classic Teams (`%APPDATA%\Microsoft\Teams\logs.txt`) is not read because it is retired; mute is not detected (Teams2HA uses UI Automation for that, not implemented here); several signed in accounts can make availability lines ambiguous; the availability value describes the signed in user's presence, so "Busy" from a calendar block is not treated as a call.
- User set up: none. Optional: set `teams_log_folder` if Teams is installed in a non standard place, or turn `teams_read_logs` off to use only process and microphone.

## 5. Zoom

Verdict: Zoom publishes no local status API for third party desktop apps. Detection uses window, process and microphone signals. Reliability: medium for meetings with audio (microphone held by `Zoom.exe`), medium for "meeting window open", low to medium for presenting.

| Option | Status | Needs | Used |
|---|---|---|---|
| Local REST or status file in the client | Does not exist; feature request from 2023 without staff answer (https://devforum.zoom.us/t/zoom-client-local-api/86616); staff in 2024 point to cloud APIs, webhooks and SDKs only (https://devforum.zoom.us/t/query-local-zoom-for-upcomming-meeting/117529) | | No |
| Zoom Plugin SDK (IPC to Zoom Workplace, announced August 2026) | Available, maturing | Marketplace app with OAuth token scope `plugin_sdk:read:connection_meta`, app and client signed in to the same Zoom account, SDK download from the developer portal (https://developers.zoom.us/docs/plugin-sdk/, https://developers.zoom.us/docs/plugin-sdk/windows/start-join-mtg-webinar/authentication/, https://developers.zoom.us/blog/new-sdks-expand-possibilities-for-direct-integration-with-zoom-workplace/) | No (needs a Zoom developer account, cloud OAuth and a vendor SDK binary) |
| Zoom Device SDK | Certification and allow listing for hardware partners | partner program | No |
| Meeting window class or title | Community practice: classes `ZPContentViewWndClass` and `ZPControlPanelClass` for the meeting window and control bar (https://github.com/oldjohngalt/ZoomStatus); newer clients use `ConfMultiTabContentWndClass` (INFERRED, also accepted); titles "Zoom Meeting" and "Zoom Webinar" | nothing | Yes |
| `CptHost.exe` | Zoom's screen capture host, runs while sharing (community knowledge, INFERRED) | nothing | Yes, for Presenting |
| Microphone consent store | section 3 | nothing | Yes |

Limits: window classes and titles are undocumented and localised titles may differ; a docked share toolbar can replace the meeting window while sharing (the microphone and `CptHost` signals still apply); hidden windows are skipped; mute is not detected (UI Automation could read the Mute or Unmute button, not implemented). User set up: none.

## 6. Cisco Webex

Verdict: no documented local API in the Webex App for meeting or mute state; Cisco's own answers point to RoomOS xAPI (room devices only). The cloud `GET /v1/people/me` status (`call`, `meeting`, `DoNotDisturb`) needs an OAuth token or bot token and is not used. Detection uses processes Cisco documents plus the microphone store. Reliability: medium for calls with audio, low to medium for meetings (helper process lifetimes are not documented), low for presenting.

- Executables from Cisco's help article (https://help.webex.com/en-us/article/dluqwo/Executable-files-used-by-Webex-App-on-Windows): `CiscoCollabHost.exe` (main host, several instances for UI, media, calling), `CiscoWebExStart.exe` and `webexhost.exe` ("joins meetings on the Webex Meeting platform"), `washost.exe` (content sharing). `atmgr.exe` is the meeting manager of the classic Webex Meetings desktop app (community knowledge, INFERRED).
- Mapping: meeting helper running gives InMeeting; microphone held by a Webex executable gives InCall; `washost` with a meeting or microphone gives Presenting.
- Sources: Cisco community thread without a local API answer (https://community.cisco.com/t5/webex-for-developers/sync-mute-button-status-on-microphone-device/m-p/4732281); Cisco developer blog Webex and Hue project that polls the cloud people API (https://blogs.cisco.com/developer/webexphilipshue01).
- Limits: if the meeting helpers stay resident after a meeting, InMeeting may linger until they exit; Webex calling inside `CiscoCollabHost` is only visible through the microphone. User set up: none.

## 7. Presence coordination

- Merge: highest of Presenting > InCall > Muted > InMeeting; app sources win over the bare microphone source at equal rank, so the status says which app.
- Debounce 3 s before showing, 8 s hysteresis before clearing (both configurable) to ride over microphone blips and short gaps.
- The coordinator never fights the timer: its status goes through the presenter, which holds it during a timer session; timer actions only undo what they did (a session the user started is never stopped or resumed by a rule).

## 8. Webhook details

- GitHub signs payloads with `X-Hub-Signature-256` when a secret is configured. Not verified: the endpoint is local or token protected, and verifying would need the GitHub secret stored too. GitHub cannot reach a loopback address directly; users relay with a tunnel or a self hosted runner, which is their choice.
- Payload shapes were written from the public documentation of each tool as remembered and checked against the field names used in the adapter tests; real payloads carry many more fields, which are ignored.
- Home Assistant `notify.rest` sends `message` and `title` by default; `data` is passed through as configured.

## 9. Other assumptions

- `BarNotification.priority` orders the queue only; every draw uses one device priority so that our own redraws are never refused for being lower than our previous drawing (the bar only accepts equal or higher priority from the same application).
- Image input: PNG only (no JPEG decoder in the BCL), up to 1024 x 1024 and about 70 KB of base64 in the default body limit.
- `TimerPolicy.Drop` keeps sticky messages because they represent ongoing state (on call, alert firing).
- On non Windows systems `PresenceEnvironment.Default()` reports `Supported = false` and every source reports Unknown with an explanatory error.
