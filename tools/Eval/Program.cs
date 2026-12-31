using System.Diagnostics;
using System.Text.RegularExpressions;
using WriteLark.Ai;
using WriteLark.Contracts;
using WriteLark.Core;

// dotnet run --project tools/Eval -- [-v] [--fast] [--errors file] [--clean file]
var root = Environment.GetEnvironmentVariable("WL_ROOT") ?? Directory.GetCurrentDirectory();
string Arg(string name, string other) { var i = Array.IndexOf(args, name); return i >= 0 ? args[i + 1] : other; }
var verbose = args.Contains("-v"); var fastOnly = args.Contains("--fast");
await using var harper = new HarperClient(Path.Combine(root, "data/downloads/x-harper/harper-ls.exe"), ChildProcesses.Add);
using var book = new WordBook(Path.Combine(root, "assets/dict.db"));
await using var model = new LocalModel(Path.Combine(root, "data/downloads/x-llama/llama-server.exe"), () => Path.Combine(root, "data/downloads/model/Qwen3-4B-Q4_K_M.gguf"));
var words = File.ReadAllText(Path.Combine(root, "assets/extra-words.txt")).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
var checker = new Checker(harper, book, new SkipTracker(), model, words);
var errors = File.ReadLines(Arg("--errors", Path.Combine(root, "tests/corpus/errors.txt"))).Where(l => l.Length > 0 && l[0] != '#').Select(Parse).ToList();
var clean = File.ReadLines(Arg("--clean", Path.Combine(root, "tests/corpus/clean.txt"))).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split('|', 2)).ToList();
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
        var t = Stopwatch.StartNew(); var r = await checker.CheckAsync(text, new(DocId: text), new Tone(WritingMode.General, 50), deep); times.Add(t.Elapsed.TotalMilliseconds);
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
        var r = await checker.CheckAsync(c[1], new(DocId: c[1]), new Tone(mode, Modes.DefaultLevel(mode)), deep);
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
