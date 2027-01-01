using System.Text.Json;
using System.Text.Json.Nodes;
using WriteLark.Ai;
using WriteLark.App.Services;
using WriteLark.Contracts;

namespace WriteLark.App.Bridge;

/// <summary>
/// The requests that the browser extension can make. "check" and "complete" run while typing and have no way to reach a cloud
/// service; "rewrite", "review" and "next" are sent by the extension only after a real click (event.isTrusted).
/// </summary>
public sealed class Api(Engine engine, Action showApp, Func<Task<bool>>? grab = null)
{
    private const int MaxText = 200_000;

    public async Task<object> HandleAsync(JsonObject m, CancellationToken ct)
    {
        var context = m["context"]?.Deserialize<FieldContext>(WlJson.Options) ?? new FieldContext();
        if (context.Nearby.Length > 4000) context = context with { Nearby = context.Nearby[..4000] };
        string Text(string name) => (string?)m[name] is { Length: <= MaxText } t ? t : m[name] is null ? "" : throw new CloudException("文字太长，请分段处理");
        switch ((string?)m["type"])
        {
            case "hello": return State(context);
            case "check":
                if (!engine.Active(context)) return new { off = true, state = State(context) };
                var r = await engine.CheckAsync(Text("text"), context, (bool?)m["deep"] == true, ct).ConfigureAwait(false);
                return new { r.Issues, r.Tone, toneName = Modes.NameOf(r.Tone.Mode), r.Tips, r.Skipped, deepReady = r.DeepAvailable, r.More, state = State(context) };
            case "complete": var more = await engine.CompleteAsync(Text("before"), context, ct).ConfigureAwait(false); return new { text = more, loading = more.Length == 0 && engine.CompletionLater };
            case "rewrite":
                var text = Text("text");
                return await engine.Assistant.RewriteAsync(UserAction.FromClick("rewrite"), text, Text("goal"), engine.ToneFor(text, context), null, ct, context.DocId).ConfigureAwait(false);
            case "review": return await engine.Assistant.ReviewAsync(UserAction.FromClick("review"), Text("text"), engine.ToneFor(Text("text"), context), ct, (bool?)m["rich"] != true, context.DocId).ConfigureAwait(false);
            case "next":
                var around = !engine.Assistant.UsesCloud || engine.Settings.Current.CloudSeesPage ? context.Nearby : "";
                return new { ideas = await engine.Assistant.NextAsync(UserAction.FromClick("next"), Text("text"), around, engine.ToneFor(Text("text"), context), ct).ConfigureAwait(false) };
            case "ignore": engine.Checker.Skips.Ignore(context.DocId, Text("original"), Text("rule"), (bool?)m["spelling"] == true); return new { };
            case "restore": engine.Checker.Skips.Restore(context.DocId, (string?)m["key"]); return new { };
            case "learn": engine.Learn(Text("word")); return new { };
            case "tone":
                engine.SetTone((bool?)m["here"] == true ? Engine.PlaceOf(context) : null, Enum.TryParse<WritingMode>((string?)m["mode"], true, out var mode) ? mode : null, (int?)m["level"]);
                return State(context);
            case "off": engine.SetOff(Engine.PlaceOf(context), (bool?)m["off"] == true); return State(context);
            case "pause": engine.SetPaused((bool?)m["on"] == true); return State(context);
            case "show": showApp(); return new { };
            case "grab": return new { found = grab is not null && await grab().ConfigureAwait(false) };      // after a real click on the button in a drawn document
            default: throw new CloudException("扩展和程序版本不一致，请都更新到最新版");
        }
    }

    private object State(FieldContext c)
    {
        var s = engine.Settings.Current; var place = Engine.PlaceOf(c); s.Locks.TryGetValue(place, out var here);
        return new
        {
            version = typeof(Api).Assembly.GetName().Version!.ToString(3), active = engine.Active(c), engine.Paused, live = s.Live, offHere = engine.IsOffAt(c), completion = s.Completion && (engine.Local.Installed || engine.Local.Shared is not null),
            mode = here?.Mode ?? s.Mode, level = here?.Level ?? s.Level, lockedHere = here is not null, model = engine.Local.State, engineName = engine.Assistant.EngineName, cloud = engine.Assistant.UsesCloud, cloudSeesPage = s.CloudSeesPage,
            modes = Modes.All.Select(x => new { id = x.Key, name = x.Value.Name, level = x.Value.Level })
        };
    }
}
