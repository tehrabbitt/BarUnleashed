// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using BarUnleashed.App.Services;
using BarUnleashed.App.Shell;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Capabilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BarUnleashed.App.Pages.Tools;

public sealed record EndpointChoice(ApiEndpointInfo Info, bool Supported)
{
    public string Method => Info.Method;
    public string Path => Info.Path;
    public override string ToString() => $"{Info.Method,-6} {Info.Path}";
}

public sealed record ConsoleHistoryItem(string Method, string Path, string? Body, int? Status, long Ms, ConsoleToolViewModel Owner)
{
    public string StatusText => Status?.ToString(CultureInfo.InvariantCulture) ?? "--";
    public bool IsOk => Status is >= 200 and < 300;
    public string Line => $"{Method} {Path}";
    public string MsText => string.Format(CultureInfo.CurrentCulture, ToolsStrings.ConsoleMs, Ms);
}

/// <summary>Raw requests against the connected bar. The API token is attached by the session and never shown.</summary>
public sealed partial class ConsoleToolViewModel : ToolViewModel
{
    public const int MaxShownChars = 200_000;
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public ConsoleToolViewModel(ToolsPageViewModel owner) : base(owner) => RebuildEndpoints();

    public IReadOnlyList<string> Methods { get; } = ["GET", "POST", "PUT", "DELETE"];
    public ObservableCollection<EndpointChoice> Endpoints { get; } = [];
    public ObservableCollection<ConsoleHistoryItem> History { get; } = [];

    [ObservableProperty] public partial string Method { get; set; } = "GET";
    [ObservableProperty] public partial string Path { get; set; } = "/api/version";
    [ObservableProperty] public partial string Body { get; set; } = "";
    [ObservableProperty] public partial EndpointChoice? SelectedEndpoint { get; set; }
    [ObservableProperty] public partial bool IsSending { get; private set; }
    [ObservableProperty] public partial string? ResponseText { get; private set; }
    [ObservableProperty] public partial int? Status { get; private set; }
    [ObservableProperty] public partial string StatusText { get; private set; } = "";
    [ObservableProperty] public partial string ElapsedText { get; private set; } = "";
    [ObservableProperty] public partial string? Note { get; private set; }

    public bool HasResponse => ResponseText is not null;
    public bool IsOk => Status is >= 200 and < 300;
    public bool IsError => HasResponse && !IsOk;
    public bool HasNote => Note is not null;
    public bool HasHistory => History.Count > 0;
    public string? PathProblem => ValidatePath(Path, Method);
    public bool HasPathProblem => PathProblem is not null && Path.Length > 0;
    public bool CanSend => !IsSending && Session.IsConnected && PathProblem is null;

    partial void OnResponseTextChanged(string? value) { OnPropertyChanged(nameof(HasResponse)); OnPropertyChanged(nameof(IsError)); }
    partial void OnStatusChanged(int? value) { OnPropertyChanged(nameof(IsOk)); OnPropertyChanged(nameof(IsError)); }
    partial void OnNoteChanged(string? value) => OnPropertyChanged(nameof(HasNote));
    partial void OnIsSendingChanged(bool value) => OnPropertyChanged(nameof(CanSend));
    partial void OnPathChanged(string value) => RaisePath();
    partial void OnMethodChanged(string value) => RaisePath();

    partial void OnSelectedEndpointChanged(EndpointChoice? value)
    {
        if (value is null) return;
        Method = value.Method;
        Path = value.Path;
    }

    private void RaisePath()
    {
        OnPropertyChanged(nameof(PathProblem));
        OnPropertyChanged(nameof(HasPathProblem));
        OnPropertyChanged(nameof(CanSend));
    }

    internal override void OnConnectionChanged()
    {
        RebuildEndpoints();
        OnPropertyChanged(nameof(CanSend));
    }

    private void RebuildEndpoints()
    {
        var caps = Session.Capabilities;
        Endpoints.Clear();
        foreach (var e in ApiEndpoints.All.Where(e => !e.IsWebSocket))
            Endpoints.Add(new EndpointChoice(e, caps?.Support(e) != EndpointSupport.Unsupported));
    }

    public static string? ValidatePath(string path, string method)
    {
        var p = path.Trim();
        var bare = p.Split('?')[0];
        if (!bare.StartsWith("/api/", StringComparison.Ordinal) || p.Contains("..", StringComparison.Ordinal) || p.Any(c => c <= ' ' || c > '~'))
            return ToolsStrings.ConsoleBadPath;
        if (bare.Contains('{')) return ToolsStrings.ConsoleBadPath;
        var hit = ApiEndpoints.All.FirstOrDefault(e => e.Method == method && e.Path == bare);
        if (hit is { IsUpload: true }) return ToolsStrings.ConsoleNoUpload;
        if (bare == "/api/status/ws") return ToolsStrings.ConsoleNoSocket;
        return null;
    }

    [RelayCommand]
    private async Task SendAsync()
    {
        if (!CanSend || Session.Http is not { } http || Session.Client is not { } client) return;
        var method = Method;
        var path = Path.Trim();
        var body = string.IsNullOrWhiteSpace(Body) || method is "GET" or "DELETE" ? null : Body.Trim();
        if (body is not null)
        {
            try { JsonNode.Parse(body); }
            catch (JsonException ex)
            {
                Dialogs.ShowToast(string.Format(CultureInfo.CurrentCulture, ToolsStrings.ConsoleBadJson, ex.Message), ToastKind.Warning);
                return;
            }
        }
        IsSending = true;
        Note = null;
        var sw = Stopwatch.StartNew();
        try
        {
            var result = await Session.RunAsync<RawReply>(async (c, ct) =>
            {
                using var req = new HttpRequestMessage(new HttpMethod(method), new Uri(c.BaseUri, path));
                if (!string.IsNullOrEmpty(c.ApiToken)) req.Headers.TryAddWithoutValidation("X-API-Token", c.ApiToken);
                if (body is not null) req.Content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue("application/json"));
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseContentRead, timeout.Token);
                var bytes = await resp.Content.ReadAsByteArrayAsync(timeout.Token);
                return new RawReply((int)resp.StatusCode, resp.ReasonPhrase, resp.Content.Headers.ContentType?.MediaType, bytes);
            }, toastErrors: false, Token);
            sw.Stop();
            if (result is null)
            {
                Status = null;
                StatusText = "";
                ResponseText = string.Format(CultureInfo.CurrentCulture, ToolsStrings.ConsoleFailed, Strings.ErrorUnreachable);
            }
            else
            {
                Status = result.Status;
                StatusText = $"{result.Status} {result.Reason ?? ((HttpStatusCode)result.Status).ToString()}";
                var (text, redacted) = Format(result, client.ApiToken);
                ResponseText = text;
                if (redacted) Note = ToolsStrings.ConsoleRedacted;
            }
            ElapsedText = string.Format(CultureInfo.CurrentCulture, ToolsStrings.ConsoleMs, sw.ElapsedMilliseconds);
            History.Insert(0, new ConsoleHistoryItem(method, path, body, result?.Status, sw.ElapsedMilliseconds, this));
            while (History.Count > 50) History.RemoveAt(History.Count - 1);
            OnPropertyChanged(nameof(HasHistory));
        }
        finally
        {
            IsSending = false;
        }
    }

    private sealed record RawReply(int Status, string? Reason, string? MediaType, byte[] Body);

    private static (string Text, bool Redacted) Format(RawReply r, string? token)
    {
        if (r.Body.Length == 0) return ("", false);
        string text;
        if (r.Body.Any(b => b == 0) && r.MediaType is not ("application/json" or "text/plain"))
            return (string.Format(CultureInfo.CurrentCulture, ToolsStrings.ConsoleBinary, r.Body.Length), false);
        text = Encoding.UTF8.GetString(r.Body);
        var redacted = false;
        try
        {
            if (JsonNode.Parse(text) is { } node)
            {
                redacted = Redact(node);
                text = node.ToJsonString(Pretty);
            }
        }
        catch (JsonException) { }
        if (!string.IsNullOrEmpty(token) && text.Contains(token, StringComparison.Ordinal))
        {
            text = text.Replace(token, "••••••", StringComparison.Ordinal);
            redacted = true;
        }
        if (text.Length > MaxShownChars)
            text = text[..MaxShownChars] + "\n" + string.Format(CultureInfo.CurrentCulture, ToolsStrings.ConsoleTruncated, MaxShownChars);
        return (text, redacted);
    }

    /// <summary>Hides values of properties named token or key (minted tokens, access keys).</summary>
    internal static bool Redact(JsonNode node)
    {
        var hit = false;
        switch (node)
        {
            case JsonObject o:
                foreach (var (k, v) in o.ToList())
                {
                    if (v is JsonValue && k.ToLowerInvariant() is "token" or "key" or "api_token" or "access_key" or "password")
                    {
                        o[k] = "••••••";
                        hit = true;
                    }
                    else if (v is not null) hit |= Redact(v);
                }
                break;
            case JsonArray a:
                foreach (var v in a)
                    if (v is not null) hit |= Redact(v);
                break;
        }
        return hit;
    }

    [RelayCommand]
    private void Restore(ConsoleHistoryItem? item)
    {
        if (item is null) return;
        Method = item.Method;
        Path = item.Path;
        Body = item.Body ?? "";
    }

    [RelayCommand]
    private void ClearHistory()
    {
        History.Clear();
        OnPropertyChanged(nameof(HasHistory));
    }

    [RelayCommand]
    private async Task CopyAsync()
    {
        if (ResponseText is { } t && await UiHelpers.CopyTextAsync(t)) Dialogs.ShowToast(ToolsStrings.ConsoleCopied, ToastKind.Success);
    }
}
