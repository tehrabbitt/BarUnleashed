// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;

namespace BarUnleashed.Core.Api;

/// <summary>A non-success HTTP reply from the device. The body <c>{"error": "...", "error_code": "..."}</c> is parsed leniently.</summary>
public class BusyBarApiException : Exception
{
    public BusyBarApiException(HttpStatusCode statusCode, string? error, string? errorCode, string method, string path, Exception? inner = null)
        : base(BuildMessage(statusCode, error, errorCode, method, path), inner)
    {
        StatusCode = statusCode;
        Error = error;
        ErrorCode = errorCode;
        Method = method;
        Path = path;
    }

    public HttpStatusCode StatusCode { get; }
    /// <summary>The device's error text. In most handlers this is the only discriminator.</summary>
    public string? Error { get; }
    /// <summary>Machine readable code, present only for update install and app staging.</summary>
    public string? ErrorCode { get; }
    public string Method { get; }
    public string Path { get; }

    public bool ErrorIs(string text) => string.Equals(Error?.Trim(), text, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the reply suggests the firmware does not know the endpoint (400 "Bad Request" or 404).</summary>
    public bool LooksLikeUnsupportedEndpoint =>
        (StatusCode == HttpStatusCode.BadRequest && ErrorIs("Bad Request")) || StatusCode == HttpStatusCode.NotFound && ErrorIs("Not Found");

    private static string BuildMessage(HttpStatusCode code, string? error, string? errorCode, string method, string path)
    {
        var msg = $"{method} {path} failed with {(int)code} {code}";
        if (!string.IsNullOrEmpty(error)) msg += $": {error}";
        if (!string.IsNullOrEmpty(errorCode)) msg += $" ({errorCode})";
        return msg;
    }
}

/// <summary>403: missing or wrong token, Wi-Fi access disabled, a minted token used for an owner-only action, or ".." in the path.</summary>
public sealed class BusyBarForbiddenException(string? error, string? errorCode, string method, string path)
    : BusyBarApiException(HttpStatusCode.Forbidden, error, errorCode, method, path);

/// <summary>405 "Incompatible API version": the X-API-Sem-Ver major number differs from the firmware.</summary>
public sealed class BusyBarIncompatibleVersionException(string? error, string? errorCode, string method, string path)
    : BusyBarApiException(HttpStatusCode.MethodNotAllowed, error, errorCode, method, path);

/// <summary>
/// 508: either the server is overloaded ("Resource Limit Reached", retry after a pause)
/// or a storage error occurred (<see cref="IsOverload"/> is false).
/// </summary>
public sealed class BusyBarResourceLimitException(string? error, string? errorCode, string method, string path)
    : BusyBarApiException((HttpStatusCode)508, error, errorCode, method, path)
{
    public const string OverloadText = "Resource Limit Reached";
    public bool IsOverload => ErrorIs(OverloadText);
}

/// <summary>The per-request timeout configured in <see cref="BusyBarClientOptions"/> elapsed.</summary>
public sealed class BusyBarTimeoutException(string method, string path, TimeSpan timeout, Exception? inner = null)
    : TimeoutException($"{method} {path} timed out after {timeout.TotalSeconds:0.#} s", inner)
{
    public string Method { get; } = method;
    public string Path { get; } = path;
}

/// <summary>The device could not be reached or dropped the connection.</summary>
public sealed class BusyBarConnectionException(string method, string path, Exception inner)
    : Exception($"{method} {path}: connection to the device failed: {inner.Message}", inner)
{
    public string Method { get; } = method;
    public string Path { get; } = path;
}
