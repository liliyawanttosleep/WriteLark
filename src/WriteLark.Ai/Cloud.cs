using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic;
using Anthropic.Exceptions;
using Beta = Anthropic.Models.Beta.Messages;
using Plain = Anthropic.Models.Messages;

namespace WriteLark.Ai;

public enum ApiKind { OpenAiCompatible, Anthropic, Gemini }
public sealed record Provider(string Id, string Name, string BaseUrl, ApiKind Kind, string SuggestedModel = "");
public sealed record CloudConfig(string BaseUrl, string Key, string Model, ApiKind Kind);
public sealed class CloudException(string messageZh, Exception? inner = null) : Exception(messageZh, inner);

/// <summary>
/// Proof that a person clicked. Every cloud call needs one; the code that runs while typing has no way to get one.
/// </summary>
public sealed class UserAction
{
    private UserAction(string what) => What = what;
    public string What { get; }
    /// <summary>Call only from a click or shortcut handler.</summary>
    public static UserAction FromClick(string what) => new(what);
}

public static class Providers
{
    public static readonly IReadOnlyList<Provider> All =
    [
        new("anthropic", "Claude (Anthropic)", "https://api.anthropic.com", ApiKind.Anthropic, "claude-opus-5-6"),
        new("openai", "OpenAI", "https://api.openai.com/v1", ApiKind.OpenAiCompatible),
        new("gemini", "Google Gemini", "https://generativelanguage.googleapis.com", ApiKind.Gemini),
        new("deepseek", "DeepSeek", "https://api.deepseek.com/v1", ApiKind.OpenAiCompatible),
        new("qwen", "通义千问 (阿里云百炼)", "https://dashscope.aliyuncs.com/compatible-mode/v1", ApiKind.OpenAiCompatible),
        new("zhipu", "智谱 GLM", "https://open.bigmodel.cn/api/paas/v4", ApiKind.OpenAiCompatible),
        new("kimi", "Kimi (Moonshot)", "https://api.moonshot.cn/v1", ApiKind.OpenAiCompatible),
        new("openrouter", "OpenRouter", "https://openrouter.ai/api/v1", ApiKind.OpenAiCompatible),
        new("siliconflow", "硅基流动", "https://api.siliconflow.cn/v1", ApiKind.OpenAiCompatible),
        new("ollama", "Ollama（本机）", "http://127.0.0.1:11434/v1", ApiKind.OpenAiCompatible),
        new("lmstudio", "LM Studio（本机）", "http://127.0.0.1:1234/v1", ApiKind.OpenAiCompatible),
    ];

    /// <summary>From the address alone. Nothing is sent.</summary>
    public static ApiKind KindOf(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u)) return ApiKind.OpenAiCompatible;
        if (u.Host.EndsWith("anthropic.com", StringComparison.OrdinalIgnoreCase) || u.AbsolutePath.TrimEnd('/').EndsWith("/anthropic", StringComparison.OrdinalIgnoreCase)) return ApiKind.Anthropic;
        if (u.Host.Equals("generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase) && !u.AbsolutePath.Contains("openai", StringComparison.OrdinalIgnoreCase)) return ApiKind.Gemini;
        return ApiKind.OpenAiCompatible;
    }

    /// <summary>
    /// A guess for the user to confirm. A key is never tried out on several services, because that would hand it to strangers.
    /// Many services share the plain "sk-" form, so that one gives no answer.
    /// </summary>
    public static Provider? GuessFromKey(string key)
    {
        key = key.Trim();
        var id = key.StartsWith("sk-ant-", StringComparison.Ordinal) ? "anthropic" : key.StartsWith("sk-or-", StringComparison.Ordinal) ? "openrouter"
            : key.StartsWith("sk-proj-", StringComparison.Ordinal) || key.StartsWith("sk-svcacct-", StringComparison.Ordinal) ? "openai" : key.StartsWith("AIza", StringComparison.Ordinal) ? "gemini"
            : key.Length > 40 && key.IndexOf('.') == 32 ? "zhipu" : null;
        return All.FirstOrDefault(p => p.Id == id);
    }

    /// <summary>Only https, except for a model that runs on this computer.</summary>
    public static bool IsSafe(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http" && u.IsLoopback);
}

/// <summary>Text generation with the user's own key. Claude through the official SDK, all others through their HTTP API.</summary>
public sealed class Cloud(HttpClient? http = null)
{
    private readonly HttpClient _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(5) };

    public async Task<IReadOnlyList<string>> ModelsAsync(CloudConfig c, UserAction _, CancellationToken ct)
    {
        Guard(c);
        try
        {
            if (c.Kind == ApiKind.Anthropic)
            {
                var ids = new List<string>(); var page = await Claude(c).Models.List(cancellationToken: ct).ConfigureAwait(false);
                await foreach (var m in page.Paginate().WithCancellation(ct).ConfigureAwait(false)) ids.Add(m.ID);
                return ids;
            }
            using var request = new HttpRequestMessage(HttpMethod.Get, c.Kind == ApiKind.Gemini ? Join(c, "v1beta/models?pageSize=200") : Join(c, "models"));
            Authorize(request, c);
            using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            await CheckAsync(response, ct).ConfigureAwait(false);
            var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            return c.Kind == ApiKind.Gemini
                ? json?["models"]?.AsArray().Where(m => m!["supportedGenerationMethods"]?.AsArray().Any(x => (string?)x == "generateContent") != false).Select(m => ((string)m!["name"]!).Replace("models/", "")).ToList() ?? []
                : json?["data"]?.AsArray().Select(m => (string)m!["id"]!).Order().ToList() ?? [];
        }
        catch (Exception e) when (Translate(e, ct) is { } known) { throw known; }
    }

    public async IAsyncEnumerable<string> GenerateAsync(CloudConfig c, UserAction _, string system, string user, int maxTokens, [EnumeratorCancellation] CancellationToken ct)
    {
        Guard(c);
        var parts = c.Kind switch { ApiKind.Anthropic => ClaudeAsync(c, system, user, maxTokens, ct), ApiKind.Gemini => GeminiAsync(c, system, user, maxTokens, ct), _ => OpenAiAsync(c, system, user, maxTokens, ct) };
        await using var e = parts.GetAsyncEnumerator(ct);
        while (true)
        {
            try { if (!await e.MoveNextAsync().ConfigureAwait(false)) break; }
            catch (Exception x) when (Translate(x, ct) is { } known) { throw known; }
            yield return e.Current;
        }
    }

    private static AnthropicClient Claude(CloudConfig c) => new() { ApiKey = c.Key, BaseUrl = c.BaseUrl.TrimEnd('/') };

    private static async IAsyncEnumerable<string> ClaudeAsync(CloudConfig c, string system, string user, int maxTokens, [EnumeratorCancellation] CancellationToken ct)
    {
        var client = Claude(c);
        // Thinking counts towards the limit and cannot be turned off on the newest models: leave room for it.
        var limit = Math.Max(16000, maxTokens * 3);
        // Models whose safety check may decline a harmless text: let the service answer with its fallback model.
        if (c.Model.StartsWith("claude-opus-5", StringComparison.Ordinal) || c.Model.StartsWith("claude-fable-5", StringComparison.Ordinal) || c.Model is "claude-sonnet-5-5" or "claude-sonnet-5-6")
        {
            var request = new Beta.MessageCreateParams { Model = c.Model, MaxTokens = limit, System = system, Betas = ["server-side-fallback-2026-07-01"], Fallbacks = new Beta.Default(), OutputConfig = new Beta.BetaOutputConfig { Effort = Beta.Effort.Low }, Messages = [new Beta.BetaUserMessageParam { Content = user }] };
            await foreach (var e in client.Beta.Messages.CreateStreaming(request, ct).ConfigureAwait(false))
            {
                if (e.TryPickContentBlockDelta(out var d) && d.Delta.TryPickText(out var t)) yield return t.Text;
                else if (e.TryPickDelta(out var end) && end.Delta.StopReason == "refusal") throw new CloudException("模型拒绝处理这段文字");
            }
            yield break;
        }
        await foreach (var e in client.Messages.CreateStreaming(new Plain.MessageCreateParams { Model = c.Model, MaxTokens = limit, System = system, Messages = [new Plain.UserMessageParam { Content = user }] }, ct).ConfigureAwait(false))
        {
            if (e.TryPickContentBlockDelta(out var d) && d.Delta.TryPickText(out var t)) yield return t.Text;
            else if (e.TryPickDelta(out var end) && end.Delta.StopReason == "refusal") throw new CloudException("模型拒绝处理这段文字");
        }
    }

    private async IAsyncEnumerable<string> OpenAiAsync(CloudConfig c, string system, string user, int maxTokens, [EnumeratorCancellation] CancellationToken ct)
    {
        // No max_tokens: its name differs between services, and reasoning models count their thinking.
        var body = new JsonObject { ["model"] = c.Model, ["stream"] = true, ["messages"] = new JsonArray(new JsonObject { ["role"] = "system", ["content"] = system }, new JsonObject { ["role"] = "user", ["content"] = user }) };
        await foreach (var n in PostAsync(c, Join(c, "chat/completions"), body, ct).ConfigureAwait(false))
            if (n["choices"] is JsonArray { Count: > 0 } choices && (string?)choices[0]?["delta"]?["content"] is { Length: > 0 } text) yield return text;
    }

    private async IAsyncEnumerable<string> GeminiAsync(CloudConfig c, string system, string user, int maxTokens, [EnumeratorCancellation] CancellationToken ct)
    {
        var body = new JsonObject { ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = system }) }, ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = user }) }) };
        await foreach (var n in PostAsync(c, Join(c, $"v1beta/models/{Uri.EscapeDataString(c.Model)}:streamGenerateContent?alt=sse"), body, ct).ConfigureAwait(false))
            foreach (var part in n["candidates"]?[0]?["content"]?["parts"] as JsonArray ?? [])
                if (part?["thought"]?.GetValueKind() != JsonValueKind.True && (string?)part?["text"] is { Length: > 0 } text) yield return text;
    }

    private async IAsyncEnumerable<JsonNode> PostAsync(CloudConfig c, string url, JsonObject body, [EnumeratorCancellation] CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        Authorize(request, c);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        await CheckAsync(response, ct).ConfigureAwait(false);
        await foreach (var n in Sse.ReadAsync(response, ct).ConfigureAwait(false)) yield return n;
    }

    private static string Join(CloudConfig c, string path) => c.BaseUrl.TrimEnd('/') + "/" + path;
    private static void Guard(CloudConfig c) { if (!Providers.IsSafe(c.BaseUrl)) throw new CloudException("接口地址要以 https:// 开头（本机地址除外）"); }
    private static void Authorize(HttpRequestMessage r, CloudConfig c)
    {
        if (c.Key.Length == 0) return;
        // Header, not "?key=": addresses end up in logs.
        if (c.Kind == ApiKind.Gemini) r.Headers.TryAddWithoutValidation("x-goog-api-key", c.Key); else r.Headers.TryAddWithoutValidation("Authorization", "Bearer " + c.Key);
    }

    private static async Task CheckAsync(HttpResponseMessage r, CancellationToken ct)
    {
        if (r.IsSuccessStatusCode) return;
        var body = await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false); string? detail = null;
        try { var n = JsonNode.Parse(body); if (n is JsonArray { Count: > 0 } a) n = a[0]; detail = (string?)(n?["error"] is JsonObject o ? o["message"] : n?["message"]); } catch (Exception e) when (e is JsonException or InvalidOperationException) { }
        throw new CloudException(Say(r.StatusCode) + (string.IsNullOrWhiteSpace(detail) ? "" : "：" + (detail.Length > 160 ? detail[..160] : detail)));
    }

    private static string Say(HttpStatusCode code) => (int)code switch
    {
        400 => "服务不接受这个请求，可能是模型名不对", 401 => "密钥无效或已过期", 402 => "账户余额不足", 403 => "这个密钥没有权限", 404 => "找不到模型或接口地址", 429 => "请求太频繁或额度用完，稍后再试", >= 500 => "服务暂时出错，稍后再试", var n => $"服务返回错误 {n}"
    };

    private static CloudException? Translate(Exception e, CancellationToken ct) => e switch
    {
        CloudException known => known,
        AnthropicUnauthorizedException => new(Say(HttpStatusCode.Unauthorized), e),
        AnthropicForbiddenException => new(Say(HttpStatusCode.Forbidden), e),
        AnthropicNotFoundException => new(Say(HttpStatusCode.NotFound), e),
        AnthropicRateLimitException => new(Say(HttpStatusCode.TooManyRequests), e),
        AnthropicBadRequestException => new(Say(HttpStatusCode.BadRequest), e),
        Anthropic5xxException => new(Say(HttpStatusCode.InternalServerError), e),
        AnthropicApiException => new("Claude 服务返回错误", e),
        HttpRequestException or AnthropicIOException => new("连不上服务，检查网络或接口地址", e),
        OperationCanceledException when !ct.IsCancellationRequested => new("服务没有及时回应", e),
        JsonException or IOException or InvalidOperationException => new("看不懂服务的回答，接口类型可能选错了", e),
        _ => null
    };
}
