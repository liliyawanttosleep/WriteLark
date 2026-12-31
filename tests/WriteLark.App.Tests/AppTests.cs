using System.IO.Pipes;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WriteLark.App.Bridge;
using WriteLark.App.Services;
using WriteLark.Contracts;
using WriteLark.NativeHost;

namespace WriteLark.Tests;

/// <summary>An engine with its own empty data folder, and a stand-in for a cloud service on this computer.</summary>
public sealed class Rig : IAsyncDisposable
{
    public readonly string Folder = Path.Combine(AppContext.BaseDirectory, "t-" + Guid.NewGuid().ToString("N")[..8]);
    public readonly Engine Engine; public readonly Api Api; public readonly List<string> Cloud = []; private readonly HttpListener _http = new(); public int Shown;
    public Rig(bool cloud = false)
    {
        var paths = new AppPaths(Folder); Engine = new Engine(paths, new SettingsStore(paths.Settings)); Api = new Api(Engine, () => Shown++);
        if (!cloud) return;
        var port = Random.Shared.Next(20000, 40000); _http.Prefixes.Add($"http://127.0.0.1:{port}/"); _http.Start(); _ = ServeAsync();
        Engine.Settings.Update(s => s with { CloudOn = true, ApiUrl = $"http://127.0.0.1:{port}/v1", ApiModel = "m", ApiKey = SettingsStore.Protect("test-key") });
    }
    private async Task ServeAsync()
    {
        while (_http.IsListening)
        {
            HttpListenerContext c; try { c = await _http.GetContextAsync(); } catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; }
            using (var r = new StreamReader(c.Request.InputStream)) lock (Cloud) Cloud.Add(r.ReadToEnd());
            var body = Encoding.UTF8.GetBytes("data: {\"choices\":[{\"delta\":{\"content\":\"She goes home. || 她回家。\"}}]}\n\ndata: [DONE]\n\n"); c.Response.ContentType = "text/event-stream"; c.Response.OutputStream.Write(body); c.Response.Close();
        }
    }
    public async Task<JsonObject> Ask(string json) => JsonSerializer.SerializeToNode(await Api.HandleAsync(JsonNode.Parse(json)!.AsObject(), default), WlJson.Options)!.AsObject();
    public async ValueTask DisposeAsync() { if (_http.IsListening) _http.Close(); await Engine.DisposeAsync(); try { Directory.Delete(Folder, true); } catch (IOException) { } }
}

public class ToneChoiceTests
{
    private static readonly FieldContext Mail = new(Host: "mail.google.com/mail", Title: "Inbox", DocId: "a");
    private const string Text = "Dear Mr. Smith,\nI am writing to enquire about the invoice. Please find the attached contract.\nYours sincerely,\nLi";
    [Fact] public async Task Automatic_then_program_then_place_then_automatic_again()
    {
        await using var r = new Rig(); var e = r.Engine; Assert.True(e.ToneFor(Text, Mail).Auto);
        e.SetTone(null, WritingMode.Chat, 10); var t = e.ToneFor(Text, Mail); Assert.Equal((WritingMode.Chat, 10, false), (t.Mode, t.Level, t.Auto));
        e.SetTone("mail.google.com", WritingMode.Academic, 90); Assert.Equal(WritingMode.Academic, e.ToneFor(Text, Mail).Mode); Assert.Equal(WritingMode.Chat, e.ToneFor(Text, Mail with { Host = "x.com" }).Mode);
        e.SetTone("mail.google.com", null, null); e.SetTone(null, null, null); Assert.True(e.ToneFor(Text, Mail).Auto);
    }
    [Fact] public async Task Only_the_slider_moved_keeps_the_guessed_scene() { await using var r = new Rig(); var guess = r.Engine.ToneFor(Text, Mail); r.Engine.SetTone(null, null, 12); var t = r.Engine.ToneFor(Text, Mail); Assert.Equal((guess.Mode, 12), (t.Mode, t.Level)); }
    [Fact] public async Task Choices_and_words_survive_a_restart() { await using var r = new Rig(); r.Engine.SetTone(null, WritingMode.Job, 85); r.Engine.Learn("Zorbly"); var again = new SettingsStore(Path.Combine(r.Folder, "settings.json")).Current; Assert.Equal((WritingMode.Job, 85), (again.Mode, again.Level)); Assert.Contains("Zorbly", again.Words); }
}

public class CloudGateTests
{
    [Fact] public async Task Typing_never_reaches_the_cloud_and_a_click_does()
    {
        await using var r = new Rig(cloud: true); const string field = "\"context\":{\"host\":\"example.com\",\"nearby\":\"SECRET PAGE TEXT\",\"docId\":\"d\"}";
        foreach (var deep in new[] { "false", "true" }) await r.Ask($$"""{"type":"check","text":"She go home and recieve it.","deep":{{deep}},{{field}}}""");
        await r.Ask($$"""{"type":"complete","before":"Thank you for your letter. I would like to",{{field}}}"""); await r.Ask($$"""{"type":"hello",{{field}}}"""); Assert.Empty(r.Cloud);
        var answer = await r.Ask($$"""{"type":"rewrite","text":"She go home.","goal":"fix",{{field}}}"""); Assert.NotEmpty(r.Cloud); Assert.Contains("goes", answer.ToJsonString());
        r.Cloud.Clear(); await r.Ask($$"""{"type":"next","text":"She goes home.",{{field}}}"""); Assert.Single(r.Cloud); Assert.DoesNotContain("SECRET PAGE", r.Cloud[0]);
        r.Engine.Settings.Update(s => s with { CloudSeesPage = true }); await r.Ask($$"""{"type":"next","text":"She goes home.",{{field}}}"""); Assert.Contains("SECRET PAGE", r.Cloud[1]);
    }
    [Fact] public async Task The_key_is_not_readable_in_the_settings_file() { await using var r = new Rig(cloud: true); Assert.DoesNotContain("test-key", File.ReadAllText(Path.Combine(r.Folder, "settings.json"))); Assert.Equal("test-key", r.Engine.Settings.Cloud()!.Key); }
}

public class ApiTests
{
    [Fact] public async Task Check_ignore_learn_off_and_pause()
    {
        await using var r = new Rig(); const string check = """{"type":"check","text":"I recieve a wierd leter.","context":{"host":"a.com","docId":"d"}}""";
        int Count(JsonObject o) => o["issues"]?.AsArray().Count ?? -1; Assert.Equal(3, Count(await r.Ask(check)));
        await r.Ask("""{"type":"ignore","original":"wierd","rule":"spelling","spelling":true,"context":{"host":"a.com","docId":"d"}}"""); Assert.Equal(2, Count(await r.Ask(check)));
        await r.Ask("""{"type":"learn","word":"leter"}"""); Assert.Equal(1, Count(await r.Ask(check)));
        await r.Ask("""{"type":"restore","context":{"docId":"d"}}"""); Assert.Equal(2, Count(await r.Ask(check)));
        await r.Ask("""{"type":"off","off":true,"context":{"host":"a.com"}}"""); Assert.True((bool)(await r.Ask(check))["off"]!); await r.Ask("""{"type":"off","off":false,"context":{"host":"a.com"}}""");
        await r.Ask("""{"type":"pause","on":true}"""); Assert.True((bool)(await r.Ask(check))["off"]!); await r.Ask("""{"type":"pause","on":false}"""); Assert.Equal(2, Count(await r.Ask(check)));
        await r.Ask("""{"type":"show"}"""); Assert.Equal(1, r.Shown);
    }
    [Fact] public async Task A_newer_check_of_the_same_field_ends_the_older_one()
    {
        await using var r = new Rig(); var c = new FieldContext(DocId: "d"); var text = string.Concat(Enumerable.Repeat("She go home and recieve it. ", 400));
        var old = r.Engine.CheckAsync(text, c, false, default); var now = r.Engine.CheckAsync("She go home.", c, false, default); Assert.NotEmpty((await now).Issues); try { await old; } catch (OperationCanceledException) { }
    }
}

public class BridgeTests
{
    [Fact] public async Task Browser_side_to_program_and_back_through_the_relay()
    {
        await using var r = new Rig(); var name = "WriteLark.Test." + Guid.NewGuid().ToString("N"); await using var server = new BridgeServer(r.Api, name); server.Start();
        await using var toHost = new AnonymousPipeServerStream(PipeDirection.Out); await using var hostIn = new AnonymousPipeClientStream(PipeDirection.In, toHost.ClientSafePipeHandle); await using var fromHost = new AnonymousPipeServerStream(PipeDirection.In); await using var hostOut = new AnonymousPipeClientStream(PipeDirection.Out, fromHost.ClientSafePipeHandle);
        var up = false; var relay = new Relay(hostIn, hostOut, async (_, ct) => { if (!up) return null; var p = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly); await p.ConnectAsync(3000, ct); return p; }); var run = Task.Run(() => relay.RunAsync());
        async Task<JsonObject> Ask(string s) { await BridgeFraming.WriteAsync(toHost, Encoding.UTF8.GetBytes(s), default); return JsonNode.Parse((await BridgeFraming.ReadAsync(fromHost, default))!)!.AsObject(); }
        Assert.Equal("app_not_running", (string?)(await Ask("""{"id":1,"type":"hello"}"""))["error"]);
        up = true; var hello = await Ask("""{"id":2,"type":"hello"}"""); Assert.True((bool)hello["ok"]!); Assert.Equal(2, (int)hello["id"]!); Assert.False((bool)(await Ask("""{"id":3,"type":"nonsense"}"""))["ok"]!);
        r.Engine.Learn("abc"); var push = r.Engine.Paused; server.Push(new { type = "refresh" }); Assert.Equal("refresh", (string?)JsonNode.Parse((await BridgeFraming.ReadAsync(fromHost, default))!)!["type"]);
        toHost.Dispose(); Assert.Equal(RelayResult.BrowserClosed, await run.WaitAsync(TimeSpan.FromSeconds(5)));
    }
    [Fact] public void Host_manifest_allows_only_our_extension() { var m = JsonNode.Parse(NativeHostRegistrar.Build(@"D:\文雀\WriteLarkHost.exe"))!; Assert.Equal(@"D:\文雀\WriteLarkHost.exe", (string?)m["path"]); Assert.Equal(Brand.ExtensionOrigin, (string?)Assert.Single(m["allowed_origins"]!.AsArray())); }
    [Fact] public void Extension_id_belongs_to_the_key()
    {
        var key = (string?)JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "extension/manifest.json")))!["key"]; var hash = System.Security.Cryptography.SHA256.HashData(Convert.FromBase64String(key!));
        Assert.Equal(Brand.ExtensionId, string.Concat(Convert.ToHexString(hash, 0, 16).Select(c => (char)('a' + Convert.ToInt32(c.ToString(), 16)))));
    }
    [Theory] [InlineData("Ctrl+Alt+G", true)] [InlineData("Shift+A", false)] [InlineData("Win+Shift+1", true)] [InlineData("G", false)] public void Hotkeys(string s, bool ok) { Assert.Equal(ok, Hotkey.TryParse(s, out var h)); if (ok) Assert.Equal(s, h.ToString()); }
    [Fact] public void Startup_task_is_valid_xml_and_quiet() { var x = System.Xml.Linq.XDocument.Parse(Startup.BuildXml(@"D:\a & b\WriteLark.exe", @"PC\me")); Assert.Contains("--background", x.ToString()); Assert.Contains("LeastPrivilege", x.ToString()); }
}

public class WordTextTests
{
    [Fact] public void Field_codes_deleted_text_and_table_marks_keep_positions_right()
    {
        // "See the {code}report{end} ab" as Word counts it: code 8-42, result 42-48, end mark 48.
        WriteLark.App.Desktop.WordTarget.Clean("See the report ab\r", 0, [(8, 42), (48, 49)], [], out var t, out var m, out var used); Assert.Equal("See the report ab\n", t); Assert.Equal(42, m[8]); Assert.Equal(49, m[14]); Assert.Equal(53, used);
        WriteLark.App.Desktop.WordTarget.Clean("one two\r\asix", 100, [], [(103, 107)], out t, out m, out used); Assert.Equal("one\nsix", t); Assert.Equal([100, 101, 102, 107, 108, 109, 110], m); Assert.Equal(11, used);
    }
}
