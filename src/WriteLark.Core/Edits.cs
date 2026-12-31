using System.Text.RegularExpressions;
using WriteLark.Contracts;

namespace WriteLark.Core;

/// <summary>Replace Length characters at Start by Text.</summary>
public sealed record Edit(int Start, int Length, string Old, string Text);

/// <summary>Turns "before / after" into single changes, and explains each of them in Chinese.</summary>
public static partial class Edits
{
    [GeneratedRegex(@"\\?[\p{L}\p{N}]+(?:['’\-][\p{L}\p{N}]+)*|\s+|.", RegexOptions.Singleline)] private static partial Regex Token();

    /// <summary>Smallest word-level changes that turn a into b. Neighbouring changes separated by one space become one.</summary>
    public static List<Edit> Diff(string a, string b)
    {
        var x = Token().Matches(a).Select(m => m.Value).ToArray(); var y = Token().Matches(b).Select(m => m.Value).ToArray();
        int head = 0; while (head < x.Length && head < y.Length && x[head] == y[head]) head++;
        int tail = 0; while (tail < x.Length - head && tail < y.Length - head && x[^(tail + 1)] == y[^(tail + 1)]) tail++;
        int n = x.Length - head - tail, m = y.Length - head - tail;
        if (n == 0 && m == 0) return [];
        if ((long)n * m > 4_000_000) { var s = string.Concat(x[..head]).Length; var o = string.Concat(x[head..^tail]); return [new Edit(s, o.Length, o, string.Concat(y[head..^tail]))]; }
        var lcs = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--) for (var j = m - 1; j >= 0; j--)
            lcs[i, j] = x[head + i] == y[head + j] ? lcs[i + 1, j + 1] + (string.IsNullOrWhiteSpace(x[head + i]) ? 1 : 4) : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        var raw = new List<(int Start, string Old, string New)>(); var at = string.Concat(x[..head]).Length;
        string old = "", neu = ""; var from = at; int p = 0, q = 0;
        void Flush() { if (old.Length + neu.Length > 0) raw.Add((from, old, neu)); old = neu = ""; }
        while (p < n || q < m)
        {
            if (p < n && q < m && x[head + p] == y[head + q]) { Flush(); at += x[head + p].Length; from = at; p++; q++; }
            else if (q >= m || p < n && lcs[p + 1, q] >= lcs[p, q + 1]) { old += x[head + p]; at += x[head + p].Length; p++; }
            else { neu += y[head + q]; q++; }
        }
        Flush();
        var merged = new List<(int Start, string Old, string New)>();
        foreach (var e in raw)
        {
            if (merged.Count > 0 && merged[^1] is var l && a[(l.Start + l.Old.Length)..e.Start] is " " && (l.Old.Trim().Length == 0 || e.Old.Trim().Length == 0 || l.New.Trim().Length == 0 || e.New.Trim().Length == 0))
                merged[^1] = (l.Start, l.Old + " " + e.Old, l.New + " " + e.New);
            else merged.Add(e);
        }
        // Two insertions around one word would claim the same word: join them.
        while (true)
        {
            var result = merged.Select(e => Anchor(a, e.Start, e.Old, e.New)).ToList();
            var clash = Enumerable.Range(1, Math.Max(0, result.Count - 1)).FirstOrDefault(i => result[i].Start < result[i - 1].Start + result[i - 1].Length || result[i].Start == result[i - 1].Start);
            if (clash == 0) return result;
            var (l, r) = (merged[clash - 1], merged[clash]); var between = a[(l.Start + l.Old.Length)..r.Start];
            merged[clash - 1] = (l.Start, l.Old + between + r.Old, l.New + between + r.New); merged.RemoveAt(clash);
        }
    }

    /// <summary>A pure insertion gets the following (or previous) word, so that there is something to underline.</summary>
    private static Edit Anchor(string a, int start, string old, string neu)
    {
        while (old.Length > 0 && neu.Length > 0 && char.IsWhiteSpace(old[0]) && old[0] == neu[0]) { start++; old = old[1..]; neu = neu[1..]; }
        while (old.Length > 0 && neu.Length > 0 && char.IsWhiteSpace(old[^1]) && old[^1] == neu[^1]) { old = old[..^1]; neu = neu[..^1]; }
        if (old.Trim().Length > 0) return new Edit(start, old.Length, old, neu);
        var end = start + old.Length;
        var punctuation = neu.TrimStart().Length > 0 && !char.IsLetterOrDigit(neu.TrimStart()[0]) && neu.TrimStart()[0] is not ('(' or '"' or '“' or '\\' or '$');
        if (punctuation || end >= a.Length || Regex.Match(a[end..], @"^\s*[\p{L}\p{N}]+") is not { Success: true } next)
        {
            var word = Regex.Match(a[..start], @"[\p{L}\p{N}'’\-]+$|\S$");
            return word.Success ? new Edit(word.Index, end - word.Index, a[word.Index..end], word.Value + neu) : new Edit(start, old.Length, old, neu);
        }
        return new Edit(start, old.Length + next.Length, a[start..(end + next.Length)], neu + next.Value);
    }

    /// <summary>Keeps findings at their words after the text changed; those in the changed part go.</summary>
    public static List<Issue> Shift(IEnumerable<Issue> issues, string before, string after)
    {
        int a = 0, max = Math.Min(before.Length, after.Length); while (a < max && before[a] == after[a]) a++;
        int b = 0; while (b < max - a && before[^(b + 1)] == after[^(b + 1)]) b++;
        var end = before.Length - b; var shift = after.Length - before.Length;
        // "answer" that became "answers" is another word, although the change came after its last letter.
        bool Whole(int start, int length) => length == 0 || !(start + length < after.Length && Letter(after[start + length]) && Letter(after[start + length - 1])) && !(start > 0 && Letter(after[start - 1]) && Letter(after[start]));
        static bool Letter(char c) => char.IsLetterOrDigit(c);
        return issues.Where(i => i.End < a || i.Start > end || i.End == a && Whole(i.Start, i.Length) || i.Start == end && Whole(i.Start + shift, i.Length)).Select(i => i.Start >= end ? i with { Start = i.Start + shift } : i).ToList();
    }

    public static string Apply(string text, IEnumerable<Edit> edits)
    {
        foreach (var e in edits.OrderByDescending(e => e.Start)) text = text.Remove(e.Start, e.Length).Insert(e.Start, e.Text);
        return text;
    }

    private static readonly HashSet<string> Articles = ["a", "an", "the"];
    private static readonly HashSet<string> Prepositions = [.. "in on at to for of with by from about into onto over under between among through during against within without as than off out up".Split(' ')];
    private static readonly (HashSet<string> Words, string Why)[] Pronouns =
    [
        (["my", "your", "his", "its", "our", "their"], "后面有名词，要用表示“……的”的形式"), (["i", "you", "he", "she", "it", "we", "they"], "作主语，要用主格代词"), (["me", "him", "her", "us", "them"], "在动词或介词后面，要用宾格代词"),
        (["mine", "yours", "hers", "ours", "theirs"], "后面没有名词，要用 mine / yours 这类形式"), (["myself", "yourself", "himself", "herself", "itself", "ourselves", "yourselves", "themselves"], "指回主语自己，要用反身代词"),
    ];
    private static readonly HashSet<string> Be = ["am", "is", "are", "was", "were", "be", "been", "being"];
    private static readonly HashSet<string> Aux = [.. "do does did have has had will would can could should".Split(' ')];

    /// <summary>Kind, rule id and a one-line Chinese reason for a correction made by a model.</summary>
    /// <summary>The quick look must not replace what the thorough one knows: "eated" was "ate" and does not become "eater" for a second.</summary>
    public static List<Issue> Keep(IReadOnlyList<Issue> quick, IReadOnlyList<Issue> known, string text)
    {
        var old = known.Where(o => o.End <= text.Length && text.Substring(o.Start, o.Length) == o.Original).ToList();
        var stay = old.Where(o => o.Source == "model" && !quick.Any(q => q.Source == "rules" && o.Overlaps(q)) || quick.Any(q => q.Start == o.Start && q.Original == o.Original)).ToList();
        return [.. stay, .. quick.Where(q => !stay.Any(q.Overlaps))];
    }

    public static bool IsVerbRule(string rule) => rule is "he-verb" or "agreement" or "tense" or "verb-form";

    public static (IssueKind Kind, string Rule, string Why) Explain(string old, string neu, WordBook book)
    {
        static string[] W(string s) => Regex.Matches(s, @"[\p{L}\p{N}]+(?:['’\-][\p{L}\p{N}]+)*").Select(m => m.Value).ToArray();
        var ow = W(old); var nw = W(neu); var a = ow.Select(w => w.ToLowerInvariant()).ToList(); var b = nw.Select(w => w.ToLowerInvariant()).ToList();
        if (ow.SequenceEqual(nw)) return (IssueKind.Grammar, "punctuation", "标点或空格需要调整");
        if (a.SequenceEqual(b)) return (IssueKind.Grammar, "capital", "大小写：句首、专有名词和 I 要大写");
        if (a.Count == b.Count + 1 && a.Zip(a.Skip(1)).Any(p => p.First == p.Second)) return (IssueKind.Grammar, "repeat", "单词重复了");
        var gone = a.Except(b).ToList(); var came = b.Except(a).ToList();
        if (gone.Count == 1 && came.Count == 1 && (came[0] == gone[0] + "'s" || came[0] == gone[0] + "s'" || came[0] == gone[0] + "'")) return (IssueKind.Grammar, "possessive", "所有格：表示“……的”，要加 's");
        if (came.Contains("to") && b.IndexOf("to") is var to)
        {
            var next = to + 1 < b.Count ? b[to + 1] : ""; var before = to > 0 ? b[to - 1] : "";
            if (next.Length > 0 && book.Find(next) is { } v && v.Is('v') && book.BaseOf(next) == next && !v.Is('i')) return (IssueKind.Grammar, "verb-form", "这里用不定式：to + 动词原形");
            if (before.Length > 0) return (IssueKind.Grammar, "preposition", $"固定搭配：{before} 后面要加 to");
        }
        if (gone.Count == 1 && came.Count == 1 && gone[0] is "have" or "has" && came[0] is "am" or "is" or "are") return (IssueKind.Grammar, "word-choice", "说年龄、身份、状态用 be 动词，不用 have");
        if (gone.Contains("would") && came.Contains("had")) return (IssueKind.Grammar, "conditional", "if 从句里不用 would：说没有发生的事用 had + 过去分词");
        if (gone.Count == 1 && came.Count == 1 && came[0] == "which" && gone[0] is "this" or "it" or "that") return (IssueKind.Grammar, "run-on", "两个句子不能只用逗号连接，这里用 which 引出后半句");
        if (gone.Count == 1 && came.Count == 1 && gone[0].EndsWith("ed") && came[0].Length > 1 && book.BaseOf(came[0]) is var irregular && irregular != came[0] && (gone[0] == irregular + "ed" || gone[0] == irregular + "d")) return (IssueKind.Grammar, "tense", $"不规则动词：{irregular} 的过去式 / 过去分词是 {came[0]}");
        if (gone.Count == 1 && came.Count == 1 && Regex.IsMatch(came[0], @"^\w+['’](?:m|s|re)$") && came[0].Split('\'', '’')[0] == gone[0]) return (IssueKind.Grammar, "missing", $"缺少 be 动词：{came[0]} = {gone[0]} {(came[0].EndsWith('m') ? "am" : came[0].EndsWith("re", StringComparison.Ordinal) ? "are" : "is")}");
        if (gone.Count == 1 && gone[0] == "peoples" && came.Count <= 1) return (IssueKind.Grammar, "number", "people 本身就是复数，不加 -s");
        if (gone.Count + came.Count > 0 && gone.Concat(came).All(Articles.Contains))
            return (IssueKind.Grammar, "article", came.Count == 0 ? "这里不需要冠词" : gone.Count > 0 ? came[0] == "the" ? "这里是特指或固定说法，用 the" : gone[0] == "the" ? "这里不是特指，用 " + came[0] : "看读音选 a / an：元音开头的读音前用 an（an hour），否则用 a（a useful book）" : came[0] == "the" ? "特指的事物前加 the" : "可数名词单数前要加冠词 a / an");
        if (gone.Count <= 1 && came.Count <= 1 && gone.Concat(came).Any() && gone.Concat(came).All(Prepositions.Contains))
            return (IssueKind.Grammar, "preposition", came.Count == 0 ? $"这里不需要介词 {gone[0]}" : gone.Count == 0 ? $"这里要加介词 {came[0]}" : $"固定搭配：这里用 {came[0]}，不用 {gone[0]}");
        if (gone.Count == 1 && came.Count == 1)
        {
            string o = gone[0], n = came[0]; var eo = book.Find(o); var en = book.Find(n);
            foreach (var (set, why) in Pronouns) if (set.Contains(n) && Pronouns.Any(p => p.Words.Contains(o))) return (IssueKind.Grammar, "pronoun", set.Contains(o) ? "代词要和它指代的人或物一致" : why);
            if (Be.Contains(o) && Be.Contains(n)) return (IssueKind.Grammar, "agreement", n is "was" or "were" && o is "is" or "are" or "am" ? "时态：这里说的是过去的事" : "be 动词要和主语的单复数一致");
            string lo = book.BaseOf(o), ln = book.BaseOf(n);
            if (eo is null && !o.Contains('\'')) return (IssueKind.Spelling, "spelling", "拼写错误");
            if (lo != ln && eo?.Forms.GetValueOrDefault('3') == n && eo.Is('v')) return (IssueKind.Grammar, "agreement", "主语是第三人称单数，动词要加 -s / -es");        // live -> lives, not the plural of life
            if (lo == ln || lo == n || ln == o)
            {
                var root = book.Find(lo == n ? n : ln); char kind = ' ';
                if (root is not null) foreach (var (k, f) in root.Forms) if (f == n && k is '3' or 's' or 'p' or 'd' or 'i' or 'r' or 't') { if (f == n) { kind = k; if (k != 's' || root.Is('n') && !root.Is('v')) break; } }
                if (n == root?.Word.ToLowerInvariant() && root.Forms.GetValueOrDefault('p') == o && root.Forms.GetValueOrDefault('d') == n) return (IssueKind.Grammar, "tense", "be / have 后面用过去分词；这个词的过去分词和原形相同");      // were ran -> were run
                if (n == root?.Word.ToLowerInvariant())
                    return root.Forms.GetValueOrDefault('s') == o && root.Is('n') && !root.Is('v') ? (IssueKind.Grammar, "number", "这里用名词单数") : (IssueKind.Grammar, "verb-form", "动词用原形：主语是 I / you / we / they 或复数，或者前面有助动词、to");
                if (kind is '3' or 's' && en is not null && en.Is('n') != en.Is('v')) kind = en.Is('n') ? 's' : '3';
                if (kind is 'p' or 'd' && root!.Forms.GetValueOrDefault('p') == root.Forms.GetValueOrDefault('d')) return (IssueKind.Grammar, "tense", "这里用过去式 / 过去分词");
                return kind switch
                {
                    '3' => (IssueKind.Grammar, "agreement", root!.Is('n') ? "加 -s：动词表示主语是 he / she / it 这类单数，名词表示复数" : "主语是第三人称单数，动词要加 -s / -es"),
                    's' => (IssueKind.Grammar, "number", root!.Is('v') ? "加 -s：动词表示主语是 he / she / it 这类单数，名词表示复数" : "这里用名词复数"),
                    'p' => (IssueKind.Grammar, "tense", "时态：这里用过去式"),
                    'd' => (IssueKind.Grammar, "tense", "这里用过去分词"),
                    'i' => (IssueKind.Grammar, "verb-form", "这里用动词的 -ing 形式"),
                    'r' => (IssueKind.Grammar, "comparison", "两者相比，用比较级"),
                    't' => (IssueKind.Grammar, "comparison", "三者以上，用最高级"),
                    _ => (IssueKind.Grammar, "word-form", "词形不对")
                };
            }
            if (n.EndsWith("ly") && n.StartsWith(o[..Math.Min(3, o.Length)])) return (IssueKind.Grammar, "word-form", "修饰动词或形容词要用副词");
            if (o.Length > 3 && n.Length > 3 && o[..3] == n[..3] && eo is not null && en is not null) return (IssueKind.Grammar, "word-form", "词性或词义不对，两个词容易混淆");
            if (Aux.Contains(o) && Aux.Contains(n)) return (IssueKind.Grammar, "agreement", "助动词要和主语、时态一致");
            if (Distance(o, n) <= 2) return (IssueKind.Grammar, "confusable", "两个词形近或音近，意思不同");
            return (IssueKind.Grammar, "word-choice", "这里用词不当");
        }
        if (came.Count == 0) return (IssueKind.Grammar, "extra", $"多余的词：{string.Join(' ', gone)}");
        if (gone.Count == 0) return (IssueKind.Grammar, "missing", $"缺少 {string.Join(' ', came)}");
        if (came.Contains("to") && gone.Count <= 1) return (IssueKind.Grammar, "verb-form", "这里用不定式 to + 动词原形");
        if (a.Order().SequenceEqual(b.Order())) return (IssueKind.Grammar, "order", "语序需要调整");
        return (IssueKind.Grammar, "phrase", "按英语习惯要这样说");
    }

    public static int Distance(string a, string b)
    {
        // Two neighbouring letters in the wrong order (recieve) count as one slip.
        var d = new int[a.Length + 1, b.Length + 1]; for (var i = 0; i <= a.Length; i++) d[i, 0] = i; for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
            {
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }
}
