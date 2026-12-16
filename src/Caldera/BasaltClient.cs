using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace Caldera;

public enum EngineState { Stopped, Starting, Loading, Ready, Busy, Unloaded, Stopping, Error }

public sealed record ApiResult(int Status, JsonNode? Body, string? Error)
{
    public bool Ok => Status is >= 200 and < 300;

    /// <summary>The native error message when one is present, else a short HTTP description.</summary>
    public string Message => J.Str(Body, "error", "message") ?? J.Str(Body, "reason") ?? Error ?? $"HTTP {Status}";
}

/// <summary>Direct loopback calls to the native Basalt API (no system proxy, Bearer auth, bounded timeouts).</summary>
public sealed class BasaltClient : IDisposable
{
    readonly HttpClient _http;

    public BasaltClient(int port, string key)
    {
        _http = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false, AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(2),
            RequestHeaderEncodingSelector = (_, _) => Encoding.UTF8, // Basalt accepts keys beyond ASCII
        })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}"),
            Timeout = Timeout.InfiniteTimeSpan, // each call passes its own bound
        };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
    }

    public Task<ApiResult> GetAsync(string path, TimeSpan timeout, CancellationToken ct = default) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Get, path), timeout, ct);

    public Task<ApiResult> PostAsync(string path, string json, TimeSpan timeout, CancellationToken ct = default) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(json, Encoding.UTF8, "application/json") }, timeout, ct);

    async Task<ApiResult> SendAsync(HttpRequestMessage req, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            using var resp = await _http.SendAsync(req, cts.Token).ConfigureAwait(false);
            var json = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
            JsonNode? body = null;
            try { body = JsonNode.Parse(json); } catch (System.Text.Json.JsonException) { } // empty or not JSON
            return new ApiResult((int)resp.StatusCode, body, resp.StatusCode == HttpStatusCode.Unauthorized ? "The API key was refused." : null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new ApiResult(0, null, "Timed out."); }
        catch (HttpRequestException e) { return new ApiResult(0, null, e.Message); }
        finally { req.Dispose(); }
    }

    /// <summary>
    /// The levels that really differ, lowest first. Basalt accepts aliases (Qwen4 runs medium as high), so this asks it to render
    /// a prompt for each level, without generating or loading the model. Null if it cannot.
    /// </summary>
    public async Task<List<string>?> DistinctEffortsAsync(string model, IReadOnlyList<string> reported, CancellationToken ct)
    {
        var rendered = new List<(string, string)>();
        foreach (var effort in reported.Count > 1 ? reported : [])
        {
            var body = new JsonObject { ["model"] = model, ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "Hi" }), ["reasoning_effort"] = effort };
            var r = await PostAsync("/apply-template", body.ToJsonString(), TimeSpan.FromSeconds(5), ct);
            if (!r.Ok || J.Str(r.Body, "prompt") is not { } prompt) return null;
            rendered.Add((effort, prompt));
        }
        return rendered.Count == 0 ? [.. reported] : Distinct(rendered);
    }

    /// <summary>Keeps the first, highest name of each group that renders the same prompt; returns them lowest first.</summary>
    public static List<string> Distinct(IEnumerable<(string Effort, string Prompt)> highestFirst) =>
        highestFirst.DistinctBy(x => x.Prompt).Select(x => x.Effort).Reverse().ToList();

    /// <summary>
    /// Streams a chat completion; each SSE data chunk goes to onChunk on the caller's context. No overall time limit: cancel to stop.
    /// Returns an error message, or null when the stream finished.
    /// </summary>
    public async Task<string?> StreamAsync(string path, string json, Action<JsonNode> onChunk, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode)
            {
                JsonNode? err = null;
                try { err = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct)); } catch (System.Text.Json.JsonException) { }
                return new ApiResult((int)resp.StatusCode, err, null).Message;
            }
            using var reader = new StreamReader(await resp.Content.ReadAsStreamAsync(ct), Encoding.UTF8);
            while (await reader.ReadLineAsync(ct) is { } line)
            {
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue; // blank lines and ": keep-alive" comments
                var data = line[5..].Trim();
                if (data == "[DONE]") return null;
                JsonNode? chunk;
                try { chunk = JsonNode.Parse(data); } catch (System.Text.Json.JsonException) { continue; }
                if (J.At(chunk, "error") is not null) return new ApiResult(0, chunk, "Basalt reported an error.").Message;
                if (chunk is not null) onChunk(chunk);
            }
            return "Basalt closed the connection before the reply finished.";
        }
        catch (Exception e) when (e is HttpRequestException or IOException) { ct.ThrowIfCancellationRequested(); return e.Message; }
    }

    public void Dispose() => _http.Dispose();
}

/// <summary>Null-tolerant JSON access: missing or model-specific fields simply come back null.</summary>
public static class J
{
    public static JsonNode? At(JsonNode? n, params object[] path)
    {
        foreach (var p in path)
        {
            n = p switch
            {
                string key when n is JsonObject o => o[key],
                int i when n is JsonArray a && i >= 0 && i < a.Count => a[i],
                _ => null,
            };
            if (n is null) return null;
        }
        return n;
    }

    public static double? Num(JsonNode? n, params object[] path) =>
        At(n, path) is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? d : null;

    public static string? Str(JsonNode? n, params object[] path) =>
        At(n, path) is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    public static bool? Bool(JsonNode? n, params object[] path) =>
        At(n, path) is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;

    public static double?[] Series(JsonNode? n, params object[] path) =>
        At(n, path) is JsonArray a ? a.Select(x => x is JsonValue v && v.TryGetValue<double>(out var d) ? d : (double?)null).ToArray() : [];
}

/// <summary>The fields Caldera shows from one native /metrics snapshot.</summary>
public sealed class Snapshot
{
    public required JsonNode Raw { get; init; }
    public string? LiveState => J.Str(Raw, "live", "state");
    public double? LoadPercent => J.Num(Raw, "live", "load", "percent");
    public string? ModelId => J.Str(Raw, "models", 0, "id") ?? J.Str(Raw, "engine", "model");
    /// <summary>The model's name without its file ending, for display only; requests need the full identifier.</summary>
    public static string ShortName(string? id) => id is null ? "model" : id.EndsWith(".basalt", StringComparison.OrdinalIgnoreCase) ? id[..^7] : id;

    /// <summary>Reasoning efforts the model accepts, as reported: highest first, then "none" (thinking off). Some are aliases of each other.</summary>
    public IReadOnlyList<string> Efforts =>
        (J.At(Raw, "models", 0, "reasoning", "supported_efforts") as JsonArray)?.Select(e => e?.ToString() ?? "").Where(e => e.Length > 0).ToList() ?? [];

    /// <summary>The level a request gets that names none. Like the KV types, it is reported since Basalt 0.8.0.</summary>
    public string? DefaultEffort => J.Str(Raw, "models", 0, "reasoning", "default_effort");
    public IReadOnlyList<string> KvTypes =>
        (J.At(Raw, "models", 0, "kv", "supported") as JsonArray)?.Select(e => e?.ToString() ?? "").Where(e => e.Length > 0).ToList() ?? [];
    public string? DefaultKv => J.Str(Raw, "models", 0, "kv", "default");

    /// <summary>Drop-down choices for a model's levels.</summary>
    public static IEnumerable<Option> EffortOptions(IEnumerable<string> levels, string? normal = null) =>
        levels.Select(e => new Option(EffortLabel(e), e)).Prepend(new Option(string.IsNullOrEmpty(normal) ? "Default" : $"Default ({EffortLabel(normal)})", null));
    public static string EffortLabel(string effort) => effort switch { "none" => "Off", "xhigh" => "Extra high", _ => char.ToUpperInvariant(effort[0]) + effort[1..] };

    public double? MaxContext => J.Num(Raw, "engine", "max_context");

    public double? GpuUtil => J.Num(Raw, "hardware", "gpus", 0, "util");
    public double? VramUsed => J.Num(Raw, "hardware", "gpus", 0, "mem_used");
    public double? VramTotal => J.Num(Raw, "hardware", "gpus", 0, "mem_total");
    public double? GpuTemp => J.Num(Raw, "hardware", "gpus", 0, "temp");
    public double? GpuPower => J.Num(Raw, "hardware", "gpus", 0, "power");
    public double? Cpu => J.Num(Raw, "hardware", "cpu");
    public double? RamUsed => J.Num(Raw, "hardware", "ram_used");
    public double? RamTotal => J.Num(Raw, "hardware", "ram_total");
    public string? GpuName => J.Str(Raw, "hardware_static", "gpus", 0, "name");
    public string? Driver => J.Str(Raw, "hardware_static", "driver");

    public double? LiveTokS => J.Num(Raw, "live", "tok_s");
    public double? LivePrefill => J.Num(Raw, "live", "prefill_tok_s_mean");
    public double? Active => J.Num(Raw, "live", "slots", "active");
    public double? Queued => J.Num(Raw, "live", "queued");
    public string? Phase => J.Str(Raw, "live", "phase");
    public double? PromptTokens => J.Num(Raw, "live", "prompt_tokens");
    public double? Generated => J.Num(Raw, "live", "generated");

    /// <summary>Most recent finished request (native order is newest last or first; pick by time).</summary>
    public JsonNode? LastRequest => field ??= (J.At(Raw, "requests") as JsonArray)?.MaxBy(r => J.Num(r, "time") ?? 0);

    public double? TotalRequests => J.Num(Raw, "totals", "requests");
    public double? TotalPrompt => J.Num(Raw, "totals", "prompt");
    public double? TotalWritten => J.Num(Raw, "totals", "written");
    public double? TotalsSince => J.Num(Raw, "totals", "since");

    public double?[] HistGpuUtil => J.Series(Raw, "history", "gpus", 0, "util");
    public double?[] HistVram => J.Series(Raw, "history", "gpus", 0, "mem_used");
    public double?[] HistTokS => J.Series(Raw, "history", "tok_s");
    public double?[] HistPrefill => J.Series(Raw, "history", "prefill_tok_s_mean");

    public EngineState State => LiveState switch
    {
        "loading" => EngineState.Loading,
        "reading" or "generating" => EngineState.Busy,
        "unloaded" or "asleep" => EngineState.Unloaded,
        _ => EngineState.Ready,
    };
}
