using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using WriteLark.Contracts;

namespace WriteLark.Core;

/// <summary>A local model that returns the corrected sentence. Never a cloud service: it runs while the user types.</summary>
public interface ISentenceCorrector
{
    bool Ready { get; }
    Task<string?> CorrectAsync(string sentence, CancellationToken ct);
    /// <summary>A second reading with other instructions, for a sentence that the first one returned as it was.</summary>
    Task<string?> RecheckAsync(string sentence, CancellationToken ct) => Task.FromResult<string?>(null);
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
    private readonly ConcurrentDictionary<string, bool> _refused = new();       // the model rewrote these instead of correcting them: its silence means nothing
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
            // A long text is read in portions, beginning where the user is.
            var clock = System.Diagnostics.Stopwatch.StartNew(); var missing = paragraphs.Where(p => !_paragraphs.ContainsKey(p.Value)).OrderBy(p => context.Caret < p.Index ? p.Index - context.Caret : Math.Max(0, context.Caret - p.Index - p.Length)).Select(p => p.Value).Distinct().ToList();
            while (missing.Count > 0 && !more)
            {
                var n = 0; var size = 0; while (n < missing.Count && (n == 0 || size + missing[n].Length <= 5000)) size += missing[n++].Length;
                await FillFastAsync(missing[..n], ct).ConfigureAwait(false); missing.RemoveRange(0, n); more = missing.Count > 0 && clock.ElapsedMilliseconds > 400;
            }
            foreach (var p in paragraphs) if (_paragraphs.TryGetValue(p.Value, out var known)) issues.AddRange(known.Select(i => i with { Start = i.Start + p.Index }));
            // Also the quick look uses what the model has said about sentences that did not change.
            if (DeepReady && !more) (issues, more) = await AddDeepAsync(text, issues, context.Caret, ct, !deep).ConfigureAwait(false);
            issues.AddRange(_style.Check(text, tone));
        }
        var hidden = TextTools.Protected(text);
        issues = issues.Where(i => !hidden.Any(h => h.Touches(i.Start, Math.Max(i.End, i.Start + 1))) && Wanted(text, i, tone)).ToList();
        issues = Merge(issues);
        var (show, skipped) = skips.Filter(context.DocId, context.Scope, issues, text, tone.Mode is not (WritingMode.Academic or WritingMode.Essay or WritingMode.Business or WritingMode.Job), tone.Mode is WritingMode.Chat or WritingMode.Social);
        return new CheckResult(show, tone, Tips.For(text, tone, context), skipped, DeepReady, more);
    }

    private bool Wanted(string text, Issue i, Tone tone)
    {
        if (i.Kind == IssueKind.Spelling && (Personal.Contains(i.Original) || _known.Contains(i.Original))) return false;
        // The sentence is still being written: its end is not judged yet.
        if (text[Math.Min(text.Length, i.End)..].Trim().Length == 0 && i.Original.Trim() is "," or ";" or ":" or "-" or "–") return false;
        if (i.Rule == "capital" && (AfterShort().IsMatch(text.AsSpan(Math.Max(0, i.Start - 12), Math.Min(12, i.Start))) || i.Start > 0 && text[..i.Start].TrimEnd(' ') is { Length: > 0 } lead && TextTools.IsCjk(lead[^1]))) return false;
        if (i.Kind != IssueKind.Style && i.Original.Trim() is "u" or "U" or "ur" && i.Fixes.Count > 0 && !i.Fixes[0].Text.Trim().StartsWith("you", StringComparison.OrdinalIgnoreCase)) return false;
        if (i.Kind == IssueKind.Spelling && Stretched().IsMatch(i.Original) && tone.Mode is WritingMode.Chat or WritingMode.Social or WritingMode.General or WritingMode.Article) return false;
        if (tone.Level < 60 && i.Kind == IssueKind.Spelling && Regex.IsMatch(i.Original, "^(?:hbu|wbu|wyd|wya|appt|tmrw|tmr|gm|gn|luv|fam|msg|sry|sth|smth|abt|bday|pic|pics|vibin|lemme|ily|ofc|fyi|istg|smh)$", RegexOptions.IgnoreCase)) return false;
        if (tone.Mode == WritingMode.Social && tone.Level < 45 && i.Rule is "capital" or "lower-i") return false;
        if (tone.Mode == WritingMode.Chat && tone.Level < 45 || tone.Level < 25)
        {   // Friends do not mind these.
            if (i.Rule is "capital" or "lower-i" or "punctuation" or "question-mark" or "however-comma" or "apostrophe" or "space-before-comma" or "missing") return false;
            if (i.Fixes.Count > 0 && i.Fixes[0].Text.Equals(i.Original, StringComparison.OrdinalIgnoreCase)) return false;
            if (i.Kind != IssueKind.Style && ChatWord().IsMatch(i.Original.Trim())) return false;
        }
        return true;
    }

    [GeneratedRegex(@"^(?:lol|lmao|rofl|omg|btw|idk|tbh|imo|imho|brb|cya|ya|yea|yeah|yep|nope|nah|thx|ty|np|pls|plz|gonna|wanna|gotta|kinda|sorta|lemme|gimme|dunno|cuz|coz|ur|u|r|bro|dude|sis|haha\w*|hehe\w*|hmm+|ahh*|ooh+|so{2,}|yes{2,}|no{2,}|we+ll|hey+|hi{2,}|luv|tmr|tmrw|tho|thru|bday|pic|pics|ikr|smh|fyi|asap|omw|ngl|fr|rn|jk|irl|ily|n|sum|ttyl|k-?pop|smol|wuv|sm|dm|pov|af|ofc|obv|def|prob|probs|gonna|gn|gm|sup|wassup|y'all)$", RegexOptions.IgnoreCase)]
    private static partial Regex ChatWord();
    /// <summary>yummyyy, goooo, foood: stretched on purpose.</summary>
    [GeneratedRegex(@"([a-z])\1\1", RegexOptions.IgnoreCase)] private static partial Regex Stretched();
    [GeneratedRegex(@"(?:\bcf|\be\.g|\bi\.e|\bvs|\bal|\betc|\bapprox|\bresp|\bFig|\bEq|\bNo|\b[A-Z]\w{0,2}\.[A-Z]\w{0,3}|\b[MB](?:Eng|Sc))\.\s*$")] private static partial Regex AfterShort();

    private async Task FillFastAsync(List<string> missing, CancellationToken ct)
    {
        if (missing.Count == 0) return;
        if (_paragraphs.Count > 20_000) _paragraphs.Clear();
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
            var offers = kind == IssueKind.Spelling && !old.Contains(' ') ? Ranked(old, l.Fixes.Concat(Near(old))) : l.Fixes;
            return new Issue(l.Start, l.End - l.Start, kind, rule, old, offers.Take(3).Select(f => new Fix(f, book.Gloss(f, Edits.IsVerbRule(rule)))).ToList(), why, "harper");
        }
        if (l.Start > 1 && text[l.Start - 1] is '.' or '_' or '@' && char.IsLetterOrDigit(text[l.Start - 2]) || old.Contains('.')) return null;   // report.xlsx, i.i.d.
        if (old.Any(c => char.IsDigit(c) || c is '_' or '/' or '\\') || old.Skip(1).Any(char.IsUpper)) return null;       // MCMC, iPhone, vaswani2017
        if (TextTools.IsCjk(old[0]) || book.Find(old) is { } e && (e.Rank > 0 || e.Lemma.Length > 0 && book.Find(e.Lemma)?.Forms.Values.Contains(e.Word, StringComparer.OrdinalIgnoreCase) == true)) return null;   // British spellings, technical words
        if (char.IsUpper(old[0]) && !AtSentenceStart(text, l.Start) && !(old.Length >= 8 && l.Fixes.Any(f => char.IsUpper(f[0]) && Edits.Distance(f, old) <= 2 && book.Find(f) is not null))) return null;                                           // names
        if (char.IsUpper(old[0]) && !l.Fixes.Any(f => Edits.Distance(f.ToLowerInvariant(), old.ToLowerInvariant()) <= 2 && book.Find(f) is { Rank: > 0 and < 12000 })) return null;
        if (Regex.Match(old, @"^(\w+)['’](?:ve|d|ll|re|s)$") is { Success: true } c && (book.Find(c.Groups[1].Value) is not null || c.Groups[1].Length < 4)) return null;                     // how've, cc'd, Mum'll
        if (old.Contains('-') && old.Split('-').All(w => w.Length < 2 || book.Find(w) is not null)) return null;
        var fixes = l.Fixes.Concat(Near(old)).Where(f => char.IsUpper(old[0]) || !char.IsUpper(f[0]) || f.Contains('\'') || l.Fixes.All(x => char.IsUpper(x[0]))).Where(f => !l.Fixes.Any(o => f == o + "s" || f == o + "'s"));
        fixes = Ranked(old, fixes).Take(3);
        return new Issue(l.Start, old.Length, IssueKind.Spelling, "spelling", old, fixes.Select(f => new Fix(f, book.Gloss(f))).ToList(), "拼写错误", "harper");
    }

    /// <summary>The likeliest word first: few changes, common, only a doubled letter.</summary>
    private IEnumerable<string> Ranked(string old, IEnumerable<string> words) => words.Select(f => TextTools.MatchCase(old, f)).Distinct()
        .OrderBy(f => Edits.Distance(f.ToLowerInvariant(), old.ToLowerInvariant()) + (book.Find(f) is { Rank: > 0 } r ? Math.Log10(r.Rank) / 3 : 2) - (Swapped(f, old) ? .7 : 0) - (Doubled().Replace(f, "$1") == Doubled().Replace(old, "$1") ? .6 : 0));

    /// <summary>Common words that differ in one doubled letter ("untill", "stoped") or two swapped ones; Harper does not always offer them.</summary>
    private IEnumerable<string> Near(string old)
    {
        var w = old.ToLowerInvariant(); if (w.Length is < 4 or > 24) yield break; var seen = new HashSet<string>();
        for (var i = 0; i < w.Length; i++)
            foreach (var c in new[] { i > 0 && w[i] == w[i - 1] ? w.Remove(i, 1) : "", char.IsLetter(w[i]) ? w.Insert(i, w[i].ToString()) : "", i > 0 ? w[..(i - 1)] + w[i] + w[i - 1] + w[(i + 1)..] : "" })
                if (c.Length > 3 && c != w && seen.Add(c) && book.Find(c) is { } e && (e.Rank is > 0 and < 9000 || e.Lemma.Length > 0 && book.Find(e.Lemma) is { Rank: > 0 and < 6000 } root && root.Forms.Values.Contains(e.Word, StringComparer.OrdinalIgnoreCase))) yield return c;
    }

    /// <summary>The same letters in another order (wierdo, weirdo): a slip, however rare the word is.</summary>
    private static bool Swapped(string a, string b) => a.Length == b.Length && a.Length > 4 && Edits.Distance(a.ToLowerInvariant(), b.ToLowerInvariant()) == 1 && a.ToLowerInvariant().Order().SequenceEqual(b.ToLowerInvariant().Order());

    [GeneratedRegex(@"[""“”()\[\]]|(?<!\w)['‘’]|['’](?!\w)")] private static partial Regex Marks();

    [GeneratedRegex(@"([a-z])\1")] private static partial Regex Doubled();

    private static bool AtSentenceStart(string text, int at)
    {
        var i = at - 1; while (i >= 0 && (char.IsWhiteSpace(text[i]) || text[i] is '"' or '“' or '\'' or '(')) i--;
        return i < 0 || text[i] is '.' or '!' or '?' or ':' or '\n';
    }

    /// <summary>Long texts are read in turns of about half a second, starting where the user writes.</summary>
    private const int TurnMs = 550;

    private async Task<(List<Issue> Issues, bool More)> AddDeepAsync(string text, List<Issue> fast, int caret, CancellationToken ct, bool knownOnly = false)
    {
        var math = TextTools.Protected(text); var sentences = TextTools.Sentences(text).SelectMany(s => TextTools.EnglishParts(text, s, 6)).Where(s => s.Length is >= 6 and <= 700 && !math.Any(h => h.Start <= s.Start && s.End <= h.End)).Where(s => { var t = text.Substring(s.Start, s.Length); return TextTools.HasEnglish(t) && !TextTools.IsMostlyCjk(t) && t.Contains(' '); }).ToList();
        var found = new List<Issue>?[sentences.Count]; var clock = System.Diagnostics.Stopwatch.StartNew(); var left = false;
        await Task.WhenAll(Enumerable.Range(0, sentences.Count).OrderBy(k => caret < sentences[k].Start ? sentences[k].Start - caret : Math.Max(0, caret - sentences[k].End)).Select(async k =>
        {
            var sentence = text.Substring(sentences[k].Start, sentences[k].Length);
            var past = PastBefore(text, sentences, k);
            if (_sentences.TryGetValue(past + sentence, out var known)) { found[k] = known; return; }
            if (knownOnly) return;
            await _parallel.WaitAsync(ct).ConfigureAwait(false);
            try { if (clock.ElapsedMilliseconds > TurnMs) left = true; else found[k] = await DeepAsync(sentence, past, ct).ConfigureAwait(false); }
            finally { _parallel.Release(); }
        })).ConfigureAwait(false);
        var result = new List<Issue>(fast);
        for (var k = 0; k < sentences.Count; k++)
        {
            var s = sentences[k];
            if (found[k] is not { } list)
            {   // Maybe a name: it waits for the model.
                result.RemoveAll(x => x.Source == "harper" && x.Kind == IssueKind.Spelling && x.Start > s.Start && x.End <= s.End && char.IsUpper(x.Original[0]) && !AtSentenceStart(text, x.Start)); continue;
            }
            foreach (var d in list.Select(i => i with { Start = i.Start + s.Start }))
            {
                var at = result.FindIndex(x => x.Overlaps(d) || x.Source == "rules" && d.Rule != "tense" && d.Start <= x.End + 1 && d.End >= x.Start - 1);      // side by side: likely the same mistake, corrected in two ways
                if (at < 0) { result.Add(d); continue; }
                var other = result[at];
                if (other.Source == "rules") continue;
                if (other.Kind == IssueKind.Spelling && (other.Start, other.Length) == (d.Start, d.Length) && d.Fixes.Count > 0)
                    // The model knows the context: its word goes first.
                {
                    if (Swapped(other.Fixes[0].Text, other.Original) && !Swapped(d.Fixes[0].Text, other.Original) && text.Trim().Count(char.IsWhiteSpace) < 3) continue;      // one word alone has no context
                    var first = Form(text, d); if (first is not null && !other.Fixes.Any(f => f.Text == first)) first = null;
                    result[at] = other with { Fixes = [.. new[] { first is null ? d.Fixes[0] : other.Fixes.First(f => f.Text == first), d.Fixes[0] }.Concat(other.Fixes).DistinctBy(f => f.Text).Take(3)] };
                }
                else if (other.Kind != IssueKind.Spelling) result[at] = d;
                else if (d.Start <= other.Start && d.End >= other.End) result[at] = d with { Kind = IssueKind.Spelling, Rule = "spelling", Why = d.Why == "拼写错误" ? d.Why : "拼写和语法：" + d.Why };
            }
            // A rare word that the model left as it is, and that no common word resembles closely, is a name or jargon and not a slip.
            if (_read.TryGetValue(text.Substring(s.Start, s.Length), out var after))
                result.RemoveAll(x => x.Source == "harper" && x.Kind == IssueKind.Spelling && x.Start >= s.Start && x.End <= s.End && Regex.IsMatch(after, $@"(?<!\w){Regex.Escape(x.Original)}(?!\w)") && !x.Fixes.Any(f => Swapped(f.Text, x.Original)) && !x.Fixes.Any(f => book.Find(f.Text) is { Rank: > 0 } near && near.Rank < (x.Original.Length > 7 ? 40000 : 9000) && Edits.Distance(f.Text.ToLowerInvariant(), x.Original.ToLowerInvariant()) <= (x.Original.Length > 5 ? 1 : 0)));
            // Still shown, but not part of "correct everything": minimax -> minimal.
            if (after is not null) for (var x = 0; x < result.Count; x++)
                if (result[x] is { Source: "harper", Kind: IssueKind.Spelling } u && !u.Fixes.Take(1).Any(f => Swapped(f.Text, u.Original) || u.Original.Length > 7 && f.Text.Length == u.Original.Length + 1 && Edits.Distance(f.Text.ToLowerInvariant(), u.Original.ToLowerInvariant()) == 1) && u.Start >= s.Start && u.End <= s.End && Regex.IsMatch(after, $@"(?<!\w){Regex.Escape(u.Original)}(?!\w)")) result[x] = u with { Unsure = true };
            // Where the model read the sentence and saw nothing wrong, Harper's grammar guesses are dropped.
            if (!_refused.ContainsKey(text.Substring(s.Start, s.Length))) result.RemoveAll(x => x.Source == "harper" && x.Kind != IssueKind.Spelling && x.Start >= s.Start && x.End <= s.End && x.Rule is not ("repeat" or "capital"));
        }
        return (result, left);
    }

    [GeneratedRegex(@"\b(?:yesterday|last (?:night|week|month|year|summer|winter|spring|autumn|weekend|\w+day)|\w+ (?:days?|weeks?|months?|years?) ago|the other day|when I was (?:a |in )|in (?:19|20)\d\d)\b", RegexOptions.IgnoreCase)] private static partial Regex PastTime();
    [GeneratedRegex(@"\b(?:now|today|tonight|tomorrow|every|usually|always|often|sometimes|never|generally|these days|nowadays|currently|next|soon|will|can|may|should|must|was|were|did|had)\b|'ll\b", RegexOptions.IgnoreCase)] private static partial Regex OtherTime();

    /// <summary>The sentence shortly before, in the same paragraph, that says when it happened ("Yesterday I went to the park."), as corrected.</summary>
    private string PastBefore(string text, List<Span> sentences, int k)
    {
        if (OtherTime().IsMatch(text.AsSpan(sentences[k].Start, sentences[k].Length)) || PastTime().IsMatch(text.AsSpan(sentences[k].Start, sentences[k].Length))) return "";
        for (var j = k - 1; j >= Math.Max(0, k - 6) && !text.AsSpan(sentences[j].End, sentences[k].Start - sentences[j].End).Contains('\n'); j--)
        {
            var s = text.Substring(sentences[j].Start, sentences[j].Length); if (!PastTime().IsMatch(s) || s.Length > 160 || s[^1] is not ('.' or '!')) continue;
            return (_read.TryGetValue(s, out var better) && !better.Contains('\n') ? better : s) + " ";
        }
        return "";
    }

    /// <summary>For a misspelt verb: the form that the writer typed ("recieve" -> receive), unless the model had a reason for another tense.</summary>
    private string? Form(string text, Issue d)
    {
        if (book.Find(book.BaseOf(d.Fixes[0].Text))?.Forms.GetValueOrDefault('3') is { } third && third.Equals(d.Fixes[0].Text, StringComparison.OrdinalIgnoreCase)) return null;      // "she goes and receives": the -s is grammar, not tense
        if (d.Fixes[0].Text.Contains(' ') || book.Find(book.BaseOf(d.Fixes[0].Text)) is not { } root) return null;
        var o = d.Original.ToLowerInvariant(); var near = root.Forms.Values.Append(root.Word).Where(f => f.All(char.IsLetter)).OrderBy(f => Edits.Distance(f.ToLowerInvariant(), o)).ThenBy(f => Math.Abs(f.Length - o.Length)).FirstOrDefault();
        if (near is null || near.Equals(d.Fixes[0].Text, StringComparison.OrdinalIgnoreCase)) return null;
        return NoReasonForPast(text, d.Start) ? TextTools.MatchCase(d.Original, near) : null;
    }

    private static bool NoReasonForPast(string text, int at)
    {
        var from = text.LastIndexOfAny(['.', '!', '?', '\n'], Math.Max(0, at - 1)) + 1; var to = text.IndexOfAny(['.', '!', '?', '\n'], at); var sentence = text[from..(to < 0 ? text.Length : to)];
        return !Regex.IsMatch(sentence, @"\b(?:yesterday|ago|last|since|for (?:\w+ ){1,3}(?:days?|weeks?|months?|years?|hours?)|already|yet|just|ever|recently|lately|once|before|earlier|previous\w*|when|while|after|until|by the time|if|wish|in (?:19|20)\d\d|was|were|did|didn't|had|went|came|said|told|got|made|took|saw|felt|thought|[a-z]{3,}ed)\b|\bthis morning\b", RegexOptions.IgnoreCase)
            && !Regex.IsMatch(text[from..at], @"\b(?:he|she|it|this|that|have|has|to|be|is|are|am|been|\w+'(?:ve|s))\s+(?:\w+ly\s+)?$", RegexOptions.IgnoreCase);
    }

    private async Task<List<Issue>?> DeepAsync(string sentence, string past, CancellationToken ct)
    {
        var alone = await DeepAsync(sentence, ct).ConfigureAwait(false); if (past.Length == 0 || alone is null) return alone;
        if (_sentences.TryGetValue(past + sentence, out var known)) return known;
        var better = _read.GetValueOrDefault(sentence, sentence); if (await corrector!.CorrectAsync(past + better, ct).ConfigureAwait(false) is not { } both) return alone;
        var result = alone;
        if (both.StartsWith(past, StringComparison.Ordinal) && Edits.Diff(better, both[past.Length..].Trim()) is { Count: > 0 } edits)
        {   // Only changes of a full verb into the past are taken over; everything else was judged in the sentence itself.
            var wanted = edits.Where(e => !e.Old.Contains(' ') && book.Past(e.Old).Equals(e.Text, StringComparison.OrdinalIgnoreCase) && !e.Old.Equals(e.Text, StringComparison.OrdinalIgnoreCase)).ToList();
            if (wanted.Count > 0) wanted.AddRange(edits.Where(e => (e.Old, e.Text) is ("is", "was") or ("are", "were") or ("am", "was")).Except(wanted));
            result = FromModel(sentence, wanted.Count > 0 ? Edits.Apply(better, wanted) : better, true);
        }
        else if (both.StartsWith(past, StringComparison.Ordinal)) result = FromModel(sentence, better, true);
        return _sentences[past + sentence] = result;
    }

    private async Task<List<Issue>?> DeepAsync(string sentence, CancellationToken ct)
    {
        if (_sentences.TryGetValue(sentence, out var known)) return known;
        if (await corrector!.CorrectAsync(sentence, ct).ConfigureAwait(false) is not { } better) return null;
        if (_sentences.Count > 5000) { _refused.Clear(); _sentences.Clear(); _read.Clear(); }
        _read[sentence] = better; var issues = FromModel(sentence, better);
        // The model copies some longer sentences with their mistakes. Read again with other words; only plain grammar counts.
        if (issues.Count == 0 && sentence.Count(c => c == ' ') >= 6 && await corrector.RecheckAsync(sentence, ct).ConfigureAwait(false) is { } again)
            issues = FromModel(sentence, again).Where(i => i.Rule is "number" or "verb-form" || i.Rule == "agreement" && i.Fixes[0].Text is not ("was" or "were")).ToList();
        return _sentences[sentence] = issues;
    }

    /// <summary>Accepts only small corrections. A model that starts to rewrite, or touches numbers or LaTeX, is ignored.</summary>
    internal List<Issue> FromModel(string before, string after, bool past = false)
    {
        after = after.Trim();
        after = TextTools.KeepDigits(before, after); if (after == before) return [];
        if (after.Length == 0 || after.Contains('\n') || TextTools.Lost(before, after).Count > 0) { _refused[before] = true; return []; }
        // Typographic differences are not mistakes.
        if (!before.Contains('’')) after = after.Replace('’', '\''); else after = Regex.Replace(after, @"(?<=\w)'(?=\w)", "’");
        if (!before.Contains('“')) after = after.Replace('“', '"').Replace('”', '"');
        if (!before.Contains('—')) after = after.Replace("—", "-");
        var edits = Edits.Diff(before, after); Join(before, edits);
        // "time that is not spent" may be shortened, but is no mistake.
        edits.RemoveAll(e => Regex.IsMatch(e.Old, @"\b(?:that|which|who)\s+(?:is|are|was|were)\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(e.Text, @"\b(?:that|which|who|is|are|was|were)\b", RegexOptions.IgnoreCase)); var words = Math.Max(1, before.Count(char.IsWhiteSpace) + 1);
        if (edits.Sum(e => e.Old.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length) > Math.Max(4, words * 0.6)) { _refused[before] = true; return []; }
        var list = new List<Issue>();
        foreach (var e in edits)
        {
            if (e.Old == e.Text || SameWord(e.Old, e.Text)) continue;
            // Quotations and brackets may hold several sentences; one sentence alone looks unbalanced.
            if (Marks().Replace(e.Old, "") == Marks().Replace(e.Text, "")) continue;
            if ((e.Old + e.Text).Any(TextTools.IsCjk))
            {   // A Chinese word in an English sentence: the English one is offered, for a click only.
                var zh = e.Old.Trim(); if (zh.Length is > 0 and <= 6 && zh.All(TextTools.IsCjk) && e.Text.Trim() is { Length: > 1 } en && !en.Any(TextTools.IsCjk) && en.Count(c => c == ' ') < 3) list.Add(new Issue(e.Start + e.Old.IndexOf(zh, StringComparison.Ordinal), zh.Length, IssueKind.Style, "chinese-word", zh, [new Fix(en, zh)], "可以换成英文", "model", true));
                continue;
            }
            if (e.Start + e.Length == before.Length && e.Text.TrimEnd('.', '!') == e.Old.TrimEnd('.', '!')) continue;     // a missing full stop while typing
            if (IsParallel(before, e) || e.Start > 0 && e.Old.Length > 1 && char.IsLower(e.Old[0]) && e.Text.Equals(e.Old, StringComparison.OrdinalIgnoreCase) && Small().IsMatch(e.Old)) continue;       // "B.Eng. in ..."
            if (IsName(before, e) || IsTaste(before, e) || !past && IsOnlyTense(before, e)) continue;
            var (kind, rule, why) = Edits.Explain(e.Old, e.Text, book); var fix = e.Text;
            if (fix.Trim().Length == 0 && e.Old.Trim() is { Length: > 0 } twice && Regex.IsMatch(before, $@"\b{Regex.Escape(twice)}\s+{Regex.Escape(twice)}\b", RegexOptions.IgnoreCase)) (rule, why) = ("repeat", "单词重复了");
            // "It save a lot": what follows shows that it is the verb.
            if (why.StartsWith("加 -s：动词", StringComparison.Ordinal) && Regex.IsMatch(before[..e.Start], @"\b(?:\d+|two|three|four|five|six|seven|eight|nine|ten|many|some|several|few|these|those|all|both|of|lot of|other)\s+(?:[a-z]+\s+)?$", RegexOptions.IgnoreCase)) (rule, why) = ("number", "这里用名词复数");
            if (why.StartsWith("加 -s：动词", StringComparison.Ordinal) && Regex.IsMatch(before[(e.Start + e.Length)..], @"^\s+(?:the|a|an|my|your|his|her|its|our|their|me|us|him|them|it|this|that|these|those|to|people)\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(before[..e.Start], @"\b(?:the|a|an|of|these|those|many|some|two|three|my|your|our|their)\s+$", RegexOptions.IgnoreCase)) (rule, why) = ("agreement", "主语是第三人称单数，动词要加 -s / -es");
            if (kind == IssueKind.Spelling && !e.Old.Contains(' ') && fix.Length > 1 && fix[^1] is ',' or '.' or '!' && char.IsLetterOrDigit(e.Old[^1])) fix = fix.TrimEnd(',', '.', '!');      // "K-pop,": the word, not the mark after it
            // "to it." where the writer has no full stop yet; "; it's" in a message.
            if (fix.Length > 1 && fix[^1] == '.' && char.IsLetterOrDigit(e.Old.LastOrDefault()) && e.Start + e.Length == before.Length) fix = fix.TrimEnd('.');
            if (fix.StartsWith("; ", StringComparison.Ordinal) && rule is not "punctuation" && !e.Old.StartsWith(';')) fix = (e.Old.StartsWith(' ') ? " " : "") + fix[2..];
            list.Add(new Issue(e.Start, e.Length, kind, rule, e.Old, [new Fix(fix, rule == "punctuation" ? "" : rule == "number" ? book.NounGloss(fix) : book.Gloss(fix, Edits.IsVerbRule(rule)))], why, "model"));
        }
        return list;
    }

    [GeneratedRegex(@"^(?:in|of|and|or|the|a|an|for|to|at|on|by|with|from|as)$")] private static partial Regex Small();

    /// <summary>"Wrote 40 tests and cut the time": two verbs in the same past form are right.</summary>
    private bool IsParallel(string before, Edit e)
    {
        if (e.Old.Contains(' ') || !e.Text.EndsWith("ing", StringComparison.Ordinal) || !Regex.IsMatch(before[..e.Start], @"\band\s+$")) return false;
        var first = Regex.Match(before, @"^\W*([A-Za-z]+)").Groups[1].Value.ToLowerInvariant(); var root = book.BaseOf(e.Old);
        return book.Past(root) == e.Old.ToLowerInvariant() && first.Length > 2 && book.Past(book.BaseOf(first)) == first;
    }

    /// <summary>"is maybe" -> "might be" came out as two changes that only make sense together.</summary>
    private void Join(string before, List<Edit> edits)
    {
        for (var i = 1; i < edits.Count; i++)
        {
            var (l, r) = (edits[i - 1], edits[i]); if (before[(l.Start + l.Length)..r.Start] != " " || l.Old.Contains(' ') || r.Old.Contains(' ')) continue;
            if (Edits.Explain(l.Old, l.Text, book).Rule is not ("word-choice" or "confusable") && Edits.Explain(r.Old, r.Text, book).Rule is not ("word-choice" or "confusable") || book.Find(l.Old) is null || book.Find(r.Old) is null) continue;
            edits[i - 1] = new Edit(l.Start, r.Start + r.Length - l.Start, l.Old + " " + r.Old, l.Text + " " + r.Text); edits.RemoveAt(i--);
        }
    }

    /// <summary>colour/color, don't/do not, ok/okay: a matter of taste, not a mistake.</summary>
    private static bool SameWord(string a, string b)
    {
        static string N(string s) => Regex.Replace(Regex.Replace(s.ToLowerInvariant().Replace('’', '\''), "n't\\b", " not").Replace("ca not", "cannot").Replace("wo not", "will not").Replace("can not", "cannot"), "'(m|re|ll|ve)\\b", m => m.Groups[1].Value switch { "m" => " am", "re" => " are", "ll" => " will", _ => " have" })
            .Replace("practise", "practice").Replace("licence", "license").Replace("judgement", "judgment").Replace("mr.", "mr").Replace("mrs.", "mrs").Replace("dr.", "dr").Replace("ms.", "ms").Replace("isation", "ization").Replace("ise", "ize").Replace("ising", "izing").Replace("our", "or").Replace("ogue", "og").Replace("tre", "ter").Replace("lling", "ling").Replace("lled", "led");
        return a != b && N(a) == N(b) && !a.Equals(b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>"We open too many tabs" -> "opened": nothing in the sentence speaks for the past, and the present is correct.</summary>
    private bool IsOnlyTense(string text, Edit e)
    {
        var o = e.Old.Trim().ToLowerInvariant(); var n = Regex.Replace(e.Text.Trim().ToLowerInvariant(), @"^(?:have|has|had)\s+", "");
        if (o.Contains(' ') || n.Contains(' ') || o.Length == 0 || n.Length == 0 || book.Find(o) is not { } w || !w.Is('v') || book.BaseOf(o) != o && book.Third(book.BaseOf(o)) != o || book.BaseOf(n) != book.BaseOf(o)) return false;
        var root = book.BaseOf(o); if (n != book.Past(root) && n != book.Participle(root) || n == o) return false;
        if (book.BaseOf(o) == o && Regex.Match(text[..e.Start], @"(\w+)\s+$") is { Success: true } s && book.Find(s.Groups[1].Value) is { } subject && subject.Is('n') && !subject.Is('p') && book.BaseOf(subject.Word) == subject.Word.ToLowerInvariant() && subject.Word.ToLowerInvariant() is not ("people" or "police" or "i" or "you" or "we" or "they")) return false;      // My mother buy
        return NoReasonForPast(text, e.Start);
    }

    /// <summary>Correct in good English, whatever the model prefers: no serial comma, "suggest that he go", "the jury have".</summary>
    private static bool IsTaste(string text, Edit e)
    {
        var after = text[(e.Start + e.Length)..];
        if (e.Text.TrimEnd() == e.Old.TrimEnd() + "," && Regex.IsMatch(after, @"^\s*(?:and|or|but|because)\b") || e.Text.Trim() == "," && Regex.IsMatch(after, @"^\s*(?:and|or)\b")) return true;
        var sentence = text[..e.Start]; if (e.Old == "them" && e.Text.StartsWith("which", StringComparison.Ordinal) || Regex.IsMatch(e.Old, @"^cc['’]?d$", RegexOptions.IgnoreCase)) return true;
        if (Regex.IsMatch(e.Text, "^" + Regex.Escape(e.Old) + "e?s$") && Regex.IsMatch(sentence, @"\b(?:essential|important|vital|necessary|crucial|imperative|suggest\w*|recommend\w*|insist\w*|request\w*|demand\w*|propos\w*|requir\w*)\s+that\b[^.!?;]*$", RegexOptions.IgnoreCase)) return true;
        // "In my third year I": the comma is a choice.
        if (e.Text.Trim() == "," + e.Old.Trim() || e.Text.TrimEnd() == e.Old.TrimEnd() + ",") { var lead = Regex.Match(sentence + (e.Text.Trim()[0] == ',' ? "" : e.Old), @"(?:^|[.!?]\s+)(?:In|On|At|During|After|Before|For|By)\s+(?:[\w'’-]+\s*){1,5}$"); if (lead.Success) return true; }
        if (e.Old.Trim() is "u" or "U" or "ur" or "r" && !e.Text.Trim().StartsWith("you", StringComparison.OrdinalIgnoreCase) && !e.Text.Trim().StartsWith("are", StringComparison.OrdinalIgnoreCase)) return true;
        // "It takes ten minutes at most": a figure is never superfluous, unless it stands there twice.
        if (e.Text.Trim().Length == 0 && Regex.Match(e.Old, @"\d+|\b(?:two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|\w+teen|twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety|hundred|thousand|million)\b", RegexOptions.IgnoreCase) is { Success: true } figure && !Regex.IsMatch(sentence + " " + after, @"\b" + figure.Value + @"\b", RegexOptions.IgnoreCase)) return true;
        // Idioms as people say them.
        if (Regex.IsMatch(sentence + e.Old, @"\bat (?:the (?:very )?(?:earliest|latest)|least|most)$", RegexOptions.IgnoreCase)) return true;
        if (Regex.IsMatch(sentence, @"\b[Ff]ingers\s*$") || e.Old == "crossed" && e.Text == "crossed," || Regex.IsMatch(sentence, @"\b(?:hit|on|off|above|below)\s*$", RegexOptions.IgnoreCase) && Regex.IsMatch(e.Text + after, @"^\s*(?:the|a|our)?\s*target\b")) return true;
        // "Were the instrument as clean as they suggest": one instrument.
        if (Regex.IsMatch(e.Text, "^" + Regex.Escape(e.Old) + "e?s$") && Regex.IsMatch(sentence, @"(?:^|[.!?;,]\s+)(?:Were|Should|Had)\s+(?:the|this|that|a|an|my|your|our|their|his|her|its)\s+(?:\w+\s+)?$", RegexOptions.IgnoreCase)) return true;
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
