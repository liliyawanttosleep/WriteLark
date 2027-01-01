using System.Diagnostics;
using System.Text.RegularExpressions;
using WriteLark.Ai;
using WriteLark.Contracts;
using WriteLark.Core;

// dotnet run --project tools/Eval -- [-v] [--fast] [--text file] [--rewrite goal[:level[:mode]] files] [--errors file] [--clean file]
var root = Environment.GetEnvironmentVariable("WL_ROOT") ?? Directory.GetCurrentDirectory();
string Arg(string name, string other) { var i = Array.IndexOf(args, name); return i >= 0 ? args[i + 1] : other; }
var verbose = args.Contains("-v"); var fastOnly = args.Contains("--fast");
await using var harper = new HarperClient(Path.Combine(root, "data/downloads/x-harper/harper-ls.exe"), ChildProcesses.Add);
using var book = new WordBook(Path.Combine(root, "assets/dict.db"));
await using var model = new LocalModel(Path.Combine(root, "data/downloads/x-llama/llama-server.exe"), () => Path.Combine(root, "data/downloads/model/Qwen3-4B-Q4_K_M.gguf")) { Shared = Environment.GetEnvironmentVariable("WRITELARK_TRIAL_MODEL"), AnySpeed = true };
var words = File.ReadAllText(Path.Combine(root, "assets/extra-words.txt")).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
var checker = new Checker(harper, book, new SkipTracker(), model, words);
var errors = File.ReadLines(Arg("--errors", Path.Combine(root, "tests/corpus/errors.txt"))).Where(l => l.Length > 0 && l[0] != '#').Select(Parse).ToList();
var clean = File.ReadLines(Arg("--clean", Path.Combine(root, "tests/corpus/clean.txt"))).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split('|', 2)).ToList();
if (Arg("--text", "") is { Length: > 0 } file)
{   // One text as a whole: what is marked, and what "correct everything" makes of it.
    var text = File.ReadAllText(file).Replace("\r", ""); await model.EnsureAsync(default); CheckResult r; var turns = 0; var w = Stopwatch.StartNew();
    do r = await checker.CheckAsync(text, new(DocId: file), SceneDetector.Detect(text, new()), true); while (r.More && ++turns < 100);
    foreach (var i in r.Issues) Console.WriteLine($"  {(i.Unsure ? "? " : "")}{i.Original} -> {string.Join(" / ", i.Fixes.Select(f => f.Text))} | {i.Fixes.FirstOrDefault()?.Gloss} | {i.Why} [{i.Source}:{i.Rule}]");
    Console.WriteLine($"{r.Issues.Count} in {w.ElapsedMilliseconds} ms, {r.Tone.Mode} {r.Tone.Level} ({r.Tone.Reason})\n" + Edits.Apply(text, r.Issues.Where(i => i.Fixes.Count > 0 && !i.Unsure && i.Kind != IssueKind.Style).Select(i => new Edit(i.Start, i.Length, i.Original, i.Fixes[0].Text)))); return;
}
if (Arg("--rewrite", "") is { Length: > 0 } job)
{   // --rewrite goal[:level[:mode]] file ...   review as a goal gives the overall advice
    var g = job.Split(':'); await model.EnsureAsync(default); await using var none = new LocalModel("missing.exe", () => null);
    async Task<string> Correct(string t, string d, CancellationToken c) { CheckResult r; do r = await checker.CheckAsync(t, new(DocId: "c" + t.GetHashCode()), new Tone(WritingMode.General, 50), true, c); while (r.More); return Edits.Apply(t, r.Issues.Where(i => i.Kind != IssueKind.Style && !i.Unsure && i.Fixes.Count > 0).Select(i => new Edit(i.Start, i.Length, i.Original, i.Fixes[0].Text))); }
    var a = new Assistant(model, new Cloud(new HttpClient()), () => null) { Corrector = Correct };
    foreach (var f in args.Skip(Array.IndexOf(args, "--rewrite") + 2))
    {
        var text = File.ReadAllText(f).Replace("\r", "").TrimEnd(); var tone = SceneDetector.Detect(text, new()); if (g.Length > 1) tone = tone with { Level = int.Parse(g[1]) }; if (g.Length > 2) tone = tone with { Mode = Enum.Parse<WritingMode>(g[2], true) };
        var w = Stopwatch.StartNew(); Console.WriteLine($"\n#### {g[0]} {Path.GetFileName(f)} ({tone.Mode} {tone.Level})");
        var click = UserAction.FromClick("eval"); RewriteResult? r; if (g[0] is "next" or "complete") { var cut = text.Split("\n===\n"); var (near, mine) = cut.Length > 1 ? (cut[0], cut[1]) : ("", text); if (g[0] == "next") foreach (var i in await a.NextAsync(click, mine, near, SceneDetector.Detect(mine, new(Nearby: near)), default)) Console.WriteLine($"{i.Text}  ||  {i.Zh}"); else { var ws = mine.Split(' '); for (var n = 4; n <= ws.Length; n += 3) { var b = string.Join(' ', ws[..n]); if (await a.CompleteAsync(b, near, tone, default) is { Length: > 0 } c) Console.WriteLine($"…{b[Math.Max(0, b.Length - 45)..].Replace("\n", "/")} >>{c}"); } } continue; }
        if (g[0] == "review") { var v = await a.ReviewAsync(click, text, tone, default); Console.WriteLine(v.Notes + "\n---"); r = v.Better; } else r = await a.RewriteAsync(click, text, g[0], tone, null, default);
        Console.WriteLine(r!.Text + $"\n[{r.Changes.Count} changes, {w.ElapsedMilliseconds} ms] {string.Join("; ", r.Lost)}");
    }
    return;
}
await RunAsync("fast", false);
if (!fastOnly)
{
    var t = Stopwatch.StartNew(); var ok = await model.EnsureAsync(default); Console.WriteLine($"model {(ok ? "ready" : "FAILED")} after {t.Elapsed.TotalSeconds:F1} s");
    if (ok) { await checker.CheckAsync("Warm up the model, please.", new(), new(WritingMode.General, 50), true); await RunAsync("deep", true); }
}

async Task RunAsync(string name, bool deep)
{
    var byCat = new SortedDictionary<string, int[]>(); var times = new List<double>(); var miss = new List<string>(); var whys = new List<string>();
    foreach (var (cat, text, want, spans) in errors)
    {
        var t = Stopwatch.StartNew(); var r = await checker.CheckAsync(text, new(DocId: text), new Tone(WritingMode.General, 50), deep); while (r.More) r = await checker.CheckAsync(text, new(DocId: text), new Tone(WritingMode.General, 50), deep); times.Add(t.Elapsed.TotalMilliseconds);
        var c = byCat.TryGetValue(cat, out var v) ? v : byCat[cat] = new int[3]; c[0]++;
        var hit = spans.All(s => r.Issues.Any(i => i.Start <= s.End + 1 && i.End >= s.Start - 1));
        var all = Edits.Apply(text, r.Issues.Where(i => i.Fixes.Count > 0).Select(i => new Edit(i.Start, i.Length, i.Original, i.Fixes[0].Text)));
        var one = r.Issues.SelectMany(i => i.Fixes.Select(f => Edits.Apply(text, [new Edit(i.Start, i.Length, i.Original, f.Text)])));
        var fix = want.Contains(Norm(all)) || one.Any(o => want.Contains(Norm(o)));
        if (hit) c[1]++; if (fix) c[2]++; else miss.Add($"  MISS {cat} | {text} -> {(r.Issues.Count == 0 ? "nothing" : all)}");
        whys.AddRange(r.Issues.Select(i => $"  {i.Original} -> {string.Join(" / ", i.Fixes.Select(f => f.Text))} | {i.Fixes.FirstOrDefault()?.Gloss} | {i.Why} [{i.Source}:{i.Rule}]"));
    }
    var wrong = new List<string>();
    foreach (var c in clean)
    {
        var mode = Enum.TryParse<WritingMode>(c[0], true, out var m) ? m : c[0] == "casual" ? WritingMode.Chat : WritingMode.General;
        var r = await checker.CheckAsync(c[1], new(DocId: c[1]), new Tone(mode, Modes.DefaultLevel(mode)), deep); while (r.More) r = await checker.CheckAsync(c[1], new(DocId: c[1]), new Tone(mode, Modes.DefaultLevel(mode)), deep);
        var bad = r.Issues.Where(i => i.Kind != IssueKind.Style).ToList(); if (bad.Count > 0) wrong.Add($"  FALSE {c[0]} | {c[1]} -> " + string.Join("; ", bad.Select(i => $"[{i.Original}]->[{i.Fixes.FirstOrDefault()?.Text}] {i.Source}:{i.Rule}")));
    }
    times.Sort(); var sum = byCat.Values.Aggregate(new int[3], (a, b) => [a[0] + b[0], a[1] + b[1], a[2] + b[2]]);
    Console.WriteLine($"== {name}: found {sum[1]}/{sum[0]}, right fix {sum[2]}/{sum[0]}, clean flagged {wrong.Count}/{clean.Count}, median {times[times.Count / 2]:F0} ms, p95 {times[(int)(times.Count * .95)]:F0} ms");
    Console.WriteLine("   " + string.Join("  ", byCat.Select(c => $"{c.Key} {c.Value[2]}/{c.Value[0]}")));
    foreach (var l in wrong) Console.WriteLine(l);
    if (verbose) { foreach (var l in miss) Console.WriteLine(l); if (args.Contains("--why")) foreach (var l in whys.Distinct()) Console.WriteLine(l); }
}
static string Norm(string s) => Regex.Replace(s, @"\s+", " ").Trim().ToLowerInvariant().Replace(" .", ".");
static (string, string, HashSet<string>, List<Span>) Parse(string line)
{
    var cat = line[..line.IndexOf('|')]; var s = line[(cat.Length + 1)..]; var text = ""; var pos = 0; var spans = new List<(Span S, string[] R)>();
    foreach (Match m in Regex.Matches(s, @"\[([^\]]*?)=>([^\]]*)\]")) { text += s[pos..m.Index]; spans.Add((new Span(text.Length, m.Groups[1].Length), m.Groups[2].Value.Split('/'))); text += m.Groups[1].Value; pos = m.Index + m.Length; }
    text += s[pos..]; var outs = new List<string> { text };
    foreach (var (sp, rs) in Enumerable.Reverse(spans)) outs = outs.SelectMany(o => rs.Select(r => o.Remove(sp.Start, sp.Length).Insert(sp.Start, r))).ToList();
    return (cat, text, outs.Select(Norm).ToHashSet(), spans.Select(x => x.S).ToList());
}
