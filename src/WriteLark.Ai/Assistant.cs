using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using WriteLark.Contracts;
using WriteLark.Core;

namespace WriteLark.Ai;

public sealed record RewriteResult(string Text, IReadOnlyList<Edit> Changes, IReadOnlyList<string> Lost, string Engine);
public sealed record ReviewResult(string Notes, RewriteResult? Better);
public sealed record NextIdea(string Text, string Zh);

/// <summary>Rewriting, reviewing and continuing. Cloud only with a UserAction and only if the user switched it on.</summary>
public sealed partial class Assistant(LocalModel local, Cloud cloud, Func<CloudConfig?> config)
{
    /// <summary>"本地模型" at the beginning means that nothing left this computer.</summary>
    public string EngineName => Service() is { } c ? c.Model : "本地模型" + (local.Loaded.Length > 0 ? " " + ShortName(local.Loaded) : "") + (Down.Length > 0 ? "（" + Down + "）" : "");
    public bool UsesCloud => Service() is not null;
    /// <summary>May the local model step in when the service does not answer? Not when the user chose the service alone.</summary>
    public Func<bool>? MayFallBack { get; init; }
    /// <summary>Why the service is left alone for the moment; "" when all is well.</summary>
    public string Down => config() is not null && Environment.TickCount64 < Interlocked.Read(ref _downUntil) ? _down : "";
    private string _down = ""; private long _downUntil;
    /// <summary>After a change of the settings the service gets a new chance at once.</summary>
    public void TryServiceAgain() => Interlocked.Exchange(ref _downUntil, 0);
    private CloudConfig? Service() => Down.Length > 0 ? null : config();
    internal static string ShortName(string file) => Regex.Replace(file, @"[-_.](?:UD-)?(?:I?Q\d\w*|q\d_\w+|qat.*|F16|BF16|GGUF).*$", "", RegexOptions.IgnoreCase);

    private async IAsyncEnumerable<string> RunAsync(UserAction action, string system, string user, int maxTokens, [EnumeratorCancellation] CancellationToken ct, IReadOnlyList<(string User, string Answer)>? shots = null)
    {
        if (Service() is { } c)
        {
            var full = shots is null ? system : system + "\n\nExamples:\n" + string.Join("\n\n", shots.Select(x => $"Text: {x.User}\nEdited: {x.Answer}")); var any = false; CloudException? broken = null;
            await using var parts = cloud.GenerateAsync(c, action, full, user, maxTokens, ct).GetAsyncEnumerator(ct);
            while (true)
            {
                try { if (!await parts.MoveNextAsync().ConfigureAwait(false)) break; }
                catch (CloudException e) when (!any && MayFallBack?.Invoke() == true && local.Installed) { broken = e; break; }
                any = true; yield return parts.Current;
            }
            if (broken is null) yield break;
            _down = "API 没有成功：" + broken.Message; Interlocked.Exchange(ref _downUntil, Environment.TickCount64 + 5 * 60_000);
        }
        if (!await local.EnsureAsync(ct).ConfigureAwait(false)) throw new CloudException(local.Installed ? "本地模型没有启动成功，可在设置里改用 API" : "还没有安装本地模型。请在设置里下载，或填写 API");
        await foreach (var p in local.ChatAsync(system, shots, user, maxTokens, 0.3, ct).ConfigureAwait(false)) yield return p;
    }

    /// <summary>(text, document) Corrects mistakes with the checker before a rewrite: the model improves style well, but copies some errors.</summary>
    public Func<string, string, CancellationToken, Task<string>>? Corrector { get; init; }
    /// <summary>Did the user ask to leave this word alone in this document?</summary>
    public Func<string, string, bool>? Kept { get; init; }

    /// <summary>
    /// Line by line, so that paragraphs, lists and headings stay what they are. Each answer is compared with the original; one that lost
    /// a sentence, a number or a "not" is asked for again, and if that does not help the corrected original stays.
    /// </summary>
    public async Task<RewriteResult> RewriteAsync(UserAction action, string text, string goal, Tone tone, IProgress<double>? progress, CancellationToken ct, string doc = "")
    {
        var lines = Line().Matches(text).Select(m => (m.Index, Text: m.Value.Trim())).Select(l => (Start: text.IndexOf(l.Text, l.Index, StringComparison.Ordinal), l.Text)).ToList(); var math = TextTools.Protected(text);
        var results = new string[lines.Count]; var warnings = new List<string>[lines.Count]; var done = 0; using var three = new SemaphoreSlim(3);
        await Task.WhenAll(lines.Select(async (l, k) =>
        {
            results[k] = l.Text; warnings[k] = []; if (!TextTools.HasEnglish(l.Text) || TextTools.IsMostlyCjk(l.Text) || math.Any(m => m.Start <= l.Start && m.End >= l.Start + l.Text.Length)) return;
            await three.WaitAsync(ct).ConfigureAwait(false);
            try { (results[k], warnings[k]) = await OneAsync(l.Text).ConfigureAwait(false); } finally { three.Release(); }
            progress?.Report((double)Interlocked.Increment(ref done) / lines.Count);
        })).ConfigureAwait(false);
        var changes = new List<Edit>(); for (var k = 0; k < lines.Count; k++) changes.AddRange(Edits.Diff(lines[k].Text, results[k]).Where(e => !(Kept is not null && e.Old.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(w => Kept(doc, w.Trim(',', '.', '!', '?', ';', ':', '"')))) && !Lowered(e)).Select(e => e with { Start = e.Start + lines[k].Start }));
        // Part of a sentence stays one: "students discuss" gets no full stop.
        return new RewriteResult(Edits.Apply(text, changes), changes, warnings.SelectMany(w => w).Distinct().ToList(), EngineName);

        // Casual is not careless: a capital that was there stays.
        static bool Lowered(Edit e) => e.Old != e.Text && e.Old.Equals(e.Text, StringComparison.OrdinalIgnoreCase) && e.Old.FirstOrDefault(char.IsLetter) is var c && char.IsUpper(c) && !e.Old.Where(char.IsLetter).Skip(1).Any(char.IsUpper);

        async Task<(string, List<string>)> OneAsync(string line)
        {
            // A list item keeps its mark, and its end: with a full stop or without.
            var mark = TextTools.Bullet(line); var body = line[mark.Length..]; var item = mark.Length > 0; var (better, notes) = await PartAsync(body, item).ConfigureAwait(false);
            if (item && !Regex.IsMatch(body, @"[.!?;:]$")) better = better.TrimEnd('.', '?', '!'); else if (!body.EndsWith('?') && better.EndsWith('?') && item) better = better[..^1] + body[^1];
            if (!item && better.EndsWith('.') && !better.EndsWith("..", StringComparison.Ordinal) && Regex.IsMatch(body, @"[\p{L}\p{N},]$")) better = better[..^1] + (body[^1] == ',' ? "," : "");
            return (mark + better, notes);
        }
        async Task<(string, List<string>)> PartAsync(string body, bool item)
        {
            var good = Corrector is null ? body : await Corrector(body, doc, ct).ConfigureAwait(false); if (TextTools.Lost(body, good).Count > 0 || TextTools.Judged(body, good).Any(j => j.Contains('→'))) good = body;      // the later checks compare with this text, so nothing may get lost here
            good = TextTools.KeepQuotes(body, good);      // also from the corrector: its hints about a quotation are for the user to take
            if (goal == "fix" && Corrector is not null && !UsesCloud || good.Count(char.IsWhiteSpace) < 2) return (good, []);
            // What somebody said is quoted as it was said.
            var quotes = TextTools.Quotations(good).Select(m => m.Value).ToList(); if (good.Count(c => c == '"') % 2 != 0) quotes.Clear(); var open = good;
            for (var k = 0; k < quotes.Count; k++) { var at = good.IndexOf(quotes[k], StringComparison.Ordinal); good = good[..at] + "\"" + Said(k) + (quotes[k][^2] is ',' or '.' or '?' or '!' ? quotes[k][^2] : "") + "\"" + good[(at + quotes[k].Length)..]; }
            string Back(string s) { for (var k = 0; k < quotes.Count; k++) s = Regex.Replace(s, "[\"“]" + Said(k) + "[,.?!]?[\"”][,.]?(?<=[\"”])|[\"“]" + Said(k) + "[,.?!]?[\"”]", _ => quotes[k]); return s; }
            if (quotes.Count > 0 && Regex.Replace(good, "[\"“]QUOTE\\d+[,.?!]?[\"”]", "").Count(char.IsWhiteSpace) < 4) return (open, []);
            if (quotes.Count > 0) { var (text2, notes2) = await FreeAsync().ConfigureAwait(false); text2 = Back(text2); return text2.Contains("QUOTE", StringComparison.Ordinal) || quotes.Any(q => !text2.Contains(q, StringComparison.Ordinal)) ? (open, []) : (text2, notes2); }
            return await FreeAsync().ConfigureAwait(false);
            static string Said(int k) => "QUOTE" + (k + 1);

            async Task<(string, List<string>)> FreeAsync()
            {
            var (system, shots) = Prompts.Rewrite(goal, tone.Level < 25 && char.IsUpper(good[0]) && good[^1] is '.' ? tone with { Level = 30 } : tone); /* written like a letter: may be loosened */ if (item && !Regex.IsMatch(good, @"^(?:I|We|You|The|This|It|He|She|They)\b")) system += " The text is one bullet point of a list or résumé, about the writer. Keep it a fragment that starts with a verb or a noun, without I and without a full stop. Never turn it into a requirement."; string? best = null; List<string> doubts = []; var worst = 0;
            if (quotes.Count > 0) system += " Copy every \"QUOTE1\", \"QUOTE2\" ... exactly as it is: it stands for what somebody said.";
            for (var turn = 0; turn < 3; turn++)
            {
                var sb = new StringBuilder(); var more = turn == 0 ? "" : " Your last answer was not acceptable: " + string.Join("; ", doubts.Take(6)) + ". Avoid this.";
                await foreach (var p in RunAsync(action, system + more, good, good.Length / 2 + 200, ct, shots).ConfigureAwait(false)) sb.Append(p);
                var answer = TextTools.NotSignificant(good, Regex.Replace(Clean(sb.ToString(), good), @"\s*\n\s*", " ")); var (found, bad) = Doubts(good, answer, goal);
                if (best is null || bad * 10 + found.Count < worst) { best = answer; worst = bad * 10 + found.Count; doubts = found; }
                if (worst == 0) break;
            }
            if (worst > 0 && BySentence(good, best!, goal) is { } mixed) { best = mixed; (doubts, var still) = Doubts(good, best, goal); worst = still * 10 + doubts.Count; }
            if (worst >= 10) return (good, []);
            if (goal is "formal" or "academic") best = StyleRules.Expand(best!);
            if (best == good && goal is "improve" or "formal" or "academic" && tone.Level >= 60) best = StyleRules.Raise(best!, tone);      // at least what the hints say
            return (best!, doubts.Select(d => d.StartsWith("verdict: ", StringComparison.Ordinal) ? "评价或事实可能变了（" + d[9..] + "）" : d.StartsWith("too strong: ", StringComparison.Ordinal) ? "语气变强了（" + d[12..] + "）" : d.StartsWith("too weak: ", StringComparison.Ordinal) ? "原文说得很肯定，改写后加了不确定的说法（" + d[10..] + "）" : "原文的不确定语气不见了（" + TextTools.Hedges(good) + "）").ToList());
            }
        }
    }
    [GeneratedRegex(@"[^\n\r\v\u2029]*\S[^\n\r\v\u2029]*")] private static partial Regex Line();
    [GeneratedRegex(@"\b(?:not|no|never|without|cannot|unable|neither|nor|hardly|nothing|nobody|none|unfortunately|afraid|refuse\w*|fail\w*|lack\w*|impossible|un(?:able|certain|clear|likely|fair))\b|n['’]t\b", RegexOptions.IgnoreCase)] private static partial Regex Negative();

    /// <summary>"Does not work well" may become "performs poorly".</summary>
    [GeneratedRegex(@"\b(?:poor(?:ly)?|bad(?:ly)?|weak(?:ly|er)?|worse|little|few|rare(?:ly)?|seldom|limited|insufficient(?:ly)?|inadequate(?:ly)?|uncertain\w*|struggl\w+|suffer\w*|difficult\w*|absen\w+|exclud\w+|avoid\w*|declin\w+)\b", RegexOptions.IgnoreCase)] private static partial Regex Weak();

    /// <summary>What is wrong with a rewrite, for the model and the user, and how many of these change facts.</summary>
    internal static (List<string> Found, int Bad) Doubts(string before, string after, string goal)
    {
        var found = new List<string>(); var bad = 0;
        foreach (var l in TextTools.Lost(before, after)) { found.Add("it must contain " + l); bad++; }
        foreach (var d in TextTools.Dropped(before, after)) { found.Add("this sentence was dropped: " + d); bad++; }
        if (Negative().Count(before) > 0 && Negative().Count(after) == 0 && !Weak().IsMatch(after)) { found.Add("a negative statement became positive"); bad++; }
        if (after.Length > before.Length * 2 + 60 || after.Trim().Length == 0) { found.Add("the length changed too much"); bad++; }
        foreach (var l in TextTools.Raised(before, after)) { found.Add(l); bad++; }
        foreach (var l in TextTools.LimitsTurned(before, after)) { found.Add(l); bad++; }
        var (stronger, hedge) = TextTools.Shifted(before, after); foreach (var w in stronger) found.Add("too strong: " + w); if (hedge || HedgeOf(before, after).Less) found.Add("the uncertainty (may, might, seems, probably) is gone");
        if (HedgeOf(before, after).More is { Length: > 0 } more && goal is not "polite") found.Add("too weak: " + more);
        foreach (var w in Regex.Matches(after, @"\b(?:msg|btw|thx|pls|u|ur|gonna|wanna|i|i'll|i'm|i've)\b").Select(m => m.Value).Distinct()) if (goal is not "natural" && !Regex.IsMatch(before, @"\b" + Regex.Escape(w) + @"\b")) { found.Add("no slang that was not there: " + w); bad++; break; }
        foreach (var j in TextTools.Judged(before, after)) { found.Add("verdict: " + j); if (j.Contains('→')) bad++; }
        if (!before.Contains('\\') && after.Contains('\\') || before.Count(c => c == '$') != after.Count(c => c == '$')) { found.Add("no LaTeX that was not there"); bad++; }
        return (found, bad);
    }

    /// <summary>A rewrite with one doubtful sentence keeps the others: that sentence stays as the writer had it.</summary>
    internal static string? BySentence(string before, string after, string goal)
    {
        var a = TextTools.Sentences(before).Select(s => before.Substring(s.Start, s.Length)).ToList(); var spans = TextTools.Sentences(after); if (a.Count < 2 || spans.Count != a.Count) return null;
        for (var k = a.Count - 1; k >= 0; k--) { var s = spans[k]; var mine = after.Substring(s.Start, s.Length); if (Doubts(a[k].Trim(), mine.Trim(), goal).Found.Count > 0) after = after.Remove(s.Start, s.Length).Insert(s.Start, mine[..(mine.Length - mine.TrimStart().Length)] + a[k].Trim() + mine[mine.TrimEnd().Length..]); }
        return after;
    }

    private static (bool Less, string More) HedgeOf(string before, string after) => TextTools.HedgeChange(before, after);

    /// <param name="mayMove">False for formatted text, where moved paragraphs would lose their formatting: then the order is only advised.</param>
    public async Task<ReviewResult> ReviewAsync(UserAction action, string text, Tone tone, CancellationToken ct, bool mayMove = true, string doc = "")
    {
        var parts = Line().Matches(text).Select(m => m.Value.Trim()).Where(p => p.Count(char.IsWhiteSpace) >= 5 && TextTools.HasEnglish(p) && !TextTools.IsMostlyCjk(p)).ToList(); var notes = new List<string>(); int[]? order = null;
        async Task<string> AskAsync(string system, string user, int max) { var sb = new StringBuilder(); await foreach (var p in RunAsync(action, system, user, max, ct).ConfigureAwait(false)) sb.Append(p); return sb.ToString(); }
        var gaps = AskAsync(Prompts.Gaps(tone), $"<text>\n{Tail(text, 9000)}\n</text>", 160);
        if (parts.Count is >= 3 and <= 30)
        {
            var outline = await AskAsync(Prompts.Outline, string.Join("\n\n", parts.Select((p, k) => $"[{k + 1}] {p}")), 60 * parts.Count + 60).ConfigureAwait(false);
            var roles = outline.Split('\n').Select(l => Regex.Match(l, @"^\W*(\d+)\W*[|｜]\s*([^|｜]+?)\s*[|｜]\s*(.+)$")).Where(m => m.Success && int.Parse(m.Groups[1].Value) is var n && n >= 1 && n <= parts.Count).DistinctBy(m => m.Groups[1].Value).ToDictionary(m => int.Parse(m.Groups[1].Value) - 1, m => (Role: m.Groups[2].Value, Gist: m.Groups[3].Value.Trim()));
            if (roles.Count == parts.Count)
            {
                notes.Add("各段大意\n" + string.Join("\n", roles.OrderBy(r => r.Key).Select(r => $"{r.Key + 1}. {r.Value.Gist}（{r.Value.Role}）")));
                if (tone.Mode is WritingMode.Essay or WritingMode.Academic or WritingMode.General) order = Order(parts, roles.ToDictionary(r => r.Key, r => r.Value.Role));
                notes.Add(order is null ? "顺序：没有明显需要调整的地方。" : "顺序：建议改为第 " + string.Join("、", order.Select(k => k + 1)) + " 段（开头放最前，结论放最后）。");
            }
        }
        if (Repeats(text) is { } twice) notes.Add($"重复：这两句说的内容很接近，可以合并或删去一句：\n“{twice.A}”\n“{twice.B}”");
        if (tone.Mode is WritingMode.Academic && Regex.Matches(text, @"\b(?:the best|the first|prove[sd]?|always|never|perfect(?:ly)?|completely solves?|obviously|undoubtedly|no one has|nobody has)\b[^.\n]{0,30}", RegexOptions.IgnoreCase) is { Count: > 0 } strong) notes.Add("说得过满，建议给出依据或留余地\n" + string.Join("\n", strong.Take(4).Select(m => "· " + m.Value.Trim())));
        if (tone.Mode is WritingMode.Academic or WritingMode.Essay && Regex.IsMatch(text, @"\b(?:organi[sz]ed|structured|arranged) as follows\s*[.:]?\s*$", RegexOptions.IgnoreCase)) notes.Add("没写完：“as follows”后面还没有列出各部分内容。");
        if (tone.Mode is WritingMode.Academic && tone.Section == "introduction")
        {
            if (!Regex.IsMatch(text, @"\b(?:however|although|yet|remains?|little is known|limited|lack|gap|few studies|not (?:yet )?been)\b", RegexOptions.IgnoreCase)) notes.Add("引言缺少一步：现有研究还有什么没解决（研究空白）。");
            if (!Regex.IsMatch(text, @"\b(?:we (?:propose|present|introduce|develop|show|study)|this (?:paper|article|study|work)|our (?:contributions?|main))\b", RegexOptions.IgnoreCase)) notes.Add("引言缺少一步：本文做了什么、贡献是什么。");
        }
        var questions = (await gaps.ConfigureAwait(false)).Split('\n').Select(l => Regex.Replace(l.Trim(), @"^(?:\d+[.、)]|[-*•]|缺少[：:])\s*", "")).Where(l => l.Count(TextTools.IsCjk) >= 4).Take(2).ToList();
        if (questions.Count > 0) notes.Add("读者可能还想知道\n" + string.Join("\n", questions.Select(q => "· " + q)));
        var better = await RewriteAsync(action, text, "improve", tone, null, ct, doc).ConfigureAwait(false);
        if (order is not null && mayMove)
        {
            var spans = new List<(int Start, int Length)>(); var from = 0; foreach (var p in parts) { var at = text.IndexOf(p, from, StringComparison.Ordinal); spans.Add((at, p.Length)); from = at + p.Length; }
            var now = spans.Select(s => Edits.Apply(text.Substring(s.Start, s.Length), better.Changes.Where(c => c.Start >= s.Start && c.Start + c.Length <= s.Start + s.Length).Select(c => c with { Start = c.Start - s.Start }))).ToList();
            var changes = spans.Select((s, k) => (s, Text: now[order[k]], Old: text.Substring(s.Start, s.Length))).Where(x => x.Text != x.Old).Select(x => new Edit(x.s.Start, x.s.Length, x.Old, x.Text)).ToList();
            better = better with { Changes = changes, Text = Edits.Apply(text, changes) };
        }
        return new ReviewResult(string.Join("\n\n", notes), better);
    }

    /// <summary>The opening first and the conclusion last, if they are clearly somewhere else; otherwise null.</summary>
    internal static int[]? Order(IReadOnlyList<string> parts, IReadOnlyDictionary<int, string> roles)
    {
        var last = Enumerable.Range(0, parts.Count).Where(k => roles[k].Contains("结论") && Regex.IsMatch(parts[k], @"\b(?:in conclusion|to conclude|to sum up|in summary|overall|in short|finally|therefore)\b", RegexOptions.IgnoreCase)).ToList();
        if (last.Count != 1 || last[0] == parts.Count - 1) return null;
        return [.. Enumerable.Range(0, parts.Count).Where(k => k != last[0]), last[0]];
    }

    private static (string A, string B)? Repeats(string text)
    {
        var s = TextTools.Sentences(text).Select(x => text.Substring(x.Start, x.Length)).Where(x => x.Count(char.IsWhiteSpace) >= 5).Take(120).ToList();
        for (var i = 0; i < s.Count; i++) for (var j = i + 1; j < s.Count; j++) if (TextTools.Alike(s[i], s[j])) return (s[i], s[j]);
        return null;
    }

    [GeneratedRegex(@"\b(?:do you (?:like|have|play|live|enjoy|often|usually)|what(?:'s| is| do) your?|your (?:favou?rite|family|school|hobb\w+|city|town|weekend)|how (?:are you|old are)|tell me about|write (?:back )?soon)\b", RegexOptions.IgnoreCase)] private static partial Regex Friendly();
    [GeneratedRegex(@"\b(?:deadline|invoice|discount|contract|deliver\w*|quote|quotation|payment|approve\w*|confirm|submit|attend|meeting|come (?:to|over)|join (?:us|me)|help me|lend|could you (?:please )?(?:send|give|make|do|check))\b", RegexOptions.IgnoreCase)] private static partial Regex Wants();

    [GeneratedRegex(@"\b(?:can(?:no|')t|unable to|not able to) (?:assist|help)\b", RegexOptions.IgnoreCase)] private static partial Regex Refuses();

    /// <summary>The writer has already asked for something.</summary>
    [GeneratedRegex(@"\b(?:(?:ask|request)(?:ing)?\b|(?:could|would|can|may) (?:you|I|we)\b|I (?:would|'d) (?:like|appreciate)|I (?:was|am) wondering|please)", RegexOptions.IgnoreCase)] private static partial Regex Requests();

    /// <summary>Does a message want something from the reader?</summary>
    [GeneratedRegex(@"\?|\b(?:please|could you|can you|would you|we (?:would )?need|we require|we would like|I'd like|I would like|let (?:me|us) know|waiting for your)\b", RegexOptions.IgnoreCase)] private static partial Regex Asks();

    /// <param name="around">The message being answered. Sent to a cloud service only if the user agreed to it.</param>
    public async Task<IReadOnlyList<NextIdea>> NextAsync(UserAction action, string text, string around, Tone tone, CancellationToken ct)
    {
        var sb = new StringBuilder(); var user = (around.Length > 0 ? $"<message_being_answered>\n{Tail(around, 2000)}\n</message_being_answered>\n" : "") + $"<text>\n{Tail(text, 4000)}\n</text>";
        var friendly = Friendly().IsMatch(around) && !Wants().IsMatch(around);
        // Several requests: one line for each, with blanks for what only the writer knows.
        if (!friendly && around.Length > 0 && Regex.Count(text, @"\w+") < 14 && Asks().Count(around) >= 2)
        {
            var each = new StringBuilder(); await foreach (var p in RunAsync(action, Prompts.Each(tone), user, 400, ct, Prompts.EachShots).ConfigureAwait(false)) each.Append(p);
            var list = Read(each.ToString()).Where(x => !AlreadySaid(x.Text) && !Refuses().IsMatch(x.Text) && !Theirs(x.Text)).Select(Honest).Select(Marked).Select(x => Regex.IsMatch(x.Text, @"\b(?:is|are|was|were)\b") && !x.Text.Contains('[') && !x.Zh.StartsWith('（') ? x with { Zh = "（请先确认属实）" + x.Zh } : x).DistinctBy(x => x.Text).Take(4).ToList(); if (list.Count >= 2) return list;
        }
        if (!friendly && Asks().IsMatch(around) && Regex.Count(text, @"\w+") < 14)       // later on, the text itself holds the decision
        {
            var kinds = new[] { ("yes", "若同意："), ("no", "若不同意："), ("ask", "若先商量：") };
            var answers = await Task.WhenAll(kinds.Select(async k => { var one = new StringBuilder(); await foreach (var p in RunAsync(action, Prompts.Answer(k.Item1, tone), user, 140, ct, Prompts.AnswerShots(k.Item1)).ConfigureAwait(false)) one.Append(p); return Read(one.ToString()).Take(1).Select(Honest).Select(i => new NextIdea(i.Text, k.Item2 + i.Zh)); })).ConfigureAwait(false);
            var all = answers.SelectMany(x => x).Where(x => !AlreadySaid(x.Text) && !Refuses().IsMatch(x.Text) && !(x.Zh.StartsWith("若同意", StringComparison.Ordinal) && Negative().IsMatch(x.Text))).DistinctBy(x => x.Text).ToList(); if (all.Count > 0) return all;
        }
        await foreach (var p in RunAsync(action, Prompts.Next(tone), user, 400, ct, friendly ? Prompts.FriendlyShots : Prompts.NextShots).ConfigureAwait(false)) sb.Append(p);
        var ideas = Read(sb.ToString()).Select(Honest).Where(x => !AlreadySaid(x.Text) && !OtherSide(x.Text) && !NewFact(x.Text) && !AboutMe(x.Text) && !Decides(x.Text) && !Against(x.Text) && !TextTools.LimitsTurned(text + around, x.Text).Any()).Select(Marked).DistinctBy(x => x.Text).Take(3).ToList();
        if (friendly && ideas.Count < 2 && !Regex.IsMatch(text, @"\bthank", RegexOptions.IgnoreCase)) ideas.Insert(0, new NextIdea("Thank you for your letter. I was happy to hear from you!", "谢谢你的来信，很高兴收到！"));
        if (ideas.Count == 0 && Requests().IsMatch(text)) ideas.Add(new NextIdea(tone.Level >= 60 ? "Thank you for your time and consideration." : "Thanks a lot for your help!", tone.Level >= 60 ? "感谢您抽出时间考虑。" : "多谢帮忙！"));
        if (ideas.Count == 1 && Requests().IsMatch(text) && !Regex.IsMatch(text + ideas[0].Text, @"\bthank", RegexOptions.IgnoreCase)) ideas.Add(new NextIdea(tone.Level >= 60 ? "Thank you for your time and consideration." : "Thanks a lot!", tone.Level >= 60 ? "感谢您抽出时间考虑。" : "多谢！"));
        return ideas;

        // The price was just held: no new price. And what they ask for, the writer does not ask back.
        bool Against(string idea) => Regex.IsMatch(text, @"\b(?:hold|keep|fix\w*|maintain|guarantee)\b[^.]*\bprices?\b", RegexOptions.IgnoreCase) && Regex.IsMatch(idea, @"\b(?:adjust|chang|increas|rais|revis|review|lower|reduc)\w*\b[^.]*\bprices?\b|\bprices?\b[^.]*\b(?:adjust|chang|increas|rais|revis)\w*", RegexOptions.IgnoreCase)
            || Regex.Match(idea, @"^(?:Please|Could you(?: please)?) (?:send|provide|share|forward)\b(?<o>.*)$", RegexOptions.IgnoreCase) is { Success: true } ask && Words(ask.Groups["o"].Value).Where(w => w.Length > 3).ToList() is { Count: > 0 } o && o.Count(w => around.Contains(w, StringComparison.OrdinalIgnoreCase)) * 2 >= o.Count && Regex.IsMatch(around, @"\b(?:send|provide|share|forward)\b", RegexOptions.IgnoreCase);
        // Experience and excuses that nobody mentioned are left open.
        NextIdea Honest(NextIdea x)
        {
            var t = x.Text; if (!Regex.IsMatch(text, @"\bexperience", RegexOptions.IgnoreCase)) t = Regex.Replace(t, @"\b(?<h>have|had|gained|with)\s+(?!any\b|\[)[^,.;!?\[]*\bexperienced?\b[^,.;!?]*", m => m.Groups["h"].Value + " [your experience]", RegexOptions.IgnoreCase);
            t = Regex.Replace(t, @"\b(?:I|we)(?:'ll| will|'m|'re| am| are)?(?: be)? (?:on (?:leave|vacation|holiday|a (?:business )?trip)|travell?ing|out of (?:town|the office)|away|sick|ill)\b[^,.;!?]*", m => text.Contains(m.Value, StringComparison.OrdinalIgnoreCase) ? m.Value : "[your reason]", RegexOptions.IgnoreCase);
            return t == x.Text ? x : new(t, "（方括号里请填真实情况）" + x.Zh);
        }
        // The writer asks for an extension: "I will extend the deadline" is what the other person would say. And nobody asks twice.
        bool OtherSide(string idea) => Requests().IsMatch(text) && (Requests().IsMatch(idea) && Regex.IsMatch(idea, @"\b(?:extension|request|permission|possible|allow)\b", RegexOptions.IgnoreCase) || Regex.IsMatch(idea, @"\b(?:I|we)(?:'ll| will| can| am| are)?(?: happy to| able to| glad to)?\s+(?:extend|grant|approve|allow|permit|accept|give you|offer you|understand (?:your|the) (?:situation|request|concern))\b", RegexOptions.IgnoreCase));
        // "We are still waiting for the payment" is what the other person wrote.
        bool Theirs(string idea) => !idea.Contains('[') && Words(idea) is var w && TextTools.Sentences(around).Select(z => Words(around.Substring(z.Start, z.Length))).Any(z => w.Count(z.Contains) > w.Count * .6 && w.Count > 6);
        // Asked whether something is fatal: the answer is the writer's.
        bool Decides(string idea) => !idea.Contains('?') && around.Length > 0 && Regex.IsMatch(idea, @"\b(?:I (?:believe|think|find|consider)|(?:is|are|does|do|appears?|seems?)(?: not)?\b[^.]*\b(?:fatal|valid|correct|wrong|sufficient|serious|acceptable|sound|affects?|convincing))\b", RegexOptions.IgnoreCase) && Words(idea).Where(w => w.Length > 4).Count(w => !Words(text).Contains(w)) > 2;
        // What the writer likes, has or is, only the writer knows; a blank in [brackets] is fine.
        bool AboutMe(string idea) => !idea.Contains('[') && Regex.Matches(idea, @"\b(?:I(?:'m| am) (?:\d|from|in|a |an )|I (?:live|like|love|have|eat|play|study|work|usually|often|enjoy|prefer) (?!to hear|to know|to see|any|a question|some questions|attached|received)|my (?:favou?rite|dog|cat|pet|family|school|hobb\w+|sister|brother|father|mother|friend\w*|city|hometown)\b)[^,.!?]*", RegexOptions.IgnoreCase).Any(m => Words(m.Value) is var w && w.Count(x => !Words(text).Contains(x)) > 1)
            || Regex.IsMatch(idea, @"\b(?:language model|AI assistant|ability to (?:read|write)|can(?:no|')t (?:respond|read|write))\b", RegexOptions.IgnoreCase);
        // A day or a reason that the writer did not give is not for the program to choose.
        bool NewFact(string idea) => Regex.Matches(idea, @"\b(?:(?:mon|tues|wednes|thurs|fri|satur|sun)day|january|february|march|april|june|july|august|september|october|november|december|tomorrow|tonight)\b", RegexOptions.IgnoreCase).Any(m => !text.Contains(m.Value, StringComparison.OrdinalIgnoreCase))
            || Regex.Matches(idea, @"\b\d{1,2}(?:st|nd|rd|th)?\b").Any(m => Regex.IsMatch(idea[..m.Index], @"day\s+$|\b(?:until|by|on|before)\s+$", RegexOptions.IgnoreCase) && !Regex.IsMatch(text, @"\b" + m.Value + @"\b"))
            || Regex.IsMatch(idea, @"\b(?:because|as|since|due to)\b.*\b(?:my|I|family|ill\w*|sick|commitment|appointment)\b", RegexOptions.IgnoreCase) && Regex.IsMatch(text, @"\b(?:because|due to|since|sick|ill|cold|flu|hospital)\b", RegexOptions.IgnoreCase);

        static IEnumerable<NextIdea> Read(string s) => s.Split('\n').Select(l => Regex.Replace(l.Trim(), @"^(?:\d+[.)]|[-*•])\s*", "")).Where(l => l.Contains("||")).Select(l => l.Split("||", 2)).Select(x => new NextIdea(x[0].Trim().Trim('"'), x[1].Trim())).Where(x => x.Text.Length > 0 && !Regex.IsMatch(x.Text, @"\[[^\]]*\b(?:I|we|not know|unknown|specific)\b[^\]]*\]"));

        // An idea that says yes, or names a figure, for the writer is marked as such, and the figure stays open.
        NextIdea Marked(NextIdea x)
        {
            var t = Regex.Replace(x.Text, @"(?:(?:USD|EUR|GBP|RMB|CNY)\s?|[$€£¥])?\b\d[\d,.]*\d\b%?|\b\d\b%?", m => m.Value.Any(char.IsDigit) && (text.Contains(m.Value.Trim()) || x.Text.Contains('[') && around.Contains(m.Value.Trim()) || Regex.IsMatch(x.Text[..m.Index], @"\[[^\]]*$")) ? m.Value : "[…]");
            var yes = Regex.IsMatch(t, @"\b(?:we|I)(?:'ll| will| can| are happy to| are able to| would be happy to)?\s+(?:agree|accept|confirm|adjust|extend|approve|proceed|offer|reduce|lower|provide|send|set|sign|refund)\b|\bas agreed\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(t, @"\b(?:not|cannot|can't|unable|unfortunately)\b", RegexOptions.IgnoreCase);
            var zh = Regex.Replace(x.Zh, @"\d[\d,.]*\d|\d", m => t.Contains(m.Value, StringComparison.Ordinal) || Regex.IsMatch(x.Zh[(m.Index + m.Length)..], @"^\s*[月日号点]") && !t.Contains("[…]", StringComparison.Ordinal) ? m.Value : "［…］");
            return new(t, yes && !x.Zh.StartsWith("若", StringComparison.Ordinal) ? "（这是一个承诺）" + zh : zh);
        }
        bool AlreadySaid(string idea)
        {
            var words = Words(idea); if (words.Count == 0) return true;
            return TextTools.Sentences(text).Select(s => Words(text.Substring(s.Start, s.Length))).Any(s => words.Count(s.Contains) > words.Count * .7);
        }
        static HashSet<string> Words(string s) => Regex.Matches(s.ToLowerInvariant(), @"[a-z0-9']+").Select(m => m.Value).ToHashSet();
    }

    /// <summary>Grey text after the cursor. Runs while typing, therefore on this computer only.</summary>
    public async Task<string> CompleteAsync(string before, string around, Tone tone, CancellationToken ct)
    {
        before = Tail(before, 1500);
        if (!local.Ready || local.TooSlowForTyping || before.TrimEnd().Length < 12 || TextTools.IsMostlyCjk(Tail(before, 60)) || TextTools.IsCjk(before[^1])) return "";
        var line = before[(before.LastIndexOf('\n') + 1)..];
        if (Regex.IsMatch(line, @"^\s*(?:dear|hi|hello|hey)\b[^,]*$", RegexOptions.IgnoreCase) || Regex.Count(line, @"\w+") < 2) return "";
        if (Regex.IsMatch(before, @"\n\s*(?:(?:best|kind|warm|many)?\s*(?:regards|wishes|thanks)|best|cheers|thanks|thank you|yours(?: \w+)?|sincerely(?: yours)?|love|respectfully)\s*[,.]?\s*(?:\n[^\n]*){0,5}$", RegexOptions.IgnoreCase)) return "";      // name and company under a mail
        if (Regex.IsMatch(before.TrimEnd(), @"[.!?]$") && Regex.Count(before, @"\w+") < 14) return "";                    // too little to guess a whole new sentence
        if (Regex.IsMatch(line, @"\b(?:results?|findings|data|experiments?|simulations?|analys[ie]s|(?:table|figure|fig\.) \d+)\b[^.]{0,30}\b(?:show|indicate|suggest|demonstrate|reveal|confirm)(?:s|ed)?(?: that)?\s*$", RegexOptions.IgnoreCase)) return "";      // what was found is for the writer to say
        var trimmed = before.TrimEnd(' ');           // a trailing space makes the model produce odd tokens
        var inWord = trimmed.Length == before.Length && char.IsLetterOrDigit(before[^1]);
        var text = await local.ContinueAsync(trimmed, Prompts.Describe(tone), Tail(around, 900), 18, ct).ConfigureAwait(false);
        if (text.IndexOf('[') is >= 0 and var blank) text = text[..blank];
        text = Regex.Replace(Regex.Replace(text, @"[\u3400-\u9fff].*$", ""), @"^\s+", " ");
        // Stop at the end of the sentence, or at the last whole word.
        var end = Regex.Match(text, @"[.!?](?=\s|$)");
        if (end.Success) text = text[..(end.Index + 1)];
        else if (text.LastIndexOf(' ') is > 0 and var cut) text = text[..cut]; else return "";
        if (!end.Success) text = Regex.Replace(text, @"(?:[ ,]+(?:a|an|the|to|of|if|when|and|or|but|that|this|by|for|with|in|on|at|as|than|who|which|would|is|are|not|some|so|my|your|our|their|his|her|its|such|most|more|least|have|has|be))+[ ,]*$", "", RegexOptions.IgnoreCase);
        if (!end.Success && Regex.Count(text, @"\w+") < 2 && !Regex.IsMatch(text, @"^\s?[A-Za-z]{4,}\s?$")) return "";
        if (inWord && text.Length > 0 && char.IsLetterOrDigit(text[0]) && text.IndexOf(' ') is var w && w > 12) return "";
        if (!inWord && trimmed.Length < before.Length) text = text.TrimStart();
        else if (!inWord && text.Length > 0 && char.IsLetterOrDigit(text[0]) && trimmed.Length == before.Length) text = " " + text;
        if (!before.Contains('’')) text = text.Replace('’', '\'');
        // Never suggest facts that nobody wrote.
        if (Regex.IsMatch(text, @"\d{2,}|https?:|@|\[\d|\\cite|et al\.|\[[A-Z]|\b(?:Section|Table|Figure) \d") || Regex.IsMatch(text, @"\b(?:tomorrow|tonight|(?:Mon|Tues|Wednes|Thurs|Fri|Satur|Sun)day|January|February|March|April|June|July|August|September|October|November|December)\b") || text.Trim().Length < 3) return "";
        var own = Regex.Matches(trimmed.ToLowerInvariant(), @"[a-z']+").Select(m => m.Value).TakeLast(14).ToList(); var said = Regex.Matches(text.ToLowerInvariant(), @"[a-z']+").Select(m => m.Value).ToList();
        if (said.Count > 0 && own.Count > 3 && said.Zip(said.Skip(1)).Any(p => own.Zip(own.Skip(1)).TakeLast(9).Contains(p) && p.First.Length + p.Second.Length > 4 && said.Count < 6)) return "";       // the writer's own words again
        var last = Regex.Match(trimmed, @"\w+(?:\s+\w+){2}$").Value;
        return last.Length > 0 && text.Contains(last, StringComparison.OrdinalIgnoreCase) ? "" : text;
    }

    private static string Tail(string s, int n) => s.Length <= n ? s : s[^n..];

    internal static string Clean(string answer, string original)
    {
        answer = Regex.Replace(answer, @"(?s)<think>.*?</think>", "").Replace("<text>", "").Replace("</text>", "").Trim();
        if (answer.StartsWith("```") && !original.Contains("```")) answer = Regex.Replace(answer, @"^```\w*\n|\n?```$", "");
        if (!original.Contains('’')) answer = answer.Replace('’', '\'');
        if (!original.Contains('$')) answer = Regex.Replace(answer, @"\$\s*([^$\n]{1,60}?)\s*\$", "$1");          // the model writes formulas as LaTeX
        if (!original.Contains('“')) answer = answer.Replace('“', '"').Replace('”', '"');
        if (answer.Length > 1 && answer[0] == '"' && answer[^1] == '"' && original.TrimStart()[..1] != "\"") answer = answer[1..^1];
        var lead = original[..(original.Length - original.TrimStart().Length)]; var trail = original[original.TrimEnd().Length..];
        return lead + answer.Trim() + trail;
    }

    internal static List<(string Body, string Gap)> Chunks(string text, int limit)
    {
        var parts = Regex.Matches(text, @"(?s)(.+?)(\n\s*\n|\n|$)").Select(m => (Body: m.Groups[1].Value, Gap: m.Groups[2].Value)).ToList(); var result = new List<(string, string)>();
        string body = "", gap = "";
        foreach (var p in parts)
        {
            if (body.Length > 0 && body.Length + p.Body.Length > limit) { result.Add((body, gap)); body = gap = ""; }
            body += (body.Length > 0 ? gap : "") + p.Body; gap = p.Gap;
        }
        if (body.Length > 0) result.Add((body, gap));
        return result;
    }
}
