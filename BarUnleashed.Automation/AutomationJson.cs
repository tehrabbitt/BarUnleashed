// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;
using System.Text.Json.Serialization;
using BarUnleashed.Automation.Notifications;
using BarUnleashed.Automation.Presence;
using BarUnleashed.Automation.Server;

namespace BarUnleashed.Automation;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    MaxDepth = 32,
    WriteIndented = false)]
[JsonSerializable(typeof(AutomationSettings))]
[JsonSerializable(typeof(BarNotification))]
[JsonSerializable(typeof(ApiError))]
[JsonSerializable(typeof(ApiNotifyResponse))]
[JsonSerializable(typeof(ApiQueueResponse))]
[JsonSerializable(typeof(ApiStatus))]
[JsonSerializable(typeof(ApiCountResponse))]
[JsonSerializable(typeof(ApiTimerRequest))]
[JsonSerializable(typeof(ApiTimerResponse))]
[JsonSerializable(typeof(ApiHookResponse))]
[JsonSerializable(typeof(PresenceSnapshot))]
internal sealed partial class AutomationJsonContext : JsonSerializerContext;
