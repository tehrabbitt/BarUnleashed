# BarUnleashed.Automation

Local automation for BarUnleashed, the unofficial Windows companion for the BUSY Bar: a notification queue and renderer, a local webhook HTTP API, and call and meeting presence detection (Microsoft Teams, Zoom, Cisco Webex and the Windows microphone in use signal). Class library, `net10.0`, references only `BarUnleashed.Core`. GPL-3.0-or-later.

Unofficial. Not affiliated with, endorsed by, or supported by Flipper Devices or BUSY App. Microsoft Teams, Zoom and Webex are trademarks of their owners and are named here only to describe compatibility.

No telemetry, no cloud calls: the only outbound traffic is to the bar through `IBusyBarClient`. Security model: [SECURITY.md](SECURITY.md). Research, assumptions and limits: [NOTES.md](NOTES.md).

## Namespaces

| Namespace | Contents |
|---|---|
| `BarUnleashed.Automation` | `AutomationHost`, `AutomationHostOptions`, `AutomationHealth`, `AutomationSettings` (+ `ServerSettings`, `NotificationSettings`, `PresenceSettings`), `IClock`, `SystemClock` |
| `BarUnleashed.Automation.Notifications` | `BarNotification`, `NotificationStyle`, `NotificationPresenter`, `PresenterOptions`, `EnqueueResult`, `NotificationInfo`, `PresenterStatus`, `TimerSessionPolicy`, `EndBehavior`, `NotificationRenderer`, `RenderOptions`, `RenderPlan`, `PixelGlyphs`, `StockAnimations`, `BarColor`, `AsciiText`, `FontMetrics`, `PngDecoder`, `ImageScaler`, `ITimerSessionProbe`, `SnapshotTimerSessionProbe` |
| `BarUnleashed.Automation.Server` | `NotificationApiServer`, `NotificationApiServerOptions`, `HttpLimits`, `ApiSecurity` (token generation and comparison, Host check), API DTOs (`ApiStatus`, `ApiError`, ...) |
| `BarUnleashed.Automation.Hooks` | `WebhookMapper`, `WebhookAdapterDefinition`, `WebhookRule`, `NotificationTemplate`, `BuiltInWebhookAdapters`, `JsonTemplate`, `TemplateContext` |
| `BarUnleashed.Automation.Presence` | `IPresenceSource`, `PresenceState`, `PresenceReading`, `PollingPresenceSource`, `MicrophoneInUseSource`, `MicrophoneConsentStore`, `TeamsPresenceSource`, `ZoomPresenceSource`, `WebexPresenceSource`, `PresenceCoordinator`, `PresenceRule`, `PresenceSnapshot`, seams `IRegistryReader`, `IProcessLister`, `IWindowLister`, `ILogFileReader`, `PresenceEnvironment` |
| `BarUnleashed.Automation.TimerControl` | `IAutomationTimer`, `BarTimerControl`, `TimerAction`, `TimerStartOptions`, `TimerState` |

## Wiring into the app

The app creates one `AutomationHost` for its lifetime. The host follows whichever bar is connected through the client provider and keeps its queue across disconnects.

```csharp
using BarUnleashed.Automation;
using BarUnleashed.Automation.Server;

// 1. API token: generate once, keep it encrypted with Core's ISecretProtector (DPAPI), never in plain text.
string? apiToken = LoadProtected("automation.api_token");             // app helper over ISecretProtector
if (apiToken is null) { apiToken = ApiSecurity.GenerateToken(); SaveProtected("automation.api_token", apiToken); }

// 2. Settings: the app keeps the JSON in its settings file (for example Preferences.Extra["automation"]).
var settings = store.Current.Preferences.Extra.TryGetValue("automation", out var json)
    ? AutomationSettings.FromJson(json) : new AutomationSettings();

// 3. Host
var automation = new AutomationHost(
    clientProvider: () => currentClient,                              // IBusyBarClient? of the connected bar, null when none
    tokenProvider: () => apiToken,
    new AutomationHostOptions
    {
        AppVersion = appVersion,
        DeviceInfo = () => currentDevice is null ? null : new ApiDevice(currentDevice.Name, currentDevice.Endpoint?.Host),
        Timer = null,                                                 // or an IAutomationTimer over the app's own TimerService
        RestoreAsync = null,                                          // set with EndBehavior.Restore to redraw the app's own status
    });
await automation.StartAsync(settings);

// 4. Timer state from the Link state stream, so the presenter does not poll GET /api/busy/snapshot
stream.ChangeReceived += (_, change) =>
{
    if (change is TimerChanged) automation.SetTimerSessionHint(ParseSnapshot(stream.Current.TimerJson)?.Snapshot.IsActive);
};
// on disconnect: automation.SetTimerSessionHint(null);

// 5. Settings page
automation.StateChanged += (_, _) => ui.Post(() => vm.Health = automation.GetHealth());
await automation.ApplySettingsAsync(editedSettings);                  // restarts only the parts that changed
store.Current.Preferences.Extra["automation"] = editedSettings.ToJson();

// 6. The app can queue notifications itself (for example "Timer finished")
automation.Presenter.Enqueue(new BarNotification { Title = "Timer", Text = "Done", Icon = "clock", Duration = 6 });

// 7. Exit
await automation.DisposeAsync();
```

`AutomationHealth` (for the Advanced settings page): `Running`, `ServerRunning`, `ServerPort`, `ServerUrl`, `ServerRequests`, `Presenter` (`Connected`, `ActiveId`, `HeldByTimer`, `HeldByPriority`, `QueueLength`, `LastError`), `Presence` (`PresenceSnapshot`: raw and effective reading, active rule, every source's reading and error) and `RecentErrors` (last 20). `automation.Presenter.GetQueue()` lists queued and showing messages.

Notes for the app:
- Drawing uses application name `barunleashed` at device priority 60 (settings). The bar replaces a drawing of another application name only at strictly higher priority, so if the app draws its own status with `StatusImagePublisher` at priority P, keep `NotificationSettings.DrawPriority` above P.
- Changing notification settings recreates the presenter, which empties its queue.
- LAN binding makes Windows Defender Firewall ask the user once. Loopback does not.
- The single file exe stays small: the server is a TcpListener based HTTP/1.1 implementation; the library needs no ASP.NET Core framework reference (see NOTES.md).

## Notifications

`BarNotification` (JSON is snake_case):

| Field | Meaning |
|---|---|
| `id` | Optional key: same id replaces, `DELETE /v1/notify/{id}` dismisses. `^[A-Za-z0-9._:-]{1,64}$` |
| `title`, `text` | Up to 64 and 256 characters. Folded to printable ASCII (the bar's fonts are ASCII only) |
| `icon` | Built-in 12 x 12 glyph: `bell`, `info`, `warning`, `error`, `check`, `cross`, `mail`, `chat`, `phone`, `mic`, `calendar`, `gear`, `code`, `heart`, `star`, `clock`, `power`, `home`, `arrow_up`, `arrow_down`, `rabbit` |
| `image` | PNG as base64 or data URI (8 bit RGB, RGBA, grey or palette, up to 1024 px, about 70 KB), scaled to 16 x 16 next to text or 72 x 16 alone, uploaded once per device |
| `animation` | Stock 72 x 16 banner on the bar, drawn behind any text: `on_call`, `meeting`, `on_air`, `dnd`, `keep_out`, `lunch`, `back_soon`, `booked`, `chill_time`, `coding`, `flow`, `low_social_battery` |
| `color`, `title_color`, `icon_color`, `background` | `#RRGGBB`, `#RRGGBBAA` or a name (`red`, `green`, `orange`, ...). Background defaults to black; `transparent` draws over the current screen |
| `style` | `auto` (scroll only when wider than the area), `static` (clip), `scroll` |
| `font` | Device font name; default `bold` for one line, `small` + `normal` for title and text |
| `duration` | Seconds on screen, default 8; `0` keeps it until dismissed or replaced |
| `priority` | 0..100, default 50. Queue order: priority, then timed before sticky, then arrival |
| `ttl` | Longest wait in the queue in seconds (default 10 minutes) |
| `sound` | Stock sound name such as `calendar_event_starts` or `volume_change`, or `none` |
| `led` | Blink the status LED once in this colour |
| `back_text` | Text for the 160 x 80 back display |

`NotificationPresenter(Func<IBusyBarClient?>, PresenterOptions?, IClock?, ITimerSessionProbe?)`: `Enqueue`, `Dismiss`, `Clear`, `Contains`, `GetQueue`, `GetStatus`, `SetTimerSessionHint`, `Start`, `StopAsync`, `TickAsync` (one scheduling step, used by tests), event `Changed`. Behaviour:
- Elements carry a device side timeout (message length plus 2 s, or a 60 s lease that is renewed at half time for long and sticky messages), so the bar cleans up by itself if the app is closed or crashes.
- During a BUSY or CUSTOM timer session the bar refuses every draw. `TimerSessionPolicy.Hold` (default) keeps messages queued and starts their duration when they are actually shown; `Drop` discards timed messages and keeps sticky ones (like ON CALL).
- When the queue empties the presenter deletes its drawing (`EndBehavior.Clear`) or also calls `RestoreAsync` (`EndBehavior.Restore`). The draw API cannot read back another app's canvas, so "restore" means the app redraws its own status.
- Rate limits: 30 accepted notifications per minute, queue of 50, at most one draw per 400 ms. A 409 from another app at higher priority is retried every 5 s and shown as `HeldByPriority`; a 400 drops the message with `LastError`.

## Local webhook API

Default: `http://127.0.0.1:8737`, loopback only, token optional on loopback. Endpoints:

| Method and path | Purpose |
|---|---|
| `POST /v1/notify` | Queue a `BarNotification`. 202 `{"id","status":"queued"|"replaced"}`, 422 with `details`, 429, 503 queue full |
| `DELETE /v1/notify/{id}` | Dismiss. 200 or 404 |
| `GET /v1/queue` | `{"queue":[...],"presenter":{...}}` |
| `POST /v1/clear` | `{"count":n}` |
| `GET /v1/status` | App, version, connected, device, timer, presenter, presence |
| `POST /v1/timer/start|pause|resume|stop` | Only when `server.enable_timer_endpoints` is on. Start takes optional `{"minutes":25}` or `{"profile":"custom"}` |
| `POST /v1/hooks/{name}` | Third party webhook payloads (below) |
| `GET /v1/openapi.json` | OpenAPI 3.1 description |
| `GET /` | Human readable help page |

All bodies are JSON (`Content-Type: application/json`), 128 KB at most by default. With LAN access on, every request needs `Authorization: Bearer <token>`.

### Examples

curl:

```sh
curl -X POST http://127.0.0.1:8737/v1/notify -H "Content-Type: application/json" \
  -d '{"id":"build","title":"CI","text":"All tests passed","icon":"check","duration":10}'
curl -X DELETE http://127.0.0.1:8737/v1/notify/build
# with a token (LAN or "require token on loopback"):
curl -X POST http://192.168.1.20:8737/v1/notify -H "Authorization: Bearer $BAR_TOKEN" \
  -H "Content-Type: application/json" -d '{"text":"Hello from the NAS"}'
```

PowerShell:

```powershell
$body = @{ title = "Build"; text = "Deployed to staging"; icon = "check"; duration = 10 } | ConvertTo-Json
Invoke-RestMethod -Method Post -Uri http://127.0.0.1:8737/v1/notify -ContentType "application/json" -Body $body
# with a token
$h = @{ Authorization = "Bearer $env:BAR_TOKEN" }
Invoke-RestMethod -Method Get -Uri http://127.0.0.1:8737/v1/status -Headers $h
```

Python (standard library only):

```python
import json, os, urllib.request

def notify(text, **fields):
    data = json.dumps({"text": text, **fields}).encode()
    req = urllib.request.Request("http://127.0.0.1:8737/v1/notify", data=data, method="POST",
                                 headers={"Content-Type": "application/json"})
    if os.environ.get("BAR_TOKEN"):
        req.add_header("Authorization", "Bearer " + os.environ["BAR_TOKEN"])
    with urllib.request.urlopen(req, timeout=5) as r:
        return json.load(r)

notify("Backup finished", title="NAS", icon="check", duration=15)
```

Home Assistant (`configuration.yaml`; Home Assistant runs on another machine, so turn on LAN access and use the token; keep it in `secrets.yaml`):

```yaml
rest_command:
  busy_bar_notify:
    url: "http://192.168.1.20:8737/v1/hooks/homeassistant"
    method: POST
    content_type: "application/json"
    headers:
      Authorization: !secret busy_bar_token      # "Bearer <token>"
    payload: '{"title": "{{ title }}", "message": "{{ message }}", "data": {"icon": "{{ icon | default(''home'') }}", "id": "{{ id | default('''') }}"}}'

# usage in an automation:
#   action: rest_command.busy_bar_notify
#   data: { title: "Door", message: "Front door opened", icon: "warning", id: "door" }
# clear it later with message "clear_notification" and the same id.
```

### Webhook adapters

`POST /v1/hooks/{name}` maps a payload with a data driven adapter:

| Name | Source | Behaviour |
|---|---|---|
| `text` | `{"text": ...}` plus optional `title`, `icon`, `color`, `priority`, `duration`, `id`, `sound`, `led` | direct |
| `github` | GitHub webhooks (content type `application/json`) | push, pull request opened/merged/closed, workflow run completed (failure red at priority 70, success green, id `gh-run-<id>` so the final state replaces); other actions skipped |
| `homeassistant` | `notify.rest` or `rest_command`: `message`, `title`, `data.{icon,color,priority,duration,id,sound,led}` | `message: clear_notification` with `data.id` dismisses |
| `uptimekuma` | Uptime Kuma "Webhook" notification | down: sticky red at priority 80, id `kuma-<monitor>`; up replaces it for 15 s |
| `grafana` | Grafana alerting webhook contact point | firing: sticky (critical red, priority 85); resolved replaces it for 15 s |
| `alertmanager` | Prometheus Alertmanager `webhook_configs` | same as Grafana |
| anything else | fallback template | reads `title`/`name`/`subject` and `text`/`message`/`msg`/`body`/`summary`/`description` |

Custom adapters live in the settings file under `adapters` (same shape as the built-ins, a name equal to a built-in replaces it):

```json
{ "name": "printer",
  "template": { "title": "3D printer", "text": "{{job.file}} {{job.state|lower}}", "icon": "gear", "duration": "20" },
  "rules": [ { "when": { "job.state": "FAILED|ERROR" }, "set": { "icon": "error", "priority": "90", "led": "red" } },
             { "when": { "job.state": "PRINTING" }, "skip": true } ] }
```

Placeholders: `{{a.b[0].c}}`, negative indexes, `{{a||b||'literal'}}` fallbacks, `{{$headers.x-github-event}}` (Authorization and Cookie are never visible), `{{$hook}}`, filters `upper`, `lower`, `short`, `first_line`, `count`, `refname`, `truncate:n`, `default:text`. Rule `when` values: exact text (case insensitive), `a|b`, `*` present, `!` absent. A rule can `set` fields, `skip`, or `dismiss` the produced id; `final: false` lets later rules add more.

## Presence

Sources (all poll every 2 s, Windows only, no admin rights, no cloud):

| Source | Signals | States |
|---|---|---|
| `MicrophoneInUseSource` | `HKCU\...\CapabilityAccessManager\ConsentStore\microphone` (packaged and NonPackaged), holders whose process is not running are ignored, plus a user ignore list | InCall, Idle |
| `TeamsPresenceSource` | `ms-teams` process, Teams in the microphone store, new Teams log files (availability and call markers) | InCall, InMeeting, Presenting, Idle |
| `ZoomPresenceSource` | `Zoom` process, meeting window class or title, `CptHost` (screen share), Zoom in the microphone store | Presenting, InCall, InMeeting, Idle |
| `WebexPresenceSource` | `CiscoCollabHost`, `webexhost`/`CiscoWebExStart`/`atmgr` (meeting), `washost` (sharing), microphone store | Presenting, InCall, InMeeting, Idle |

`PresenceCoordinator` merges the sources (most specific busy state wins, app sources before the bare microphone), waits 3 s before showing and 8 s before clearing, and shows a sticky notification with id `presence` from the best matching `PresenceRule` (exact state and source first, then `Any`). Defaults: Presenting shows "PRESENTING", any call or meeting shows "ON CALL" in red at priority 80. Rules may use a stock animation (`on_call`, `meeting`, `on_air`), and optional timer actions: `OnStart` Start (only if no session is running) or Pause (only if one is running), `OnEnd` Stop or Resume, which only undo what the rule itself did. `Muted` is in the model for sources that know it; none of the local sources can detect mute today (see NOTES.md).

## Settings (`AutomationSettings`, version 1)

```json
{
  "version": 1,
  "server": { "enabled": false, "port": 8737, "allow_lan": false, "require_token_on_loopback": false,
              "allowed_hosts": [], "allowed_origins": [], "max_body_kb": 128, "requests_per_minute": 120,
              "enable_timer_endpoints": false },
  "notifications": { "application_name": "barunleashed", "draw_priority": 60, "default_duration_seconds": 8,
                     "max_queue_length": 50, "max_per_minute": 30, "max_queue_age_minutes": 10,
                     "timer_policy": "Hold", "end_behavior": "Clear", "play_sounds": true, "scroll_rate": 1200 },
  "presence": { "enabled": false, "microphone": true, "teams": true, "teams_read_logs": true, "teams_log_folder": null,
                "zoom": true, "webex": true, "poll_seconds": 2, "on_delay_seconds": 3, "off_delay_seconds": 8,
                "ignored_microphone_apps": [], "rules": [ ... ] },
  "adapters": [],
  "fallback_template": null
}
```

`AutomationSettings.FromJson` normalises (clamps ports, sizes, priorities; restores default rules) and `ToJson` writes it back.

## Tests

`dotnet test tests/BarUnleashed.Automation.Tests` (xunit, runs on Linux): presenter with a fake client and the in-process simulator, renderer and PNG reader, server security checks and every endpoint (in memory and over real sockets), each webhook adapter with sample payloads, presence sources with fake registry, process, window and log seams, coordinator debounce and rules, host wiring.
