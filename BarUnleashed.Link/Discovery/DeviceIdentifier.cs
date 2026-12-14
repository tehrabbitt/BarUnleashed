// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Link.Http;
using System.Net;
using System.Text.Json.Nodes;

namespace BarUnleashed.Link.Discovery;

public interface IDeviceIdentifier
{
    /// <summary>GET /api/version then /api/status/device (and /api/name, best effort).</summary>
    Task<DeviceIdentity> IdentifyAsync(Uri baseUri, string? token, CancellationToken cancellationToken);
}

public sealed class DeviceIdentificationException : Exception
{
    public DeviceIdentificationException(string message, HttpStatusCode? statusCode = null, Exception? inner = null)
        : base(message, inner) => StatusCode = statusCode;

    public HttpStatusCode? StatusCode { get; }

    public bool IsUnauthorized => StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized;
}

public sealed class HttpDeviceIdentifier : IDeviceIdentifier, IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public HttpDeviceIdentifier(HttpMessageHandler? handler = null, TimeSpan? timeout = null)
    {
        _http = handler is null
            ? new HttpClient(new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(2) })
            : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = timeout ?? TimeSpan.FromSeconds(4);
        _ownsClient = true;
    }

    public async Task<DeviceIdentity> IdentifyAsync(Uri baseUri, string? token, CancellationToken cancellationToken)
    {
        var version = await GetAsync(baseUri, "/api/version", null, cancellationToken).ConfigureAwait(false);
        var device = await GetAsync(baseUri, "/api/status/device", token, cancellationToken).ConfigureAwait(false);
        var serial = Text(device, "serial_number");
        if (string.IsNullOrWhiteSpace(serial))
            throw new DeviceIdentificationException("The device did not report a serial number.");

        string? name = null;
        try
        {
            name = Text(await GetAsync(baseUri, "/api/name", token, cancellationToken).ConfigureAwait(false), "name");
        }
        catch (DeviceIdentificationException)
        {
        }

        return new DeviceIdentity(
            serial.Trim(),
            Text(version, "api_semver"),
            MacAddressText.Normalize(Text(device, "usb_mac")),
            Text(device, "otp_model"),
            name);
    }

    private async Task<JsonObject> GetAsync(Uri baseUri, string path, string? token, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, path));
        if (!string.IsNullOrEmpty(token)) req.Headers.TryAddWithoutValidation(ApiTokenHandler.HeaderName, token);
        HttpResponseMessage resp;
        try
        {
            resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new DeviceIdentificationException($"GET {path} failed: {ex.Message}", null, ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new DeviceIdentificationException($"GET {path} timed out.", null, ex);
        }
        using (resp)
        {
            if (!resp.IsSuccessStatusCode)
                throw new DeviceIdentificationException($"GET {path} returned HTTP {(int)resp.StatusCode}.", resp.StatusCode);
            try
            {
                var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                return JsonNode.Parse(body) as JsonObject
                    ?? throw new DeviceIdentificationException($"GET {path} did not return a JSON object.");
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new DeviceIdentificationException($"GET {path} returned invalid JSON.", null, ex);
            }
        }
    }

    public void Dispose()
    {
        if (_ownsClient) _http.Dispose();
    }

    private static string? Text(JsonObject obj, string key) =>
        obj.TryGetPropertyValue(key, out var v) && v is JsonValue jv
            ? jv.TryGetValue<string>(out var str) ? str : jv.ToJsonString()
            : null;
}
