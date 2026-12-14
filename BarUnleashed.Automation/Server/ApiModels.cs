// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Automation.Notifications;
using BarUnleashed.Automation.Presence;
using BarUnleashed.Automation.TimerControl;

namespace BarUnleashed.Automation.Server;

public sealed record ApiError(string Error, IReadOnlyList<string>? Details = null);

public sealed record ApiNotifyResponse(string Id, string Status);

public sealed record ApiQueueResponse(IReadOnlyList<NotificationInfo> Queue, PresenterStatus Presenter);

public sealed record ApiCountResponse(int Count);

public sealed record ApiTimerRequest
{
    public int? Minutes { get; set; }
    public string? Profile { get; set; }
}

public sealed record ApiTimerResponse(string Action, bool Confirmed, TimerState? Timer);

public sealed record ApiHookResponse(string Adapter, string Outcome, string? Id, IReadOnlyList<string>? Details = null);

public sealed record ApiDevice(string? Name, string? Address);

public sealed record ApiPresence(PresenceState State, string? Source, string? Detail, string? Rule);

public sealed record ApiStatus
{
    public string App { get; init; } = "BarUnleashed";
    public string Version { get; init; } = "";
    public bool Connected { get; init; }
    public ApiDevice? Device { get; init; }
    public TimerState? Timer { get; init; }
    public PresenterStatus? Presenter { get; init; }
    public ApiPresence? Presence { get; init; }
    public bool TimerEndpoints { get; init; }
}
