// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using BarUnleashed.Automation.Hooks;
using BarUnleashed.Automation.Notifications;
using BarUnleashed.Automation.Server;

namespace BarUnleashed.Automation.Tests;

public class WebhookTests
{
    private static readonly WebhookMapper Mapper = new();

    private static WebhookResult Map(string hook, string json, params (string, string)[] headers) =>
        Mapper.Map(hook, JsonNode.Parse(json), headers.ToDictionary(h => h.Item1, h => h.Item2));

    [Fact]
    public void Plain_text_shape()
    {
        var r = Map("text", """{"text":"Coffee is ready","title":"Kitchen","icon":"heart","priority":20,"duration":5,"id":"coffee"}""");
        Assert.Equal(WebhookOutcome.Notify, r.Outcome);
        Assert.Equal("Coffee is ready", r.Notification!.Text);
        Assert.Equal("Kitchen", r.Notification.Title);
        Assert.Equal("heart", r.Notification.Icon);
        Assert.Equal(20, r.Notification.Priority);
        Assert.Equal(5, r.Notification.Duration);
        Assert.Equal("coffee", r.Notification.Id);
        Assert.Empty(r.Notification.Validate());
    }

    [Fact]
    public void GitHub_push()
    {
        var r = Map("github", """
            {"ref":"refs/heads/main","deleted":false,"repository":{"name":"widget","full_name":"example/widget"},
             "pusher":{"name":"octo-dev"},"sender":{"login":"octo-dev"},
             "commits":[{"id":"1"},{"id":"2"},{"id":"3"}],
             "head_commit":{"id":"abc1234def","message":"Fix the flux capacitor\n\nLonger body"}}
            """, ("x-github-event", "push"));
        Assert.Equal(WebhookOutcome.Notify, r.Outcome);
        Assert.Equal("widget", r.Notification!.Title);
        Assert.Equal("octo-dev pushed 3 to main: Fix the flux capacitor", r.Notification.Text);
        Assert.Equal("code", r.Notification.Icon);
    }

    [Fact]
    public void GitHub_pull_request_merged_and_noise_skipped()
    {
        var merged = Map("github", """
            {"action":"closed","number":42,"pull_request":{"title":"Add rabbit glyph","merged":true},"repository":{"name":"widget"}}
            """, ("x-github-event", "pull_request"));
        Assert.Equal("PR #42 merged: Add rabbit glyph", merged.Notification!.Text);
        Assert.Equal("check", merged.Notification.Icon);

        var opened = Map("github", """{"action":"opened","number":7,"pull_request":{"title":"WIP","merged":false},"repository":{"name":"widget"}}""",
            ("x-github-event", "pull_request"));
        Assert.Equal("PR #7 opened: WIP", opened.Notification!.Text);

        var labeled = Map("github", """{"action":"labeled","number":7,"pull_request":{"title":"WIP"},"repository":{"name":"widget"}}""",
            ("x-github-event", "pull_request"));
        Assert.Equal(WebhookOutcome.Skip, labeled.Outcome);
    }

    [Fact]
    public void GitHub_workflow_run()
    {
        const string template = """
            {"action":"%A%","workflow_run":{"id":123456,"name":"CI","conclusion":%C%,"head_branch":"main"},"repository":{"name":"widget"}}
            """;
        var failed = Map("github", template.Replace("%A%", "completed").Replace("%C%", "\"failure\""), ("x-github-event", "workflow_run"));
        Assert.Equal("CI failed on main", failed.Notification!.Text);
        Assert.Equal("cross", failed.Notification.Icon);
        Assert.Equal(70, failed.Notification.Priority);
        Assert.Equal("gh-run-123456", failed.Notification.Id);
        Assert.Equal("#FC1100", failed.Notification.Led);

        var passed = Map("github", template.Replace("%A%", "completed").Replace("%C%", "\"success\""), ("x-github-event", "workflow_run"));
        Assert.Equal("CI passed on main", passed.Notification!.Text);
        Assert.Equal("check", passed.Notification.Icon);

        var running = Map("github", template.Replace("%A%", "in_progress").Replace("%C%", "null"), ("x-github-event", "workflow_run"));
        Assert.Equal(WebhookOutcome.Skip, running.Outcome);

        var ping = Map("github", """{"zen":"Keep it simple.","hook_id":1,"repository":{"name":"widget"}}""", ("x-github-event", "ping"));
        Assert.Equal("Webhook connected", ping.Notification!.Text);
    }

    [Fact]
    public void Home_assistant_notify_rest_and_clear()
    {
        var r = Map("homeassistant", """{"message":"Front door opened","title":"Home","data":{"icon":"warning","color":"yellow","priority":75,"id":"door"}}""");
        Assert.Equal("Front door opened", r.Notification!.Text);
        Assert.Equal("Home", r.Notification.Title);
        Assert.Equal("warning", r.Notification.Icon);
        Assert.Equal("yellow", r.Notification.Color);
        Assert.Equal(75, r.Notification.Priority);
        Assert.Equal("door", r.Notification.Id);

        var plain = Map("homeassistant", """{"message":"Washer done"}""");
        Assert.Equal("home", plain.Notification!.Icon);

        var clear = Map("homeassistant", """{"message":"clear_notification","data":{"id":"door"}}""");
        Assert.Equal(WebhookOutcome.Dismiss, clear.Outcome);
        Assert.Equal("door", clear.DismissId);
    }

    [Fact]
    public void Uptime_kuma_down_then_up_replaces_by_id()
    {
        var down = Map("uptimekuma", """
            {"heartbeat":{"monitorID":3,"status":0,"msg":"Connection refused","time":"2026-12-01 09:00:00"},
             "monitor":{"id":3,"name":"NAS","url":"http://192.0.2.20"},"msg":"[NAS] [Down] Connection refused"}
            """);
        Assert.Equal("DOWN NAS", down.Notification!.Title);
        Assert.Equal("Connection refused", down.Notification.Text);
        Assert.Equal(0, down.Notification.Duration);
        Assert.Equal(80, down.Notification.Priority);
        Assert.Equal("kuma-3", down.Notification.Id);
        Assert.Equal("arrow_down", down.Notification.Icon);

        var up = Map("uptimekuma", """{"heartbeat":{"status":1,"msg":"200 - OK"},"monitor":{"id":3,"name":"NAS"},"msg":"[NAS] [Up] 200 - OK"}""");
        Assert.Equal("kuma-3", up.Notification!.Id);
        Assert.Equal(15, up.Notification.Duration);

        var test = Map("uptimekuma", """{"heartbeat":null,"monitor":null,"msg":"Uptime Kuma Testing"}""");
        Assert.Equal("Uptime Kuma Testing", test.Notification!.Text);
        Assert.Null(test.Notification.Id);
    }

    [Fact]
    public void Grafana_firing_and_resolved()
    {
        const string firing = """
            {"receiver":"bar","status":"firing","groupKey":"{}/{alertname=\"HighCPU\"}:{}",
             "commonLabels":{"alertname":"HighCPU","severity":"critical"},
             "commonAnnotations":{"summary":"CPU above 90% on host-a"},
             "alerts":[{"status":"firing","labels":{"alertname":"HighCPU"},"annotations":{"summary":"CPU above 90% on host-a"},"fingerprint":"aa11"}],
             "title":"[FIRING:1] HighCPU","state":"alerting","message":"..."}
            """;
        var f = Map("grafana", firing);
        Assert.Equal("HighCPU", f.Notification!.Title);
        Assert.Equal("CPU above 90% on host-a", f.Notification.Text);
        Assert.Equal("error", f.Notification.Icon);
        Assert.Equal(85, f.Notification.Priority);
        Assert.Equal(0, f.Notification.Duration);
        Assert.NotNull(f.Notification.Id);
        Assert.True(BarNotification.IsValidId(f.Notification.Id));

        var resolved = Map("grafana", firing.Replace("\"status\":\"firing\",\"groupKey\"", "\"status\":\"resolved\",\"groupKey\""));
        Assert.Equal("OK HighCPU", resolved.Notification!.Title);
        Assert.Equal(f.Notification.Id, resolved.Notification.Id);
        Assert.Equal(15, resolved.Notification.Duration);
    }

    [Fact]
    public void Alertmanager_payload()
    {
        var r = Map("alertmanager", """
            {"version":"4","groupKey":"{}:{alertname=\"DiskFull\"}","status":"firing","receiver":"bar",
             "groupLabels":{"alertname":"DiskFull"},"commonLabels":{"alertname":"DiskFull","severity":"warning","instance":"nas:9100"},
             "commonAnnotations":{"description":"Disk /data is 95% full"},"externalURL":"http://alertmanager.example:9093",
             "alerts":[{"status":"firing","labels":{"alertname":"DiskFull","instance":"nas:9100"},"annotations":{"description":"Disk /data is 95% full"}}]}
            """);
        Assert.Equal("DiskFull", r.Notification!.Title);
        Assert.Equal("Disk /data is 95% full", r.Notification.Text);
        Assert.Equal(70, r.Notification.Priority);
        Assert.Equal("warning", r.Notification.Icon);
        Assert.StartsWith("am-", r.Notification.Id);
    }

    [Fact]
    public void Unknown_hook_uses_fallback_template()
    {
        var r = Map("my-script", """{"message":"Backup finished","name":"Backup"}""");
        Assert.Equal(WebhookOutcome.Notify, r.Outcome);
        Assert.Equal("fallback", r.Adapter);
        Assert.Equal("Backup", r.Notification!.Title);
        Assert.Equal("Backup finished", r.Notification.Text);
        Assert.Equal("bell", r.Notification.Icon);

        var unmapped = Map("my-script", """{"foo":{"bar":1}}""");
        Assert.Equal(WebhookOutcome.Notify, unmapped.Outcome);
        Assert.Equal("my-script", unmapped.Notification!.Title);

        var nothing = new WebhookMapper(fallback: new NotificationTemplate { Text = "{{nothing}}" }).Map("x", JsonNode.Parse("{}"));
        Assert.Equal(WebhookOutcome.Unmapped, nothing.Outcome);
    }

    [Fact]
    public void Custom_adapters_from_settings_override_and_extend()
    {
        var json = """
            { "adapters": [
                { "name": "printer", "template": { "title": "3D printer", "text": "{{job.file}} {{job.state|lower}}", "icon": "gear" },
                  "rules": [ { "when": { "job.state": "FAILED|ERROR" }, "set": { "icon": "error", "priority": "90" } } ] },
                { "name": "text", "template": { "text": "custom {{text}}" } } ] }
            """;
        var s = AutomationSettings.FromJson(json);
        var m = new WebhookMapper(s.Adapters);
        var ok = m.Map("printer", JsonNode.Parse("""{"job":{"file":"rabbit.gcode","state":"DONE"}}"""));
        Assert.Equal("rabbit.gcode done", ok.Notification!.Text);
        Assert.Equal("gear", ok.Notification.Icon);
        var bad = m.Map("printer", JsonNode.Parse("""{"job":{"file":"rabbit.gcode","state":"FAILED"}}"""));
        Assert.Equal("error", bad.Notification!.Icon);
        Assert.Equal(90, bad.Notification.Priority);
        Assert.Equal("custom hi", m.Map("text", JsonNode.Parse("""{"text":"hi"}""")).Notification!.Text);
    }

    [Fact]
    public void Template_features()
    {
        var ctx = new TemplateContext(JsonNode.Parse("""{"a":{"b":[{"c":"x"},{"c":"y"}]},"n":5,"t":true,"s":"refs/tags/v1.0","long":"abcdefghij"}"""),
            new Dictionary<string, string> { ["x-thing"] = "hdr" }, "hook1");
        Assert.Equal("x", JsonTemplate.Render("{{a.b[0].c}}", ctx));
        Assert.Equal("y", JsonTemplate.Render("{{a.b[-1].c}}", ctx));
        Assert.Equal("2", JsonTemplate.Render("{{a.b|count}}", ctx));
        Assert.Equal("5 true", JsonTemplate.Render("{{n}} {{t}}", ctx));
        Assert.Equal("v1.0", JsonTemplate.Render("{{s|refname}}", ctx));
        Assert.Equal("abcdefg", JsonTemplate.Render("{{long|short}}", ctx));
        Assert.Equal("ABC", JsonTemplate.Render("{{long|truncate:3|upper}}", ctx));
        Assert.Equal("fb", JsonTemplate.Render("{{missing|default:fb}}", ctx));
        Assert.Equal("x", JsonTemplate.Render("{{missing||a.b[0].c}}", ctx));
        Assert.Equal("lit", JsonTemplate.Render("{{missing||'lit'}}", ctx));
        Assert.Equal("hdr hook1", JsonTemplate.Render("{{$headers.X-Thing}} {{$hook}}", ctx));
        Assert.Equal("", JsonTemplate.Render("{{a}}", ctx));
        Assert.Equal("open {{ end", JsonTemplate.Render("open {{ end", ctx));
    }

    [Fact]
    public async Task Hooks_through_the_server_do_not_expose_the_authorization_header()
    {
        var bar = new FakeBar();
        var p = new NotificationPresenter(() => bar, new PresenterOptions { MaxPerMinute = 100 });
        var mapper = new WebhookMapper([new WebhookAdapterDefinition { Name = "leak", Template = new() { Text = "x{{$headers.authorization}}{{$headers.cookie}}" } }]);
        var s = new NotificationApiServer(new NotificationApiServerOptions { Port = 0, RequireTokenOnLoopback = true }, p, mapper, () => "tkn");
        var req = new HttpRequestData
        {
            Method = "POST", Path = "/v1/hooks/leak", Remote = new IPEndPoint(IPAddress.Loopback, 1),
            Headers = new() { ["host"] = "localhost", ["content-type"] = "application/json", ["authorization"] = "Bearer tkn", ["cookie"] = "c=1" },
            Body = Encoding.UTF8.GetBytes("{}"),
        };
        var r = await s.HandleAsync(req);
        Assert.Equal(202, r.Status);
        Assert.Equal("x", p.GetQueue().Single().Text);
    }

    [Fact]
    public async Task Hook_outcomes_map_to_status_codes()
    {
        var bar = new FakeBar();
        var p = new NotificationPresenter(() => bar, new PresenterOptions { MaxPerMinute = 100 });
        var s = new NotificationApiServer(new NotificationApiServerOptions { Port = 0 }, p,
            new WebhookMapper(fallback: new NotificationTemplate { Text = "{{text}}" }), () => null);
        HttpRequestData Req(string path, string body, params (string, string)[] extra)
        {
            var h = new Dictionary<string, string> { ["host"] = "localhost", ["content-type"] = "application/json" };
            foreach (var (k, v) in extra) h[k] = v;
            return new HttpRequestData { Method = "POST", Path = path, Remote = new IPEndPoint(IPAddress.Loopback, 1), Headers = h, Body = Encoding.UTF8.GetBytes(body) };
        }
        Assert.Equal(202, (await s.HandleAsync(Req("/v1/hooks/homeassistant", """{"message":"x","data":{"id":"k"}}"""))).Status);
        var dismissed = await s.HandleAsync(Req("/v1/hooks/homeassistant", """{"message":"clear_notification","data":{"id":"k"}}"""));
        Assert.Equal(200, dismissed.Status);
        Assert.Equal("dismissed", JsonNode.Parse(dismissed.Body)!["outcome"]!.GetValue<string>());
        var skipped = await s.HandleAsync(Req("/v1/hooks/github", """{"action":"labeled"}""", ("x-github-event", "pull_request")));
        Assert.Equal("skipped", JsonNode.Parse(skipped.Body)!["outcome"]!.GetValue<string>());
        Assert.Equal(422, (await s.HandleAsync(Req("/v1/hooks/other", """{"nothing":1}"""))).Status);
        Assert.Equal(400, (await s.HandleAsync(Req("/v1/hooks/bad.name", "{}"))).Status);
        Assert.Equal(400, (await s.HandleAsync(Req("/v1/hooks/text", new string('[', 100) + new string(']', 100)))).Status);
    }
}
