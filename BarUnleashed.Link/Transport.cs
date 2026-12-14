// SPDX-License-Identifier: GPL-3.0-or-later
using BarUnleashed.Link.Discovery;
using BarUnleashed.Link.Http;
using BarUnleashed.Link.Stream;

namespace BarUnleashed.Link;

/// <summary>
/// The seam between the app and a physical link. USB and LAN are both NetworkDeviceTransport.
/// A future BLE transport supplies an HttpMessageHandler that tunnels HTTP/1.1 over GATT and an
/// IStateStreamTransport that reassembles the chunked state stream. See BLE.md.
/// </summary>
public interface IDeviceTransport
{
    DeviceEndpoint Endpoint { get; }

    /// <summary>Base address to use with the handler from CreateHttpHandler.</summary>
    Uri BaseAddress { get; }

    /// <summary>Handler chain for HttpClient. The caller owns and disposes it.</summary>
    HttpMessageHandler CreateHttpHandler();

    /// <summary>Byte source for StateStreamClient (StateStreamOptions.TransportFactory).</summary>
    IStateStreamTransport CreateStateStream();
}

public sealed class NetworkDeviceTransport : IDeviceTransport
{
    private readonly AsyncRateLimiter? _limiter;

    /// <param name="sharedLimiter">Share one limiter between all clients that talk to the same bar, or pass null for a private one.</param>
    public NetworkDeviceTransport(DeviceEndpoint endpoint, AsyncRateLimiter? sharedLimiter = null)
    {
        Endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
        _limiter = sharedLimiter;
    }

    public DeviceEndpoint Endpoint { get; }

    public Uri BaseAddress => Endpoint.BaseUri;

    /// <summary>Token sent only on LAN. On USB a token would be checked and a stale one causes 403.</summary>
    public string? EffectiveToken => Endpoint.Transport == TransportKind.Lan && !string.IsNullOrEmpty(Endpoint.Token) ? Endpoint.Token : null;

    public bool EnableRateLimit { get; init; } = true;

    public HttpMessageHandler CreateHttpHandler()
    {
        HttpMessageHandler inner = new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectTimeout = TimeSpan.FromSeconds(3),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
        };
        if (EnableRateLimit)
            inner = new DeviceRateLimitingHandler(_limiter ?? new AsyncRateLimiter()) { InnerHandler = inner };
        var token = EffectiveToken;
        if (token is not null)
            inner = new ApiTokenHandler(token) { InnerHandler = inner };
        return inner;
    }

    /// <summary>HttpClient with BaseAddress set and Expect: 100-continue disabled (the bar does not support it).</summary>
    public HttpClient CreateHttpClient(TimeSpan? timeout = null)
    {
        var client = new HttpClient(CreateHttpHandler(), disposeHandler: true)
        {
            BaseAddress = BaseAddress,
            Timeout = timeout ?? TimeSpan.FromSeconds(15),
        };
        client.DefaultRequestHeaders.ExpectContinue = false;
        return client;
    }

    public IStateStreamTransport CreateStateStream() => new WebSocketStateStreamTransport(BaseAddress, EffectiveToken);

    public StateStreamClient CreateStateStreamClient(Action<StateStreamOptionsBuilder>? configure = null)
    {
        var b = new StateStreamOptionsBuilder();
        configure?.Invoke(b);
        return new StateStreamClient(new StateStreamOptions
        {
            BaseUri = BaseAddress,
            Token = EffectiveToken,
            RequestFullSnapshot = b.RequestFullSnapshot,
            EventContext = b.EventContext,
            TransportFactory = CreateStateStream,
        });
    }
}

public sealed class StateStreamOptionsBuilder
{
    public bool RequestFullSnapshot { get; set; } = true;
    public SynchronizationContext? EventContext { get; set; }
}
