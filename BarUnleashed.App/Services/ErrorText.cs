// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Core.Api;

namespace BarUnleashed.App.Services;

public static class ErrorText
{
    public static string Friendly(Exception ex) => ex switch
    {
        BusyBarTimeoutException or TimeoutException => Strings.ErrorTimeout,
        BusyBarConnectionException or HttpRequestException => Strings.ErrorUnreachable,
        BusyBarForbiddenException => Strings.ErrorForbidden,
        BusyBarResourceLimitException { IsOverload: true } => Strings.ErrorBusy,
        BusyBarApiException api when !string.IsNullOrWhiteSpace(api.Error) => string.Format(Strings.ErrorGeneric, api.Error),
        InvalidOperationException { Message: Strings.ErrorNoDevice } => Strings.ErrorNoDevice,
        _ => string.Format(Strings.ErrorGeneric, ex.Message),
    };

    public static bool IsCancellation(Exception ex) => ex is OperationCanceledException;
}
