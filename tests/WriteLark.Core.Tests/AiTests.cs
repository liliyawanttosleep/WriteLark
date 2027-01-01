using System.Net;
using System.Reflection;
using System.Text;
using WriteLark.Ai;
using WriteLark.Contracts;
using WriteLark.Core;

namespace WriteLark.Tests;

/// <summary>Stands in for every cloud service: records requests, answers like the real protocol. No key, no network.</summary>
public sealed class FakeService : HttpMessageHandler
{
    public readonly List<(string Url, string Auth, string Body)> Seen = [];
    public Func<HttpRequestMessage, HttpResponseMessage>? Answer;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
    {
        Seen.Add((r.RequestUri!.ToString(), string.Join(";", r.Headers.Select(h => h.Key + "=" + string.Join(",", h.Value))), r.Content is null ? "" : await r.Content.ReadAsStringAsync(ct)));
        return Answer!(r);
    }
    public static HttpResponseMessage Text(string s, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(s, Encoding.UTF8, "text/event-stream") };
}

public class CloudTests
{
    private static readonly UserAction Click = UserAction.FromClick("test");
    private static async Task<string> All(IAsyncEnumerable<string> parts) { var s = ""; await foreach (var p in parts) s += p; return s; }

    [Theory]
    [InlineData("https://api.anthropic.com", ApiKind.Anthropic)] [InlineData("https://api.deepseek.com/anthropic", ApiKind.Anthropic)] [InlineData("https://generativelanguage.googleapis.com", ApiKind.Gemini)]
    [InlineData("https://generativelanguage.googleapis.com/v1beta/openai", ApiKind.OpenAiCompatible)] [InlineData("https://dashscope.aliyuncs.com/compatible-mode/v1", ApiKind.OpenAiCompatible)] [InlineData("https://my-proxy.example/v1", ApiKind.OpenAiCompatible)]
    public void Kind_from_address(string url, ApiKind kind) => Assert.Equal(kind, Providers.KindOf(url));

    [Theory] [InlineData("sk-ant-abc", "anthropic")] [InlineData("sk-or-v1-abc", "openrouter")] [InlineData("AIzaSyX", "gemini")] [InlineData("sk-proj-abc", "openai")] [InlineData("sk-0123456789abcdef", null)]
    public void Key_prefix_is_only_a_guess(string key, string? id) => Assert.Equal(id, Providers.GuessFromKey(key)?.Id);

    [Fact] public async Task OpenAi_compatible_stream()
    {
        var f = new FakeService { Answer = _ => FakeService.Text("data: {\"choices\":[{\"delta\":{\"content\":\"Hel\"}}]}\n\ndata: {\"choices\":[{\"delta\":{\"content\":\"lo\"}}]}\n\ndata: {\"choices\":[],\"usage\":{}}\n\ndata: [DONE]\n\n") };
        Assert.Equal("Hello", await All(new Cloud(new HttpClient(f)).GenerateAsync(new("https://x.example/v1/", "k1", "m", ApiKind.OpenAiCompatible), Click, "s", "u", 100, default)));
        Assert.Equal("https://x.example/v1/chat/completions", f.Seen[0].Url); Assert.Contains("Bearer k1", f.Seen[0].Auth);
    }

    [Fact] public async Task Gemini_stream_keeps_the_key_out_of_the_address()
    {
        var f = new FakeService { Answer = _ => FakeService.Text("data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"hidden\",\"thought\":true},{\"text\":\"Hi\"}]}}]}\n\n") };
        Assert.Equal("Hi", await All(new Cloud(new HttpClient(f)).GenerateAsync(new("https://generativelanguage.googleapis.com", "k2", "gemini-x", ApiKind.Gemini), Click, "s", "u", 100, default)));
        Assert.DoesNotContain("k2", f.Seen[0].Url); Assert.Contains("x-goog-api-key=k2", f.Seen[0].Auth);
    }

    [Fact] public async Task Errors_are_chinese_and_never_show_the_key()
    {
        var f = new FakeService { Answer = _ => FakeService.Text("{\"error\":{\"message\":\"bad key\"}}", HttpStatusCode.Unauthorized) };
        var e = await Assert.ThrowsAsync<CloudException>(() => new Cloud(new HttpClient(f)).ModelsAsync(new("https://x.example/v1", "secret-key", "", ApiKind.OpenAiCompatible), Click, default));
        Assert.Contains("密钥无效", e.Message); Assert.DoesNotContain("secret-key", e.ToString());
    }

    [Fact] public async Task Plain_http_is_refused_except_on_this_computer()
    {
        await Assert.ThrowsAsync<CloudException>(() => new Cloud(new HttpClient(new FakeService())).ModelsAsync(new("http://evil.example/v1", "k", "", ApiKind.OpenAiCompatible), Click, default));
        Assert.True(Providers.IsSafe("http://127.0.0.1:11434/v1"));
    }

    [Fact] public async Task Checking_and_completing_never_reach_the_cloud()
    {
        var f = new FakeService { Answer = _ => throw new InvalidOperationException("cloud was called") }; var cloud = new Cloud(new HttpClient(f));
        await using var local = new LocalModel("missing.exe", () => null);
        var a = new Assistant(local, cloud, () => new("https://x.example/v1", "k", "m", ApiKind.OpenAiCompatible));
        Assert.Equal("", await a.CompleteAsync("I am writing to ask whether", "", new Tone(WritingMode.Email, 40), default));
        await using var harper = new HarperClient(Path.Combine(Repo.Root, "data/downloads/x-harper/harper-ls.exe"), ChildProcesses.Add);
        await new Checker(harper, Repo.Book, new SkipTracker(), local).CheckAsync("He go home.", new(), new Tone(WritingMode.General, 50), true);
        Assert.Empty(f.Seen);
    }

    [Fact] public void Every_public_way_into_the_cloud_asks_for_a_click()
    {
        foreach (var m in typeof(Cloud).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)) Assert.Contains(m.GetParameters(), p => p.ParameterType == typeof(UserAction));
        Assert.Empty(typeof(UserAction).GetConstructors());
    }

    [Theory] [InlineData(true)] [InlineData(false)] public async Task Local_model_steps_in_only_when_allowed(bool allowed)
    {
        using var server = new HttpListener(); var port = Random.Shared.Next(20000, 40000); server.Prefixes.Add($"http://127.0.0.1:{port}/"); server.Start();
        _ = Task.Run(async () => { try { while (true) { var c = await server.GetContextAsync(); var t = c.Request.Url!.AbsolutePath switch { "/health" => "{}", "/props" => "{\"model_path\":\"D:/m/Qwen3-4B-Q4_K_M.gguf\"}", _ => "data: {\"choices\":[{\"delta\":{\"content\":\"We have sold 1,200 units.\"}}]}\n\n" }; await c.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(t)); c.Response.Close(); } } catch (Exception) { } });
        var f = new FakeService { Answer = _ => FakeService.Text("{}", HttpStatusCode.Unauthorized) }; var exe = typeof(AiTests_Marker).Assembly.Location; await using var local = new LocalModel(exe, () => exe) { Shared = $"http://127.0.0.1:{port}" };
        var a = new Assistant(local, new Cloud(new HttpClient(f)), () => new("https://x.example/v1", "k", "m", ApiKind.OpenAiCompatible)) { MayFallBack = () => allowed }; Task<RewriteResult> Go() => a.RewriteAsync(Click, "We was sold 1,200 unit.", "fix", new Tone(WritingMode.Business, 70), null, default);
        if (!allowed) { await Assert.ThrowsAsync<CloudException>(Go); return; }
        var r = await Go(); Assert.Equal("We have sold 1,200 units.", r.Text); Assert.StartsWith("本地模型 Qwen3-4B（API", r.Engine); var asked = f.Seen.Count; await Go(); Assert.Equal(asked, f.Seen.Count);      // left alone for a while
        a.TryServiceAgain(); Assert.Equal("m", a.EngineName);
    }
    private sealed class AiTests_Marker;

    [Fact] public async Task Rewrite_retries_when_a_number_got_lost()
    {
        var n = 0; string Say(string t) => "data: {\"choices\":[{\"delta\":{\"content\":\"" + t + "\"}}]}\n\n";
        var f = new FakeService { Answer = _ => FakeService.Text(Say(n++ == 0 ? "We sold many units." : "We sold 1,200 units.")) }; await using var local = new LocalModel("missing.exe", () => null);
        var r = await new Assistant(local, new Cloud(new HttpClient(f)), () => new("https://x.example/v1", "k", "m", ApiKind.OpenAiCompatible)).RewriteAsync(Click, "We was sold 1,200 unit.", "fix", new Tone(WritingMode.Business, 70), null, default);
        Assert.Equal("We sold 1,200 units.", r.Text); Assert.Empty(r.Lost); Assert.Equal(2, f.Seen.Count);
    }
}
