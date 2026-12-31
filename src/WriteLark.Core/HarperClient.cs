using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WriteLark.Core;

public sealed record RawLint(int Start, int End, string Code, string Message, IReadOnlyList<string> Fixes);

/// <summary>Talks LSP over stdio to one harper-ls process, and starts a new one when it dies. Calls are serialised.</summary>
public sealed class HarperClient(string exe, Action<Process>? started = null) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1);
    private Process? _process;
    private int _id, _document;

    public async Task<IReadOnlyList<RawLint>> CheckAsync(string text, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    // Not the caller's token: stopping halfway would leave unread answers in the pipe.
                    using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                    if (_process is not { HasExited: false }) await StartAsync(limit.Token).ConfigureAwait(false);
                    return await RunAsync(text, limit.Token).ConfigureAwait(false);
                }
                catch (Exception e) when (e is IOException or OperationCanceledException or JsonException or InvalidOperationException)
                {
                    Stop();
                    if (attempt == 1) return [];
                }
            }
        }
        finally { _gate.Release(); }
    }

    private async Task StartAsync(CancellationToken ct)
    {
        Stop();
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        info.ArgumentList.Add("--stdio");
        _process = Process.Start(info) ?? throw new IOException("harper-ls did not start");
        started?.Invoke(_process);
        _process.ErrorDataReceived += (_, _) => { };
        _process.BeginErrorReadLine();
        await CallAsync("initialize", new JsonObject
        {
            ["processId"] = Environment.ProcessId, ["rootUri"] = null,
            ["capabilities"] = new JsonObject { ["textDocument"] = new JsonObject { ["publishDiagnostics"] = new JsonObject() }, ["workspace"] = new JsonObject { ["configuration"] = true } }
        }, ct).ConfigureAwait(false);
        await SendAsync(new JsonObject { ["method"] = "initialized", ["params"] = new JsonObject() }, ct).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<RawLint>> RunAsync(string text, CancellationToken ct)
    {
        var name = $"/{++_document}.txt"; var uri = "file:///c:/writelark" + name;
        var lines = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++) if (text[i] == '\n') lines.Add(i + 1);
        int At(JsonNode? p) => Math.Min(text.Length, lines[Math.Min(lines.Count - 1, p!["line"]!.GetValue<int>())] + p["character"]!.GetValue<int>());

        await SendAsync(new JsonObject { ["method"] = "textDocument/didOpen", ["params"] = new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri, ["languageId"] = "plaintext", ["version"] = 1, ["text"] = text } } }, ct).ConfigureAwait(false);
        JsonArray found;
        while (true)
        {
            var m = await ReadAsync(ct).ConfigureAwait(false);
            if ((string?)m["method"] == "textDocument/publishDiagnostics" && ((string?)m["params"]!["uri"])!.EndsWith(name, StringComparison.Ordinal)) { found = m["params"]!["diagnostics"]!.AsArray(); break; }
        }
        var result = new List<RawLint>();
        foreach (var d in found)
        {
            var actions = await CallAsync("textDocument/codeAction", new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = uri }, ["range"] = d!["range"]!.DeepClone(), ["context"] = new JsonObject { ["diagnostics"] = new JsonArray(d.DeepClone()) }
            }, ct).ConfigureAwait(false);
            int start = At(d["range"]!["start"]), end = At(d["range"]!["end"]);
            var fixes = new List<string>();
            foreach (var action in actions as JsonArray ?? [])
                foreach (var change in (action as JsonObject)?["edit"]?["changes"] as JsonObject ?? [])
                    if (change.Value is JsonArray { Count: 1 } edits)
                    {
                        int a = At(edits[0]!["range"]!["start"]), b = At(edits[0]!["range"]!["end"]);
                        if (a > start || b < end) { a = Math.Min(a, start); b = Math.Max(b, end); if (a != start || b != end) continue; }
                        // Widen the lint to the edit, so that every fix is "replace the marked text".
                        if (fixes.Count == 0) (start, end) = (a, b);
                        if ((a, b) == (start, end)) fixes.Add((string)edits[0]!["newText"]!);
                    }
            result.Add(new RawLint(start, end, d["code"]?.ToString() ?? "", (string?)d["message"] ?? "", fixes.Distinct().Take(5).ToList()));
        }
        await SendAsync(new JsonObject { ["method"] = "textDocument/didClose", ["params"] = new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri } } }, ct).ConfigureAwait(false);
        return result;
    }

    private async Task<JsonNode?> CallAsync(string method, JsonObject args, CancellationToken ct)
    {
        var id = ++_id;
        await SendAsync(new JsonObject { ["id"] = id, ["method"] = method, ["params"] = args }, ct).ConfigureAwait(false);
        while (true)
        {
            var m = await ReadAsync(ct).ConfigureAwait(false);
            if (m["method"] is null && m["id"]?.GetValueKind() == JsonValueKind.Number && m["id"]!.GetValue<int>() == id) return m["result"];
        }
    }

    private async Task SendAsync(JsonObject message, CancellationToken ct)
    {
        message["jsonrpc"] = "2.0";
        var body = Encoding.UTF8.GetBytes(message.ToJsonString());
        var stream = _process!.StandardInput.BaseStream;
        await stream.WriteAsync((byte[])[.. Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"), .. body], ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private readonly byte[] _one = new byte[1];
    private async Task<JsonObject> ReadAsync(CancellationToken ct)
    {
        var stream = _process!.StandardOutput.BaseStream; var length = 0; var line = new StringBuilder();
        while (true)
        {
            if (await stream.ReadAsync(_one, ct).ConfigureAwait(false) == 0) throw new IOException("harper-ls ended");
            if (_one[0] == '\r') continue;
            if (_one[0] != '\n') { line.Append((char)_one[0]); continue; }
            if (line.Length == 0) break;
            var text = line.ToString(); line.Clear();
            if (text.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(text[15..]);
        }
        var body = new byte[length];
        await stream.ReadExactlyAsync(body, ct).ConfigureAwait(false);
        var message = JsonNode.Parse(body)!.AsObject();
        if (message["id"] is { } id && (string?)message["method"] is { } method)   // the server asks us
            await SendAsync(new JsonObject { ["id"] = id.DeepClone(), ["result"] = method == "workspace/configuration" ? new JsonArray(new JsonObject { ["harper-ls"] = new JsonObject() }) : null }, ct).ConfigureAwait(false);
        return message;
    }

    private void Stop()
    {
        if (_process is null) return;
        try { if (!_process.HasExited) _process.Kill(); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        _process.Dispose(); _process = null;
    }

    public async ValueTask DisposeAsync() { await _gate.WaitAsync().ConfigureAwait(false); try { Stop(); } finally { _gate.Release(); } }
}
