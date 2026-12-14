// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using System.Text.Json.Serialization;
using BarUnleashed.Automation.Hooks;
using BarUnleashed.Automation.Notifications;
using BarUnleashed.Automation.Presence;

namespace BarUnleashed.Automation;

/// <summary>Automation module settings. Serialised as snake_case JSON; the app stores it in its settings file.</summary>
public sealed record AutomationSettings
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public ServerSettings Server { get; set; } = new();
    public NotificationSettings Notifications { get; set; } = new();
    public PresenceSettings Presence { get; set; } = new();
    /// <summary>User webhook adapters. A name equal to a built-in replaces it.</summary>
    public List<WebhookAdapterDefinition> Adapters { get; set; } = [];
    /// <summary>Template for hook names without an adapter. Null uses the built-in fallback.</summary>
    public NotificationTemplate? FallbackTemplate { get; set; }

    public static AutomationSettings FromJson(string json)
    {
        var s = JsonSerializer.Deserialize(json, AutomationJsonContext.Default.AutomationSettings) ?? new AutomationSettings();
        return s.Normalize();
    }

    public string ToJson() => JsonSerializer.Serialize(this, AutomationJsonContext.Default.AutomationSettings);

    /// <summary>Clamps values into safe ranges and upgrades older versions.</summary>
    public AutomationSettings Normalize()
    {
        Server ??= new();
        Notifications ??= new();
        Presence ??= new();
        Adapters ??= [];
        Server.Port = Server.Port is >= 1024 and <= 65535 ? Server.Port : ServerSettings.DefaultPort;
        Server.MaxBodyKb = Math.Clamp(Server.MaxBodyKb, 4, 1024);
        Server.RequestsPerMinute = Math.Clamp(Server.RequestsPerMinute, 1, 6000);
        Server.AllowedHosts ??= [];
        Server.AllowedOrigins ??= [];
        Notifications.DrawPriority = Math.Clamp(Notifications.DrawPriority, 11, 100);
        Notifications.DefaultDurationSeconds = Math.Clamp(Notifications.DefaultDurationSeconds, 1, 3600);
        Notifications.MaxQueueLength = Math.Clamp(Notifications.MaxQueueLength, 1, 500);
        Notifications.MaxPerMinute = Math.Clamp(Notifications.MaxPerMinute, 1, 600);
        Notifications.MaxQueueAgeMinutes = Math.Clamp(Notifications.MaxQueueAgeMinutes, 1, 24 * 60);
        Notifications.ScrollRate = Math.Clamp(Notifications.ScrollRate, 60, 6000);
        if (!Core.Draw.DrawRules.IsValidApplicationName(Notifications.ApplicationName)) Notifications.ApplicationName = NotificationSettings.DefaultApplicationName;
        Presence.PollSeconds = Math.Clamp(Presence.PollSeconds, 1, 60);
        Presence.OnDelaySeconds = Math.Clamp(Presence.OnDelaySeconds, 0, 120);
        Presence.OffDelaySeconds = Math.Clamp(Presence.OffDelaySeconds, 0, 600);
        Presence.IgnoredMicrophoneApps ??= [];
        Presence.Rules = Presence.Rules is { Count: > 0 } ? Presence.Rules : PresenceRule.Defaults();
        Version = CurrentVersion;
        return this;
    }
}

public sealed record ServerSettings
{
    public const int DefaultPort = 8737;

    public bool Enabled { get; set; }
    public int Port { get; set; } = DefaultPort;
    /// <summary>Listen on all interfaces. Every request then needs the bearer token.</summary>
    public bool AllowLan { get; set; }
    public bool RequireTokenOnLoopback { get; set; }
    /// <summary>Extra Host header names to accept (for example a DNS name of this PC used from the LAN).</summary>
    public List<string> AllowedHosts { get; set; } = [];
    /// <summary>Web origins allowed to call the API from a browser. Empty (default) means no browser page can.</summary>
    public List<string> AllowedOrigins { get; set; } = [];
    public int MaxBodyKb { get; set; } = 128;
    public int RequestsPerMinute { get; set; } = 120;
    public bool EnableTimerEndpoints { get; set; }
}

public sealed record NotificationSettings
{
    public const string DefaultApplicationName = "barunleashed";

    public string ApplicationName { get; set; } = DefaultApplicationName;
    public int DrawPriority { get; set; } = 60;
    public int DefaultDurationSeconds { get; set; } = 8;
    public int MaxQueueLength { get; set; } = 50;
    public int MaxPerMinute { get; set; } = 30;
    public int MaxQueueAgeMinutes { get; set; } = 10;
    public TimerSessionPolicy TimerPolicy { get; set; } = TimerSessionPolicy.Hold;
    public EndBehavior EndBehavior { get; set; } = EndBehavior.Clear;
    public bool PlaySounds { get; set; } = true;
    public int ScrollRate { get; set; } = 1200;

    public PresenterOptions ToPresenterOptions(Func<Core.Api.IBusyBarClient, CancellationToken, Task>? restore = null) => new()
    {
        Render = new RenderOptions { ApplicationName = ApplicationName, DrawPriority = DrawPriority, ScrollRate = ScrollRate },
        DefaultDuration = TimeSpan.FromSeconds(DefaultDurationSeconds),
        MaxQueueLength = MaxQueueLength,
        MaxPerMinute = MaxPerMinute,
        MaxQueueAge = TimeSpan.FromMinutes(MaxQueueAgeMinutes),
        TimerPolicy = TimerPolicy,
        EndBehavior = EndBehavior,
        RestoreAsync = restore,
        PlaySounds = PlaySounds,
    };
}

public sealed record PresenceSettings
{
    public bool Enabled { get; set; }
    public bool Microphone { get; set; } = true;
    public bool Teams { get; set; } = true;
    public bool TeamsReadLogs { get; set; } = true;
    public string? TeamsLogFolder { get; set; }
    public bool Zoom { get; set; } = true;
    public bool Webex { get; set; } = true;
    public int PollSeconds { get; set; } = 2;
    public int OnDelaySeconds { get; set; } = 3;
    public int OffDelaySeconds { get; set; } = 8;
    /// <summary>Name fragments of apps whose microphone use is ignored (for example a voice assistant that always listens).</summary>
    public List<string> IgnoredMicrophoneApps { get; set; } = [];
    public List<PresenceRule> Rules { get; set; } = PresenceRule.Defaults();
}
