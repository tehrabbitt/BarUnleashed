# BarUnleashed.Automation: security model

The automation module opens a TCP port so that scripts and home automation can put messages on the BUSY Bar. This page states what that exposes and why the defaults are what they are.

## Assets

- The bar's display, speaker and LED (a nuisance or social engineering surface: "Fire drill, leave now").
- The BUSY timer, if timer endpoints are enabled.
- Information about the user: whether a bar is connected, timer state, the current presence state (in a call, in a meeting, which app holds the microphone).
- The API token.

The module never exposes the bar's own HTTP API, its files, Wi-Fi settings, firmware update or tokens. Requests can only queue, list and dismiss notifications, read status, and (opt in) start, pause, resume or stop the timer.

## Defaults

| Setting | Default | Effect |
|---|---|---|
| `server.enabled` | false | Nothing listens until the user turns the API on |
| `server.allow_lan` | false | Binds 127.0.0.1 and ::1 only |
| `server.require_token_on_loopback` | false | Local scripts work without a token |
| `server.allowed_origins` | empty | No web page can call the API |
| `server.enable_timer_endpoints` | false | `/v1/timer/*` answers 404 |
| `presence.enabled` | false | No registry, process, window or log reading until turned on |

## Who can do what

### A process on the same PC (same or other user)

Loopback is reachable by every local process, including other users' processes on a shared machine. Without `require_token_on_loopback` any local process can show, list and dismiss notifications and read `/v1/status` (which includes presence). This matches the trust model of the bar itself (USB access is unauthenticated) and of most local developer tools. A process running as the user can in any case read the settings file and decrypt the DPAPI protected token, so a token does not protect against malware running as the same user; it does protect against other local users and sandboxed processes. Turn on `require_token_on_loopback` on shared machines.

### A LAN peer

- LAN access off (default): the socket is bound to loopback only; remote packets never reach it. Even if it were reachable, requests from non loopback addresses are refused with 403 before any routing.
- LAN access on, without the token: every request, including `GET /` and requests from loopback, needs `Authorization: Bearer <token>`. Wrong or missing tokens get 401; if no token is configured every request gets 503. The token is 32 random bytes (256 bits) from `RandomNumberGenerator`; comparison hashes both values with SHA-256 and compares with `CryptographicOperations.FixedTimeEquals`, so neither content nor length leaks through timing. A global rate limit (120 requests per minute by default) bounds guessing and flooding.
- LAN access on, with the token: the peer can do everything listed under Assets. Traffic is plain HTTP, so anyone who can sniff the LAN can read the token and the messages. Use LAN access only on trusted networks; for remote use put a TLS reverse proxy or VPN in front and keep the module on loopback.
- Windows asks once to allow the app through Windows Defender Firewall when LAN access is turned on; declining keeps it loopback only in practice.

### A web page in the user's browser

A malicious page can make the browser send requests to `http://127.0.0.1:8737`. Three independent checks stop it:

1. **CORS and Origin.** Browsers attach `Origin` to cross origin `POST`, `DELETE` and `fetch` requests. Any request with an `Origin` that is not in `allowed_origins` (empty by default) gets 403 before it reaches a handler, so even "simple" requests that skip the CORS preflight (for example a form post with `text/plain`) do nothing. Preflight `OPTIONS` requests are refused the same way. No `Access-Control-Allow-*` header is ever sent unless the origin was allow listed. Requests marked `Sec-Fetch-Site: cross-site` without an `Origin` (navigations, image loads) are refused too.
2. **JSON only.** Every body must be `application/json`. HTML forms cannot send that content type, and browsers can only send it cross origin after a CORS preflight, which fails.
3. **Host header (DNS rebinding).** A page on `attacker.example` can re-point its own DNS name to 127.0.0.1 so that the browser treats the API as same origin, which would bypass CORS. The browser still sends `Host: attacker.example`, so the server accepts only loopback names (`localhost`, `127.0.0.1`, `[::1]`) in loopback mode, and additionally IP literals, this computer's name and user listed names in LAN mode. A rebound request gets 403.

The help page is served with `Content-Security-Policy: default-src 'none'`, `X-Frame-Options: DENY` and contains no user data. Every reply has `Cache-Control: no-store`, `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer` and `Cross-Origin-Resource-Policy: same-origin`.

## Input handling

- Request line 2 KB, headers 8 KB and 50 fields, body 128 KB (configurable 4 KB to 1 MB), 5 s to send headers, 10 s for the body, 16 concurrent connections, one request per connection.
- `Transfer-Encoding` is refused (no chunked parsing), duplicate `Host`, `Content-Length`, `Authorization`, `Origin` and `Content-Type` headers are refused (request smuggling), absolute form targets and paths with `..`, backslashes or control characters are refused.
- JSON depth is capped at 32. Notification fields are length limited and validated; text is folded to printable ASCII before it reaches the bar; ids, sound names and adapter names are restricted to safe character sets, so nothing a client sends becomes a path on the bar except our own hashed file names (`icon_<sha256>.png` under our application folder).
- Images: PNG only, at most 1024 x 1024 pixels and 8 MB inflated, non interlaced; decoded by a small reader with bounds checks, then scaled and re-encoded before upload.
- Webhook templates cannot see `Authorization`, `Cookie` or `Proxy-Authorization` headers.
- Notification rate limit (30 per minute) and queue cap (50) bound what a flood can do to the bar.

## Presence privacy

Presence detection reads, for the current user only: microphone consent store keys, the process list, visible window titles and classes, and the Teams log folder. Nothing is stored or sent anywhere; the result (state, source, a short detail such as "Microphone in use by Zoom.exe") is shown on the bar and in `/v1/status`. Anyone who can call the API can therefore learn whether the user is in a call; this is another reason to keep the API on loopback or behind the token. No Microsoft Graph, Zoom or Webex cloud API is called.

## Not covered

- TLS for LAN access.
- Per client tokens or scopes (one token for everything).
- GitHub webhook signature verification (see NOTES.md).
