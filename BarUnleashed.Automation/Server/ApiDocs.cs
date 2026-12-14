// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using BarUnleashed.Automation.Hooks;
using BarUnleashed.Automation.Notifications;

namespace BarUnleashed.Automation.Server;

internal static class ApiDocs
{
    public static string OpenApiJson(NotificationApiServerOptions o)
    {
        var glyphs = string.Join(", ", PixelGlyphs.Names.Select(n => $"\"{n}\""));
        var anims = string.Join(", ", StockAnimations.Names.Select(n => $"\"{n}\""));
        var adapters = string.Join(", ", BuiltInWebhookAdapters.All.Select(a => $"\"{a.Name}\""));
        return $$"""
        {
          "openapi": "3.1.0",
          "info": {
            "title": "BarUnleashed local notification API",
            "version": "{{o.AppVersion}}",
            "description": "Unofficial. Not affiliated with, endorsed by, or supported by Flipper Devices or BUSY App. Shows notifications on a BUSY Bar connected to this PC.",
            "license": { "name": "GPL-3.0-or-later", "identifier": "GPL-3.0-or-later" }
          },
          "servers": [ { "url": "http://127.0.0.1:{{o.Port}}" } ],
          "security": [ { "bearer": [] } ],
          "components": {
            "securitySchemes": { "bearer": { "type": "http", "scheme": "bearer", "description": "Required when LAN access or 'require token on loopback' is on." } },
            "schemas": {
              "Notification": {
                "type": "object",
                "properties": {
                  "id": { "type": "string", "pattern": "^[A-Za-z0-9._:-]{1,64}$", "description": "Same id replaces; DELETE /v1/notify/{id} dismisses." },
                  "title": { "type": "string", "maxLength": 64 },
                  "text": { "type": "string", "maxLength": 256 },
                  "icon": { "type": "string", "enum": [ {{glyphs}} ] },
                  "image": { "type": "string", "description": "PNG as base64 or data URI, scaled to fit." },
                  "animation": { "type": "string", "enum": [ {{anims}} ] },
                  "color": { "type": "string", "description": "#RRGGBB, #RRGGBBAA or a colour name." },
                  "title_color": { "type": "string" },
                  "icon_color": { "type": "string" },
                  "background": { "type": "string", "description": "Default black. 'transparent' draws over the current screen." },
                  "style": { "type": "string", "enum": [ "auto", "static", "scroll" ] },
                  "font": { "type": "string", "enum": [ "tiny", "small", "normal", "condensed", "bold", "large", "extra_large", "global", "superscript" ] },
                  "duration": { "type": "integer", "minimum": 0, "description": "Seconds on screen; 0 keeps it until dismissed." },
                  "priority": { "type": "integer", "minimum": 0, "maximum": 100, "default": 50 },
                  "ttl": { "type": "integer", "minimum": 1, "description": "Longest wait in the queue, seconds." },
                  "sound": { "type": "string", "description": "Stock sound name on the bar, or 'none'." },
                  "led": { "type": "string", "description": "Blink the status LED once in this colour." },
                  "back_text": { "type": "string", "maxLength": 256, "description": "Text for the back display." }
                }
              },
              "Error": { "type": "object", "properties": { "error": { "type": "string" }, "details": { "type": "array", "items": { "type": "string" } } } }
            }
          },
          "paths": {
            "/v1/notify": {
              "post": {
                "summary": "Queue a notification",
                "requestBody": { "required": true, "content": { "application/json": { "schema": { "$ref": "#/components/schemas/Notification" } } } },
                "responses": { "202": { "description": "Queued or replaced" }, "401": { "description": "Token missing or wrong" }, "422": { "description": "Invalid" }, "429": { "description": "Rate limited" } }
              }
            },
            "/v1/notify/{id}": {
              "delete": { "summary": "Dismiss by id", "parameters": [ { "name": "id", "in": "path", "required": true, "schema": { "type": "string" } } ],
                "responses": { "200": { "description": "Dismissed" }, "404": { "description": "Unknown id" } } }
            },
            "/v1/queue": { "get": { "summary": "Queued and showing notifications", "responses": { "200": { "description": "Queue" } } } },
            "/v1/clear": { "post": { "summary": "Remove all notifications", "responses": { "200": { "description": "Count removed" } } } },
            "/v1/status": { "get": { "summary": "Connection, timer, presenter and presence state", "responses": { "200": { "description": "Status" } } } },
            "/v1/timer/{action}": {
              "post": { "summary": "Start, pause, resume or stop the timer (only when enabled in the settings)",
                "parameters": [ { "name": "action", "in": "path", "required": true, "schema": { "type": "string", "enum": [ "start", "pause", "resume", "stop" ] } } ],
                "requestBody": { "required": false, "content": { "application/json": { "schema": { "type": "object", "properties": { "minutes": { "type": "integer" }, "profile": { "type": "string", "enum": [ "busy", "custom" ] } } } } } },
                "responses": { "200": { "description": "Command sent" }, "404": { "description": "Disabled" } } }
            },
            "/v1/hooks/{name}": {
              "post": { "summary": "Map a third party webhook payload to a notification",
                "parameters": [ { "name": "name", "in": "path", "required": true, "schema": { "type": "string", "examples": [ {{adapters}} ] } } ],
                "requestBody": { "required": true, "content": { "application/json": { "schema": { "type": "object" } } } },
                "responses": { "202": { "description": "Queued" }, "200": { "description": "Skipped or dismissed" }, "422": { "description": "Payload not understood" } } }
            },
            "/v1/openapi.json": { "get": { "summary": "This document", "security": [], "responses": { "200": { "description": "OpenAPI" } } } }
          }
        }
        """;
    }

    public static string HelpPage(int port, NotificationApiServerOptions o)
    {
        static string e(string? s) => WebUtility.HtmlEncode(s ?? "");
        var glyphs = e(string.Join(", ", PixelGlyphs.Names));
        var adapters = string.Join("", BuiltInWebhookAdapters.All.Select(a => $"<li><code>/v1/hooks/{e(a.Name)}</code>: {e(a.Description ?? "")}</li>"));
        var auth = o.AllowLan || o.RequireTokenOnLoopback
            ? "Every request needs <code>Authorization: Bearer &lt;token&gt;</code>. The token is shown in BarUnleashed under Advanced, Notification API."
            : "Requests from this PC need no token. Turn on LAN access or 'require token' in BarUnleashed to use one.";
        return $$"""
        <!DOCTYPE html>
        <html lang="en"><head><meta charset="utf-8"><title>BarUnleashed notification API</title>
        <style>
        body{background:#212121;color:#eee;font:15px/1.5 system-ui,sans-serif;max-width:860px;margin:2rem auto;padding:0 1rem}
        h1{font-weight:600}h1 span{color:#FF5C16}code,pre{font-family:ui-monospace,monospace;background:#151515;border-radius:6px}
        code{padding:1px 5px}pre{padding:12px;overflow:auto;border:1px solid rgba(255,255,255,.2)}a{color:#FF5C16}
        .note{color:#aaa;font-size:13px}
        </style></head><body>
        <h1><span>BarUnleashed</span> notification API</h1>
        <p class="note">Unofficial. Not affiliated with, endorsed by, or supported by Flipper Devices or BUSY App.</p>
        <p>{{auth}}</p>
        <h2>Endpoints</h2>
        <ul>
        <li><code>POST /v1/notify</code>: queue a notification (JSON)</li>
        <li><code>DELETE /v1/notify/{id}</code>: dismiss</li>
        <li><code>GET /v1/queue</code>, <code>POST /v1/clear</code>, <code>GET /v1/status</code></li>
        <li><code>POST /v1/timer/start|pause|resume|stop</code>: {{(o.EnableTimerEndpoints ? "enabled" : "disabled in the settings")}}</li>
        <li><code>GET /v1/openapi.json</code>: machine readable description</li>
        </ul>
        <h2>Example</h2>
        <pre>curl -X POST http://127.0.0.1:{{port}}/v1/notify -H "Content-Type: application/json" \
          -d '{"title":"Build","text":"All tests passed","icon":"check","duration":10}'</pre>
        <p>Icons: {{glyphs}}.</p>
        <h2>Webhook adapters</h2>
        <ul>{{adapters}}</ul>
        <p>Any other name uses the fallback template, which reads <code>title</code>, <code>text</code>, <code>message</code> and similar fields.</p>
        </body></html>
        """;
    }
}
