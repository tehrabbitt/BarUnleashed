// SPDX-License-Identifier: GPL-3.0-or-later
namespace BarUnleashed.Automation.Hooks;

/// <summary>Adapter definitions shipped with the app. Users can override any of them by name in the settings file.</summary>
public static class BuiltInWebhookAdapters
{
    public static NotificationTemplate DefaultFallback => new()
    {
        Title = "{{title||name||subject||$hook}}",
        Text = "{{text||message||msg||body||summary||description||status}}",
        Icon = "{{icon||'bell'}}",
        Id = "{{id}}",
        Color = "{{color}}",
        Priority = "{{priority}}",
        Duration = "{{duration}}",
    };

    public static IReadOnlyList<WebhookAdapterDefinition> All =>
    [
        Text,
        GitHub,
        HomeAssistant,
        UptimeKuma,
        Grafana,
        Alertmanager,
    ];

    public static WebhookAdapterDefinition Text => new()
    {
        Name = "text",
        Description = "Plain {\"text\": ...} with optional title, icon, color, priority, duration and id.",
        Template = new()
        {
            Id = "{{id}}",
            Title = "{{title}}",
            Text = "{{text||message}}",
            Icon = "{{icon}}",
            Color = "{{color}}",
            Priority = "{{priority}}",
            Duration = "{{duration}}",
            Sound = "{{sound}}",
            Led = "{{led}}",
        },
    };

    public static WebhookAdapterDefinition GitHub => new()
    {
        Name = "github",
        Description = "GitHub repository webhooks: push, pull_request, workflow_run (send as application/json).",
        Template = new()
        {
            Title = "{{repository.name}}",
            Text = "{{$headers.x-github-event}} {{action}}",
            Icon = "code",
            Duration = "10",
        },
        Rules =
        [
            new() { When = new() { ["$headers.x-github-event"] = "ping" }, Set = new() { Text = "Webhook connected", Icon = "check" } },
            new()
            {
                When = new() { ["$headers.x-github-event"] = "push", ["deleted"] = "true" },
                Set = new() { Text = "{{sender.login}} deleted {{ref|refname}}" },
            },
            new()
            {
                When = new() { ["$headers.x-github-event"] = "push" },
                Set = new() { Text = "{{pusher.name||sender.login}} pushed {{commits|count}} to {{ref|refname}}: {{head_commit.message|first_line}}" },
            },
            new()
            {
                When = new() { ["$headers.x-github-event"] = "pull_request", ["action"] = "closed", ["pull_request.merged"] = "true" },
                Set = new() { Text = "PR #{{number}} merged: {{pull_request.title}}", Icon = "check" },
            },
            new()
            {
                When = new() { ["$headers.x-github-event"] = "pull_request", ["action"] = "opened|reopened|closed|ready_for_review" },
                Set = new() { Text = "PR #{{number}} {{action}}: {{pull_request.title}}" },
            },
            new() { When = new() { ["$headers.x-github-event"] = "pull_request" }, Skip = true },
            new()
            {
                When = new() { ["$headers.x-github-event"] = "workflow_run", ["action"] = "completed", ["workflow_run.conclusion"] = "success" },
                Set = new() { Id = "gh-run-{{workflow_run.id}}", Text = "{{workflow_run.name}} passed on {{workflow_run.head_branch}}", Icon = "check" },
            },
            new()
            {
                When = new() { ["$headers.x-github-event"] = "workflow_run", ["action"] = "completed", ["workflow_run.conclusion"] = "failure|timed_out|startup_failure" },
                Set = new()
                {
                    Id = "gh-run-{{workflow_run.id}}",
                    Text = "{{workflow_run.name}} failed on {{workflow_run.head_branch}}",
                    Icon = "cross", Priority = "70", Duration = "30", Led = "#FC1100", Sound = "calendar_event_starts",
                },
            },
            new()
            {
                When = new() { ["$headers.x-github-event"] = "workflow_run", ["action"] = "completed" },
                Set = new() { Id = "gh-run-{{workflow_run.id}}", Text = "{{workflow_run.name}}: {{workflow_run.conclusion}}" },
            },
            new() { When = new() { ["$headers.x-github-event"] = "workflow_run" }, Skip = true },
        ],
    };

    public static WebhookAdapterDefinition HomeAssistant => new()
    {
        Name = "homeassistant",
        Description = "Home Assistant notify.rest or rest_command: {\"message\", \"title\", \"data\": {icon, color, priority, duration, id, sound}}.",
        Template = new()
        {
            Id = "{{data.id||id}}",
            Title = "{{title}}",
            Text = "{{message||text}}",
            Icon = "{{data.icon||icon||'home'}}",
            Color = "{{data.color||color}}",
            Priority = "{{data.priority||priority}}",
            Duration = "{{data.duration||duration}}",
            Sound = "{{data.sound||sound}}",
            Led = "{{data.led||led}}",
        },
        Rules =
        [
            new() { When = new() { ["message"] = "clear_notification", ["data.id"] = "*" }, Dismiss = true },
        ],
    };

    public static WebhookAdapterDefinition UptimeKuma => new()
    {
        Name = "uptimekuma",
        Description = "Uptime Kuma webhook notification (application/json body).",
        Template = new()
        {
            Id = "kuma-{{monitor.id||monitor.name}}",
            Title = "{{monitor.name}}",
            Text = "{{heartbeat.msg||msg}}",
            Icon = "info",
            Duration = "10",
        },
        Rules =
        [
            new()
            {
                When = new() { ["heartbeat.status"] = "0" },
                Set = new() { Title = "DOWN {{monitor.name}}", Icon = "arrow_down", Color = "#FC1100", Priority = "80", Duration = "0", Led = "#FC1100", Sound = "calendar_event_starts" },
            },
            new()
            {
                When = new() { ["heartbeat.status"] = "1" },
                Set = new() { Title = "UP {{monitor.name}}", Icon = "arrow_up", Duration = "15" },
            },
            new()
            {
                When = new() { ["heartbeat.status"] = "2" },
                Set = new() { Title = "PENDING {{monitor.name}}", Icon = "warning", Priority = "60" },
            },
            new()
            {
                When = new() { ["heartbeat.status"] = "3" },
                Set = new() { Title = "MAINT {{monitor.name}}", Icon = "gear" },
            },
            new() { When = new() { ["heartbeat"] = "!" }, Set = new() { Id = "", Title = "Uptime Kuma", Text = "{{msg}}" } },
        ],
    };

    public static WebhookAdapterDefinition Grafana => new()
    {
        Name = "grafana",
        Description = "Grafana alerting webhook contact point.",
        Template = new()
        {
            Id = "grafana-{{groupKey|truncate:48}}",
            Title = "{{commonLabels.alertname||'Grafana'}}",
            Text = "{{commonAnnotations.summary||alerts[0].annotations.summary||commonAnnotations.description||title}}",
            Icon = "warning",
        },
        Rules =
        [
            new()
            {
                When = new() { ["status"] = "resolved" },
                Set = new() { Title = "OK {{commonLabels.alertname}}", Icon = "check", Duration = "15" },
            },
            new()
            {
                When = new() { ["status"] = "firing", ["commonLabels.severity"] = "critical|page" },
                Set = new() { Icon = "error", Color = "#FC1100", Priority = "85", Duration = "0", Led = "#FC1100", Sound = "calendar_event_starts" },
            },
            new()
            {
                When = new() { ["status"] = "firing" },
                Set = new() { Priority = "70", Duration = "0", Led = "#FFD000" },
            },
        ],
    };

    public static WebhookAdapterDefinition Alertmanager => new()
    {
        Name = "alertmanager",
        Description = "Prometheus Alertmanager webhook_config receiver (version 4 payload).",
        Template = new()
        {
            Id = "am-{{groupKey|truncate:48}}",
            Title = "{{commonLabels.alertname||groupLabels.alertname||'Alert'}}",
            Text = "{{commonAnnotations.summary||commonAnnotations.description||alerts[0].annotations.summary||alerts[0].labels.instance}}",
            Icon = "warning",
        },
        Rules =
        [
            new()
            {
                When = new() { ["status"] = "resolved" },
                Set = new() { Title = "OK {{commonLabels.alertname||groupLabels.alertname}}", Icon = "check", Duration = "15" },
            },
            new()
            {
                When = new() { ["status"] = "firing", ["commonLabels.severity"] = "critical|page" },
                Set = new() { Icon = "error", Color = "#FC1100", Priority = "85", Duration = "0", Led = "#FC1100", Sound = "calendar_event_starts" },
            },
            new()
            {
                When = new() { ["status"] = "firing" },
                Set = new() { Priority = "70", Duration = "0", Led = "#FFD000" },
            },
        ],
    };
}
