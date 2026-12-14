// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.App.Services;
using BarUnleashed.Core.Api;

namespace BarUnleashed.App.Pages.Apps;

public sealed class CallResult<T>
{
    private CallResult(T? value, Exception? error)
    {
        Value = value;
        Error = error;
    }

    public T? Value { get; }
    public Exception? Error { get; }
    public bool Ok => Error is null;
    public BusyBarApiException? ApiError => Error as BusyBarApiException;

    public static CallResult<T> Success(T value) => new(value, null);
    public static CallResult<T> Fail(Exception error) => new(default, error);
}

/// <summary>Session calls that hand the error back to the caller instead of a generic toast.</summary>
public static class SessionCalls
{
    public static async Task<CallResult<T>> TryAsync<T>(this DeviceSession session, Func<IBusyBarClient, CancellationToken, Task<T>> action, CancellationToken ct = default)
    {
        if (session.Client is null) return CallResult<T>.Fail(new InvalidOperationException(Strings.ErrorNoDevice));
        var r = await session.RunAsync<CallResult<T>>(async (c, t) =>
        {
            try { return CallResult<T>.Success(await action(c, t)); }
            catch (Exception ex) when (ex is not OperationCanceledException) { return CallResult<T>.Fail(ex); }
        }, toastErrors: false, ct);
        return r ?? CallResult<T>.Fail(new OperationCanceledException());
    }

    public static Task<CallResult<bool>> TryAsync(this DeviceSession session, Func<IBusyBarClient, CancellationToken, Task> action, CancellationToken ct = default) =>
        session.TryAsync(async (c, t) => { await action(c, t); return true; }, ct);
}
