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
public sealed class Assistant(LocalModel local, Cloud cloud, Func<CloudConfig?> config)
{
    public string EngineName => config() is { } c ? c.Model : "本地模型";
    public bool UsesCloud => config() is not null;

    private async IAsyncEnumerable<string> RunAsync(UserAction action, string system, string user, int maxTokens, [EnumeratorCancellation] CancellationToken ct)
    {
        if (config() is { } c) { await foreach (var p in cloud.GenerateAsync(c, action, system, user, maxTokens, ct).ConfigureAwait(false)) yield return p; yield break; }
        if (!await local.EnsureAsync(ct).ConfigureAwait(false)) throw new CloudException(local.Installed ? "本地模型没有启动成功，可在设置里改用 API" : "还没有安装本地模型。请在设置里下载，或填写 API");
        await foreach (var p in local.ChatAsync(system, null, user, maxTokens, 0.3, ct).ConfigureAwait(false)) yield return p;
    }

    /// <summary>Long texts go paragraph group by paragraph group, so that nothing is cut off.</summary>
    public async Task<RewriteResult> RewriteAsync(UserAction action, string text, string goal, Tone tone, IProgress<double>? progress, CancellationToken ct)
    {
        var limit = UsesCloud ? 12000 : 2500; var chunks = Chunks(text, limit); var result = new StringBuilder(); var done = 0;
        foreach (var (body, gap) in chunks)
        {
            if (!TextTools.HasEnglish(body) || TextTools.IsMostlyCjk(body)) result.Append(body);
            else
            {
                var answer = await OnceAsync(body).ConfigureAwait(false);
                // Lost a number or a citation: once more, naming what must stay.
                var lost = TextTools.Lost(body, answer);
                if (lost.Count > 0) { var again = await OnceAsync(body, lost).ConfigureAwait(false); if (TextTools.Lost(body, again).Count < lost.Count) answer = again; }
                result.Append(answer);
            }
            result.Append(gap); progress?.Report((double)++done / chunks.Count);
        }
        var final = result.ToString();
        return new RewriteResult(final, Edits.Diff(text, final), TextTools.Lost(text, final), EngineName);

        async Task<string> OnceAsync(string body, List<string>? keep = null)
        {
            var sb = new StringBuilder(); var system = Prompts.Rewrite(goal, tone) + (keep is null ? "" : " These must appear unchanged: " + string.Join(" ; ", keep.Take(20)));
            await foreach (var p in RunAsync(action, system, $"<text>\n{body}\n</text>", body.Length / 2 + 300, ct).ConfigureAwait(false)) sb.Append(p);
            return Clean(sb.ToString(), body);
        }
    }

    public async Task<ReviewResult> ReviewAsync(UserAction action, string text, Tone tone, CancellationToken ct)
    {
        var sb = new StringBuilder();
        await foreach (var p in RunAsync(action, Prompts.Review(tone), $"<text>\n{text}\n</text>", text.Length / 2 + 900, ct).ConfigureAwait(false)) sb.Append(p);
        var parts = Regex.Split(sb.ToString().Trim(), @"\n\s*-{3,}\s*\n", RegexOptions.None, TimeSpan.FromSeconds(1));
        if (parts.Length < 2) return new ReviewResult(parts[0], null);
        var better = Clean(string.Join("\n", parts[1..]), text);
        return new ReviewResult(parts[0].Trim(), new RewriteResult(better, Edits.Diff(text, better), TextTools.Lost(text, better), EngineName));
    }

    /// <param name="around">The message being answered. Sent to a cloud service only if the user agreed to it.</param>
    public async Task<IReadOnlyList<NextIdea>> NextAsync(UserAction action, string text, string around, Tone tone, CancellationToken ct)
    {
        var sb = new StringBuilder(); var user = (around.Length > 0 ? $"<message_being_answered>\n{Tail(around, 2000)}\n</message_being_answered>\n" : "") + $"<text>\n{Tail(text, 4000)}\n</text>";
        await foreach (var p in RunAsync(action, Prompts.Next(tone), user, 400, ct).ConfigureAwait(false)) sb.Append(p);
        return sb.ToString().Split('\n').Select(l => Regex.Replace(l.Trim(), @"^(?:\d+[.)]|[-*•])\s*", "")).Where(l => l.Contains("||")).Select(l => l.Split("||", 2)).Select(x => new NextIdea(x[0].Trim().Trim('"'), x[1].Trim())).Where(x => x.Text.Length > 0 && !AlreadySaid(x.Text)).DistinctBy(x => x.Text).Take(3).ToList();

        bool AlreadySaid(string idea)
        {
            var words = Words(idea); if (words.Count == 0) return true;
            return TextTools.Sentences(text).Select(s => Words(text.Substring(s.Start, s.Length))).Any(s => words.Count(s.Contains) > words.Count * .7);
        }
        static HashSet<string> Words(string s) => Regex.Matches(s.ToLowerInvariant(), @"[a-z0-9']+").Select(m => m.Value).ToHashSet();
    }

    /// <summary>Grey text after the cursor. Runs while typing, therefore on this computer only.</summary>
    public async Task<string> CompleteAsync(string before, Tone tone, CancellationToken ct)
    {
        before = Tail(before, 1500);
        if (!local.Ready || local.TooSlowForTyping || before.TrimEnd().Length < 12 || TextTools.IsMostlyCjk(Tail(before, 60)) || TextTools.IsCjk(before[^1])) return "";
        var line = before[(before.LastIndexOf('\n') + 1)..];
        if (Regex.IsMatch(line, @"^\s*(?:dear|hi|hello|hey)\b[^,]*$", RegexOptions.IgnoreCase) || Regex.Count(line, @"\w+") < 2) return "";
        var trimmed = before.TrimEnd(' ');           // a trailing space makes the model produce odd tokens
        var inWord = trimmed.Length == before.Length && char.IsLetterOrDigit(before[^1]);
        var text = await local.ContinueAsync(trimmed, Prompts.Describe(tone), 18, ct).ConfigureAwait(false);
        text = Regex.Replace(Regex.Replace(text, @"[\u3400-\u9fff].*$", ""), @"^\s+", " ");
        // Stop at the end of the sentence, or at the last whole word.
        var end = Regex.Match(text, @"[.!?](?=\s|$)");
        if (end.Success) text = text[..(end.Index + 1)];
        else if (text.LastIndexOf(' ') is > 0 and var cut) text = text[..cut]; else return "";
        if (inWord && text.Length > 0 && char.IsLetterOrDigit(text[0]) && text.IndexOf(' ') is var w && w > 12) return "";
        if (!inWord && trimmed.Length < before.Length) text = text.TrimStart();
        else if (!inWord && text.Length > 0 && char.IsLetterOrDigit(text[0]) && trimmed.Length == before.Length) text = " " + text;
        if (!before.Contains('’')) text = text.Replace('’', '\'');
        // Never suggest facts that nobody wrote.
        if (Regex.IsMatch(text, @"\d{2,}|https?:|@|\[\d|\\cite|et al\.|\[[A-Z]") || text.Trim().Length < 3) return "";
        var last = Regex.Match(trimmed, @"\w+(?:\s+\w+){2}$").Value;
        return last.Length > 0 && text.Contains(last, StringComparison.OrdinalIgnoreCase) ? "" : text;
    }

    private static string Tail(string s, int n) => s.Length <= n ? s : s[^n..];

    internal static string Clean(string answer, string original)
    {
        answer = Regex.Replace(answer, @"(?s)<think>.*?</think>", "").Replace("<text>", "").Replace("</text>", "").Trim();
        if (answer.StartsWith("```") && !original.Contains("```")) answer = Regex.Replace(answer, @"^```\w*\n|\n?```$", "");
        if (!original.Contains('’')) answer = answer.Replace('’', '\'');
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
