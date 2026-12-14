// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using System.Security.Cryptography;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Models;
using BarUnleashed.Link.Discovery;

namespace BarUnleashed.App.Pages.Lan;

public enum LanConnectOutcome { Connected, NeedsSecret, Locked, WrongSecret, Unreachable, Failed }

public sealed record LanConnectResult(LanConnectOutcome Outcome, DeviceEndpoint? Endpoint = null, string? Detail = null, bool TokenSaved = false, bool IsOpen = false);

public enum PairStep { Access, Token, Reach }

public enum UsbPairOutcome { Paired, NeedsKey, NotOnWifi, NotReachable, Failed }

public sealed record UsbPairResult(UsbPairOutcome Outcome, DeviceEndpoint? LanEndpoint = null, Uri? LanAddress = null, bool TokenSaved = false, string? Detail = null);

public delegate IBusyBarClient LanClientFactory(Uri baseUri, string? token);

/// <summary>Pairing logic without UI: connect to a bar over the LAN with a key or token, and pair this PC over USB.</summary>
public sealed class LanPairing(LanTokenBook tokens, LanClientFactory? clientFactory = null)
{
    private static readonly HttpClient SharedHttp = new(new SocketsHttpHandler
    {
        UseProxy = false,
        ConnectTimeout = TimeSpan.FromSeconds(3),
        PooledConnectionLifetime = TimeSpan.FromMinutes(1),
    }) { Timeout = Timeout.InfiniteTimeSpan };

    public LanTokenBook Tokens { get; } = tokens;

    public static string PcTokenName
    {
        get
        {
            var name = "BarUnleashed on " + Environment.MachineName;
            return name.Length > 48 ? name[..48] : name;
        }
    }

    public static string GenerateKey(int length = AccessKeys.MaxLength) =>
        new(Enumerable.Range(0, length).Select(_ => (char)('0' + RandomNumberGenerator.GetInt32(10))).ToArray());

    public IBusyBarClient CreateClient(Uri baseUri, string? token) =>
        clientFactory?.Invoke(baseUri, token) ?? new BusyBarClient(SharedHttp, baseUri, string.IsNullOrEmpty(token) ? null : token,
            new BusyBarClientOptions { RequestTimeout = TimeSpan.FromSeconds(6), OverloadRetryCount = 1 });

    public static bool IsUnreachable(Exception ex) =>
        ex is BusyBarConnectionException or BusyBarTimeoutException or HttpRequestException
        || (ex is OperationCanceledException && ex.InnerException is TimeoutException);

    /// <summary>Reads the access mode without credentials. Null when the bar cannot be reached.</summary>
    public async Task<HttpAccessInfo?> GetAccessAsync(Uri baseUri, CancellationToken ct)
    {
        try { return await CreateClient(baseUri, null).Access.GetAsync(ct); }
        catch (Exception ex) when (IsUnreachable(ex)) { return null; }
    }

    /// <summary>
    /// Connects to a bar over the LAN. <paramref name="secret"/> is the access key or a minted token. With the access key
    /// a token named after this PC is minted, so the key itself is not kept.
    /// </summary>
    public async Task<LanConnectResult> ConnectAsync(Uri baseUri, string? secret, CancellationToken ct = default)
    {
        try
        {
            var access = await CreateClient(baseUri, null).Access.GetAsync(ct);
            switch (access.Mode)
            {
                case AccessMode.Disabled:
                    return new LanConnectResult(LanConnectOutcome.Locked);
                case AccessMode.Enabled:
                {
                    var dev = await CreateClient(baseUri, null).System.GetDeviceAsync(ct);
                    return new LanConnectResult(LanConnectOutcome.Connected, Endpoint(baseUri, null, dev), IsOpen: true);
                }
            }
            if (string.IsNullOrWhiteSpace(secret)) return new LanConnectResult(LanConnectOutcome.NeedsSecret);
            secret = secret.Trim();

            var authed = CreateClient(baseUri, secret);
            StatusDevice device;
            try { device = await authed.System.GetDeviceAsync(ct); }
            catch (BusyBarForbiddenException) { return new LanConnectResult(LanConnectOutcome.WrongSecret); }

            var serial = device.SerialNumber;
            var token = secret;
            var shortId = secret.Length >= 8 ? secret[..8] : null;
            try
            {
                if (Tokens.ShortId(serial) is { } old && !string.Equals(old, shortId, StringComparison.Ordinal))
                {
                    try { await authed.Access.RevokeTokenAsync(old, ct); }
                    catch (BusyBarApiException) { }
                }
                var minted = await authed.Access.CreateTokenAsync(PcTokenName, ct);
                if (!string.IsNullOrEmpty(minted.Token))
                {
                    token = minted.Token;
                    shortId = minted.ShortId;
                }
            }
            catch (BusyBarForbiddenException) { }
            catch (BusyBarApiException ex) when (ex.StatusCode == HttpStatusCode.BadRequest) { }

            var saved = !string.IsNullOrWhiteSpace(serial) && Tokens.Save(serial, device.UsbMac, token, shortId);
            return new LanConnectResult(LanConnectOutcome.Connected, Endpoint(baseUri, token, device), TokenSaved: saved);
        }
        catch (Exception ex) when (IsUnreachable(ex))
        {
            return new LanConnectResult(LanConnectOutcome.Unreachable, Detail: ex.Message);
        }
        catch (BusyBarForbiddenException)
        {
            return new LanConnectResult(LanConnectOutcome.WrongSecret);
        }
        catch (BusyBarApiException ex)
        {
            return new LanConnectResult(LanConnectOutcome.Failed, Detail: ex.Error ?? ex.Message);
        }
    }

    /// <summary>
    /// Pairs this PC over USB: switches access to key mode (with <paramref name="newKey"/> when it is not already),
    /// mints a token named after the PC, stores it, then checks the bar answers with it on its Wi-Fi address.
    /// </summary>
    public async Task<UsbPairResult> PairOverUsbAsync(IBusyBarClient usb, bool tokensSupported, string? newKey,
        Func<WifiStatus, Uri?> lanAddressOf, IProgress<PairStep>? progress = null, CancellationToken ct = default)
    {
        var stage = "reading the bar's details";
        try
        {
            progress?.Report(PairStep.Access);
            var device = await usb.System.GetDeviceAsync(ct);
            var serial = device.SerialNumber;
            if (string.IsNullOrWhiteSpace(serial)) return new UsbPairResult(UsbPairOutcome.Failed, Detail: "The bar did not report a serial number.");
            var access = await usb.Access.GetAsync(ct);
            if (access.Mode != AccessMode.Key)
            {
                if (!AccessKeys.IsValidKey(newKey)) return new UsbPairResult(UsbPairOutcome.NeedsKey);
                stage = "setting the access password";
                await usb.Access.SetAsync(AccessMode.Key, newKey, ct);
            }

            progress?.Report(PairStep.Token);
            string token;
            string? shortId;
            if (tokensSupported)
            {
                if (Tokens.ShortId(serial) is { } old)
                {
                    try { await usb.Access.RevokeTokenAsync(old, ct); }
                    catch (BusyBarApiException) { }
                }
                stage = "creating a token for this PC";
                var minted = await usb.Access.CreateTokenAsync(PcTokenName, ct);
                token = minted.Token ?? "";
                shortId = minted.ShortId;
                if (token.Length == 0) return new UsbPairResult(UsbPairOutcome.Failed, Detail: "The bar did not return a token.");
            }
            else
            {
                if (!AccessKeys.IsValidKey(newKey)) return new UsbPairResult(UsbPairOutcome.NeedsKey);
                token = newKey!;
                shortId = null;
            }
            var saved = Tokens.Save(serial, device.UsbMac, token, shortId);

            progress?.Report(PairStep.Reach);
            stage = "checking the bar's Wi-Fi";
            var wifi = await usb.Wifi.GetStatusAsync(ct);
            if (wifi.State != WifiState.Connected) return new UsbPairResult(UsbPairOutcome.NotOnWifi, TokenSaved: saved);
            var address = lanAddressOf(wifi);
            if (address is null) return new UsbPairResult(UsbPairOutcome.NotOnWifi, TokenSaved: saved);
            stage = "reaching the bar over Wi-Fi";
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                var seen = await CreateClient(address, token).System.GetDeviceAsync(timeout.Token);
                if (!string.Equals(seen.SerialNumber, serial, StringComparison.OrdinalIgnoreCase))
                    return new UsbPairResult(UsbPairOutcome.NotReachable, LanAddress: address, TokenSaved: saved, Detail: "Another bar answered at this address.");
                return new UsbPairResult(UsbPairOutcome.Paired, Endpoint(address, token, seen), address, saved);
            }
            catch (Exception ex) when (IsUnreachable(ex) || ex is OperationCanceledException && !ct.IsCancellationRequested)
            {
                return new UsbPairResult(UsbPairOutcome.NotReachable, LanAddress: address, TokenSaved: saved, Detail: ex.Message);
            }
            catch (BusyBarForbiddenException)
            {
                return new UsbPairResult(UsbPairOutcome.NotReachable, LanAddress: address, TokenSaved: saved, Detail: "The bar refused the new token over Wi-Fi.");
            }
        }
        catch (BusyBarApiException ex)
        {
            return new UsbPairResult(UsbPairOutcome.Failed, Detail: $"{ex.Error ?? ex.Message} while {stage}");
        }
        catch (Exception ex) when (IsUnreachable(ex))
        {
            return new UsbPairResult(UsbPairOutcome.Failed, Detail: $"{ex.Message} while {stage}");
        }
    }

    public static Uri? DefaultLanAddress(WifiStatus wifi) =>
        wifi.IpConfig?.Address is { Length: > 0 } a && EndpointValidator.Parse(a) is { IsValid: true, BaseUri: { } u } ? u : null;

    private static DeviceEndpoint Endpoint(Uri baseUri, string? token, StatusDevice device) =>
        new(baseUri, TransportKind.Lan)
        {
            Token = token,
            SerialNumber = device.SerialNumber,
            UsbMac = MacAddressText.Normalize(device.UsbMac),
            LastSeen = DateTimeOffset.UtcNow,
        };
}
