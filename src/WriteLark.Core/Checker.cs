using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using WriteLark.Contracts;

namespace WriteLark.Core;

/// <summary>A local model that returns the corrected sentence. Never a cloud service: it runs while the user types.</summary>
public interface ISentenceCorrector
{
    bool Ready { get; }
    Task<string?> CorrectAsync(string sentence, CancellationToken ct);
}

/// <summary>
/// Two layers. Fast (Harper + own rules, always there) answers at once. Deep (local model, sentence by sentence) finds what
/// needs understanding. Paragraphs and sentences are cached, so typing only costs the sentence that changed.
/// </summary>
public sealed partial class Checker(HarperClient harper, WordBook book, SkipTracker skips, ISentenceCorrector? corrector = null, IEnumerable<string>? extraWords = null)
{
    // Harper rules that judge taste, or that were wrong on correct text in tests/corpus.
    private static readonly HashSet<string> Muted = ["Excellent", "HowTo", "LongSentences", "SpelledNumbers", "AvoidCurses", "BoringWords", "WordPressDotcom", "UseGenitive", "NoOxfordComma", "OxfordComma", "Hedging", "ExpandTimeShorthands", "ExpandMinimum", "ExpandMemoryShorthands", "Dashes", "EllipsisLength", "Spaces", "UnclosedQuotes", "UseTitleCase", "DiscourseMarkers", "MoreAdjective", "InformalWannaGonna"];
    private readonly HashSet<string> _known = new(extraWords ?? [], StringComparer.OrdinalIgnoreCase);
    private readonly EslRules _esl = new(book);
    private readonly StyleRules _style = new();
    private readonly ConcurrentDictionary<string, List<Issue>> _paragraphs = new(), _sentences = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _read = new();          // what the model made of each sentence
    private readonly SemaphoreSlim _parallel = new(2);

    /// <summary>The user's own words; replaced as a whole when the settings change.</summary>
    public IReadOnlySet<string> Personal { get; set; } = new HashSet<string>();
    public SkipTracker Skips => skips;
    public WordBook Book => book;
    public bool DeepReady => corrector?.Ready == true;

    [GeneratedRegex(@"[^\n\r\v]+")] private static partial Regex Paragraph();

    public async Task<CheckResult> CheckAsync(string text, FieldContext context, Tone tone, bool deep, CancellationToken ct = default)
    {
        var more = false; var issues = new List<Issue>(); var paragraphs = Paragraph().Matches(text).Where(p => TextTools.HasEnglish(p.Value) && !TextTools.IsMostlyCjk(p.Value)).ToList();
        if (paragraphs.Count > 0)
        {
            await FillFastAsync(paragraphs.Select(p => p.Value).Distinct().Where(p => !_paragraphs.ContainsKey(p)).ToList(), ct).ConfigureAwait(false);
            foreach (var p in paragraphs) if (_paragraphs.TryGetValue(p.Value, out var known)) issues.AddRange(known.Select(i => i with { Start = i.Start + p.Index }));
            if (deep && DeepReady) (issues, more) = await AddDeepAsync(text, issues, context.Caret, ct).ConfigureAwait(false);
            issues.AddRange(_style.Check(text, tone));
        }
        var hidden = TextTools.Protected(text);
        issues = issues.Where(i => !hidden.Any(h => h.Touches(i.Start, Math.Max(i.End, i.Start + 1))) && Wanted(text, i, tone)).ToList();
        issues = Merge(issues);
        var (show, skipped) = skips.Filter(context.DocId, context.Scope, issues);
        return new CheckResult(show, tone, Tips.For(text, tone, context), skipped, DeepReady, more);
    }

    private bool Wanted(string text, Issue i, Tone tone)
    {
        if (i.Kind == IssueKind.Spelling && (Personal.Contains(i.Original) || _known.Contains(i.Original))) return false;
        if (tone.Mode == WritingMode.Chat || tone.Level < 25)
        {   // Friends do not mind these.
            if (i.Rule is "capital" or "lower-i" or "punctuation" or "question-mark" or "however-comma" or "apostrophe" or "space-before-comma" or "missing") return false;
            if (i.Fixes.Count > 0 && i.Fixes[0].Text.Equals(i.Original, StringComparison.OrdinalIgnoreCase)) return false;
            if (i.Kind == IssueKind.Spelling && ChatWord().IsMatch(i.Original)) return false;
        }
        return true;
    }

    [GeneratedRegex(@"^(?:lol|lmao|rofl|omg|btw|idk|tbh|imo|imho|brb|cya|ya|yea|yeah|yep|nope|nah|thx|ty|np|pls|plz|gonna|wanna|gotta|kinda|sorta|lemme|gimme|dunno|cuz|coz|ur|u|r|bro|dude|sis|haha\w*|hehe\w*|hmm+|ahh*|ooh+|so{2,}|yes{2,}|no{2,}|we+ll|hey+|hi{2,}|luv|tmr|tmrw|tho|thru|bday|pic|pics|ikr|smh|fyi|asap|omw|ngl|fr|rn|jk|irl|ily|gn|gm|sup|wassup|y'all)$", RegexOptions.IgnoreCase)]
    private static partial Regex ChatWord();

    private async Task FillFastAsync(List<string> missing, CancellationToken ct)
    {
        if (missing.Count == 0) return;
        if (_paragraphs.Count > 3000) _paragraphs.Clear();
        // One call for all of them: Harper is quicker with one long text than with many short ones.
        var starts = new List<int>(); var all = new System.Text.StringBuilder();
        foreach (var p in missing) { starts.Add(all.Length); all.Append(p).Append("\n\n"); }
        var lints = await harper.CheckAsync(all.ToString(), ct).ConfigureAwait(false);
        for (var k = 0; k < missing.Count; k++)
        {
            var p = missing[k]; var from = starts[k]; var list = _esl.Check(p);
            foreach (var l in lints.Where(l => l.Start >= from && l.End <= from + p.Length))
                if (FromHarper(p, l with { Start = l.Start - from, End = l.End - from }) is { } issue && !list.Any(x => x.Overlaps(issue))) list.Add(issue);
            _paragraphs[p] = list;
        }
    }

    private Issue? FromHarper(string text, RawLint l)
    {
        if (Muted.Contains(l.Code) || l.End <= l.Start) return null;
        var old = text[l.Start..l.End];
        if (l.Code != "SpellCheck")
        {
            if (l.Fixes.Count == 0) return null;
            var (kind, rule, why) = Edits.Explain(old, l.Fixes[0], book);
            if (rule == "phrase" && l.Fixes[0].Split(' ').Length > 4) return null;
            return new Issue(l.Start, l.End - l.Start, kind, rule, old, l.Fixes.Take(3).Select(f => new Fix(f, book.Gloss(f))).ToList(), why, "harper");
        }
        if (l.Start > 1 && text[l.Start - 1] is '.' or '_' or '@' && char.IsLetterOrDigit(text[l.Start - 2]) || old.Contains('.')) return null;   // report.xlsx, i.i.d.
        if (old.Any(c => char.IsDigit(c) || c is '_' or '/' or '\\') || old.Skip(1).Any(char.IsUpper)) return null;       // MCMC, iPhone, vaswani2017
        if (TextTools.IsCjk(old[0]) || book.Find(old) is { } e && (e.Rank > 0 || e.Lemma.Length > 0 && book.Find(e.Lemma)?.Forms.Values.Contains(e.Word, StringComparer.OrdinalIgnoreCase) == true)) return null;   // British spellings, technical words
        if (char.IsUpper(old[0]) && !AtSentenceStart(text, l.Start) && !(old.Length >= 8 && l.Fixes.Any(f => char.IsUpper(f[0]) && Edits.Distance(f, old) <= 2 && book.Find(f) is not null))) return null;                                           // names
        if (char.IsUpper(old[0]) && !l.Fixes.Any(f => Edits.Distance(f.ToLowerInvariant(), old.ToLowerInvariant()) <= 2 && book.Find(f) is { Rank: > 0 and < 12000 })) return null;
        if (Regex.Match(old, @"^(\w+)['’](?:ve|d|ll|re|s)$") is { Success: true } c && (book.Find(c.Groups[1].Value) is not null || c.Groups[1].Length < 4)) return null;                     // how've, cc'd, Mum'll
        if (old.Contains('-') && old.Split('-').All(w => w.Length < 2 || book.Find(w) is not null)) return null;
        var fixes = l.Fixes.Where(f => char.IsUpper(old[0]) || !char.IsUpper(f[0]) || f.Contains('\'') || l.Fixes.All(x => char.IsUpper(x[0]))).Where(f => !l.Fixes.Any(o => f == o + "s" || f == o + "'s")).Select(f => TextTools.MatchCase(old, f)).Distinct()
            .OrderBy(f => Edits.Distance(f.ToLowerInvariant(), old.ToLowerInvariant()) + (book.Find(f) is { Rank: > 0 } r ? Math.Log10(r.Rank) / 3 : 2)).Take(3);
        return new Issue(l.Start, old.Length, IssueKind.Spelling, "spelling", old, fixes.Select(f => new Fix(f, book.Gloss(f))).ToList(), "拼写错误", "harper");
    }

    private static bool AtSentenceStart(string text, int at)
    {
        var i = at - 1; while (i >= 0 && (char.IsWhiteSpace(text[i]) || text[i] is '"' or '“' or '\'' or '(')) i--;
        return i < 0 || text[i] is '.' or '!' or '?' or ':' or '\n';
    }

    /// <summary>Long texts are read in turns of about half a second, starting where the user writes.</summary>
    private const int TurnMs = 550;

    private async Task<(List<Issue> Issues, bool More)> AddDeepAsync(string text, List<Issue> fast, int caret, CancellationToken ct)
    {
        var sentences = TextTools.Sentences(text).SelectMany(s => TextTools.EnglishParts(text, s)).Where(s => s.Length is >= 6 and <= 700).Where(s => { var t = text.Substring(s.Start, s.Length); return TextTools.HasEnglish(t) && !TextTools.IsMostlyCjk(t) && t.Contains(' '); }).ToList();
        var found = new List<Issue>?[sentences.Count]; var clock = System.Diagnostics.Stopwatch.StartNew(); var left = false;
        await Task.WhenAll(Enumerable.Range(0, sentences.Count).OrderBy(k => caret < sentences[k].Start ? sentences[k].Start - caret : Math.Max(0, caret - sentences[k].End)).Select(async k =>
        {
            var sentence = text.Substring(sentences[k].Start, sentences[k].Length);
            if (_sentences.TryGetValue(sentence, out var known)) { found[k] = known; return; }
            await _parallel.WaitAsync(ct).ConfigureAwait(false);
            try { if (clock.ElapsedMilliseconds > TurnMs) left = true; else found[k] = await DeepAsync(sentence, ct).ConfigureAwait(false); }
            finally { _parallel.Release(); }
        })).ConfigureAwait(false);
        var result = new List<Issue>(fast);
        for (var k = 0; k < sentences.Count; k++)
        {
            if (found[k] is not { } list) continue;
            var s = sentences[k];
            foreach (var d in list.Select(i => i with { Start = i.Start + s.Start }))
            {
                var at = result.FindIndex(x => x.Overlaps(d) || x.Source == "rules" && d.Start <= x.End + 1 && d.End >= x.Start - 1);      // side by side: likely the same mistake, corrected in two ways
                if (at < 0) { result.Add(d); continue; }
                var other = result[at];
                if (other.Source == "rules") continue;
                if (other.Kind == IssueKind.Spelling && (other.Start, other.Length) == (d.Start, d.Length) && d.Fixes.Count > 0)
                    // The model knows the context: its word goes first.
                    result[at] = other with { Fixes = [d.Fixes[0], .. other.Fixes.Where(f => f.Text != d.Fixes[0].Text).Take(2)] };
                else if (other.Kind != IssueKind.Spelling) result[at] = d;
                else if (d.Start <= other.Start && d.End >= other.End) result[at] = d with { Kind = IssueKind.Spelling, Rule = "spelling", Why = d.Why == "拼写错误" ? d.Why : "拼写和语法：" + d.Why };
            }
            // A rare word that the model left as it is, and that no common word resembles closely, is a name or jargon and not a slip.
            if (_read.TryGetValue(text.Substring(s.Start, s.Length), out var after))
                result.RemoveAll(x => x.Source == "harper" && x.Kind == IssueKind.Spelling && x.Start >= s.Start && x.End <= s.End && Regex.IsMatch(after, $@"(?<!\w){Regex.Escape(x.Original)}(?!\w)") && !x.Fixes.Any(f => book.Find(f.Text) is { Rank: > 0 and < 9000 } && Edits.Distance(f.Text.ToLowerInvariant(), x.Original.ToLowerInvariant()) <= (x.Original.Length > 5 ? 1 : 0)));
            // Where the model read the sentence and saw nothing wrong, Harper's grammar guesses are dropped.
            result.RemoveAll(x => x.Source == "harper" && x.Kind != IssueKind.Spelling && x.Start >= s.Start && x.End <= s.End && x.Rule is not ("repeat" or "capital"));
        }
        return (result, left);
    }

    private async Task<List<Issue>?> DeepAsync(string sentence, CancellationToken ct)
    {
        if (_sentences.TryGetValue(sentence, out var known)) return known;
        if (await corrector!.CorrectAsync(sentence, ct).ConfigureAwait(false) is not { } better) return null;
        if (_sentences.Count > 5000) { _sentences.Clear(); _read.Clear(); }
        _read[sentence] = better; return _sentences[sentence] = FromModel(sentence, better);
    }

    /// <summary>Accepts only small corrections. A model that starts to rewrite, or touches numbers or LaTeX, is ignored.</summary>
    internal List<Issue> FromModel(string before, string after)
    {
        after = after.Trim();
        if (after.Length == 0 || after == before || after.Contains('\n') || TextTools.Lost(before, after).Count > 0) return [];
        // Typographic differences are not mistakes.
        if (!before.Contains('’')) after = after.Replace('’', '\''); else after = Regex.Replace(after, @"(?<=\w)'(?=\w)", "’");
        if (!before.Contains('“')) after = after.Replace('“', '"').Replace('”', '"');
        if (!before.Contains('—')) after = after.Replace("—", "-");
        var edits = Edits.Diff(before, after); var words = Math.Max(1, before.Count(char.IsWhiteSpace) + 1);
        if (edits.Sum(e => e.Old.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length) > Math.Max(4, words * 0.6)) return [];
        var list = new List<Issue>();
        foreach (var e in edits)
        {
            if (e.Old == e.Text || SameWord(e.Old, e.Text)) continue;
            if (e.Start + e.Length == before.Length && e.Text.TrimEnd('.', '!') == e.Old.TrimEnd('.', '!')) continue;     // a missing full stop while typing
            if (IsName(before, e) || IsTaste(before, e)) continue;
            var (kind, rule, why) = Edits.Explain(e.Old, e.Text, book);
            list.Add(new Issue(e.Start, e.Length, kind, rule, e.Old, [new Fix(e.Text, book.Gloss(e.Text))], why, "model"));
        }
        return list;
    }

    /// <summary>colour/color, don't/do not, ok/okay: a matter of taste, not a mistake.</summary>
    private static bool SameWord(string a, string b)
    {
        static string N(string s) => Regex.Replace(Regex.Replace(s.ToLowerInvariant().Replace('’', '\''), "n't\\b", " not").Replace("ca not", "cannot").Replace("wo not", "will not").Replace("can not", "cannot"), "'(m|re|ll|ve)\\b", m => m.Groups[1].Value switch { "m" => " am", "re" => " are", "ll" => " will", _ => " have" })
            .Replace("isation", "ization").Replace("ise", "ize").Replace("ising", "izing").Replace("our", "or").Replace("ogue", "og").Replace("tre", "ter").Replace("lling", "ling").Replace("lled", "led");
        return a != b && N(a) == N(b) && !a.Equals(b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Correct in good English, whatever the model prefers: no serial comma, "suggest that he go", "the jury have".</summary>
    private static bool IsTaste(string text, Edit e)
    {
        var after = text[(e.Start + e.Length)..];
        if (e.Text.TrimEnd() == e.Old.TrimEnd() + "," && Regex.IsMatch(after, @"^\s*(?:and|or|but|because)\b") || e.Text.Trim() == "," && Regex.IsMatch(after, @"^\s*(?:and|or)\b")) return true;
        var sentence = text[..e.Start];
        if (Regex.IsMatch(e.Text, "^" + Regex.Escape(e.Old) + "e?s$") && Regex.IsMatch(sentence, @"\b(?:essential|important|vital|necessary|crucial|imperative|suggest\w*|recommend\w*|insist\w*|request\w*|demand\w*|propos\w*|requir\w*)\s+that\b[^.!?;]*$", RegexOptions.IgnoreCase)) return true;
        return e.Old is "have" or "are" or "were" && e.Text is "has" or "is" or "was" && Regex.IsMatch(sentence, @"\b(?:jury|team|committee|staff|government|family|police|crew|audience|board|public|couple|band|club|company|majority|number of \w+)\s+$", RegexOptions.IgnoreCase);
    }

    private bool IsName(string text, Edit e) => e.Old.Length > 1 && !e.Old.Contains(' ') && char.IsUpper(e.Old[0]) && !AtSentenceStart(text, e.Start) && book.Find(e.Old) is null && !e.Text.Equals(e.Old, StringComparison.OrdinalIgnoreCase);

    /// <summary>One underline per place: rules first, then the model, spelling before style.</summary>
    private static List<Issue> Merge(List<Issue> all)
    {
        var kept = new List<Issue>();
        foreach (var i in all.OrderBy(i => i.Kind == IssueKind.Style ? 2 : i.Source == "rules" ? 0 : 1).ThenBy(i => i.Start))
            if (!kept.Any(k => k.Overlaps(i))) kept.Add(i);
        return kept.OrderBy(i => i.Start).ToList();
    }
}
