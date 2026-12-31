using System.Text.RegularExpressions;
using WriteLark.Contracts;

namespace WriteLark.Core;

/// <summary>What the formality slider switches on and off. Purple underlines; never needs a model.</summary>
public sealed partial class StyleRules
{
    private sealed record Rule(string Id, Regex Pattern, int From, int To, bool AcademicOnly, Func<Match, string[]> Fix, string Why);
    private readonly List<Rule> _rules = [];

    public StyleRules()
    {
        Words(74, "contraction", "正式文体不用缩写", ("don't", "do not"), ("doesn't", "does not"), ("didn't", "did not"), ("can't", "cannot"), ("won't", "will not"), ("isn't", "is not"), ("aren't", "are not"), ("wasn't", "was not"),
            ("weren't", "were not"), ("couldn't", "could not"), ("wouldn't", "would not"), ("shouldn't", "should not"), ("haven't", "have not"), ("hasn't", "has not"), ("hadn't", "had not"), ("I'm", "I am"), ("I've", "I have"), ("I'll", "I will"),
            ("I'd like", "I would like"), ("we're", "we are"), ("we've", "we have"), ("we'll", "we will"), ("you're", "you are"), ("you've", "you have"), ("you'll", "you will"), ("they're", "they are"), ("they've", "they have"),
            ("they'll", "they will"), ("that's", "that is"), ("there's", "there is"), ("let's", "let us"), ("it'll", "it will"));
        Words(45, "slang", "口语说法，换成更得体的表达", ("gonna", "going to"), ("wanna", "want to"), ("gotta", "have to"), ("kinda", "somewhat"), ("sorta", "somewhat"), ("lemme", "let me"), ("dunno", "do not know"), ("yeah", "yes"), ("yep", "yes"),
            ("nope", "no"), ("ain't", "is not"), ("u", "you"), ("ur", "your"), ("thx", "thank you"), ("pls", "please"), ("plz", "please"), ("btw", "by the way"), ("cuz", "because"), ("coz", "because"), ("ngl", ""), ("tbh", "to be honest"), ("idk", "I do not know"), ("brb", "I will be right back"), ("ttyl", "talk to you later"));
        Words(45, "slang", "聊天用语，正式文字里删去", ("lol", ""), ("omg", ""), ("lmao", ""));
        Words(74, "informal", "偏口语，正式文体可换用", ("thanks", "thank you"));
        Words(65, "informal", "偏口语，正式文体可换用", ("kids", "children"), ("you guys", "you"), ("guys", "everyone"), ("a lot of stuff", "many things"), ("lots of stuff", "many things"), ("get in touch", "contact"), ("a bunch of", "several"), ("tons of", "many"), ("lots of", "many|a large number of"), ("ASAP", "as soon as possible"),
            ("figure out", "determine|resolve"), ("find out", "determine|learn"), ("deal with", "address|handle"), ("sort out", "resolve"), ("super", "very|highly"), ("totally", "completely"), ("awesome", "excellent"), ("okay", "acceptable"), ("pretty good", "fairly good"), ("pretty bad", "rather poor"), ("really big", "very large|major"), ("a lot of", "many|much"), ("a lot", "considerably|greatly"));
        Add("academic-word", @"\b(?:a lot|lots) of(?=\s+(?<n>[a-z]+)(?:\s+(?<m>[a-z]+))?)", 72, 101, true, m => Plural(m.Groups["n"].Value) || Plural(m.Groups["m"].Value) && !Mass().IsMatch(m.Groups["n"].Value) ? ["many", "numerous"] : ["considerable", "a great deal of"], "学术写作宜用更准确的词");
        Words(72, "academic-word", "学术写作宜用更准确的词", true, ("look at", "examine|investigate"), ("looked at", "examined|investigated"), ("show up", "appear"), ("big", "large|substantial"), ("bad", "poor|adverse"),
            ("get", "obtain"), ("gets", "obtains"), ("got", "obtained"), ("really", ""), ("very", ""), ("things", "factors|aspects"), ("stuff", "material"), ("nowadays", "currently"), ("besides", "in addition"), ("more and more", "increasingly"));
        Words(55, "overclaim", "断言过强，学术写作宜留余地", true, ("prove that", "show that|suggest that"), ("proves that", "shows that|suggests that"), ("proved that", "showed that|suggested that"), ("clearly demonstrates that", "suggests that|indicates that"), ("clearly demonstrate that", "suggest that|indicate that"), ("clearly shows that", "indicates that"), ("clearly show that", "indicate that"), ("it is obvious that", "the results suggest that"), ("we are the first to", "to our knowledge, we are the first to"), ("obviously", ""), ("undoubtedly", ""), ("of course", ""),
            ("perfectly", "well"), ("always", "typically|generally"), ("never", "rarely"), ("everyone knows that", "it is widely accepted that"));
        Words(0, 25, "stiff", "和朋友聊天可以说得更自然", ("utilize", "use"), ("commence", "start"), ("purchase", "buy"), ("regarding", "about"), ("I would appreciate it if you could", "could you"), ("at your earliest convenience", "when you're free"), ("Dear Sir or Madam", "Hi"), ("therefore", "so"), ("however", "but"));
        Add("exclamation", @"(?:!{2,}|！{2,})", 45, 101, false, _ => ["!", "."], "正式写作避免连续感叹号");
        Add("exclamation", @"(?<=[a-z])!(?=\s|$)", 78, 101, false, _ => ["."], "正式文体少用感叹号");
        Add("greeting", @"(?<=^|\n)\s*(?:Hey|Yo)\b", 60, 101, false, _ => ["Dear", "Hello"], "正式邮件的称呼用 Dear / Hello");
        Add("i-think", @"\bI (?:think|believe|feel)(?: that)?\s+", 60, 101, true, _ => [""], "学术写作直接陈述观点，或给出依据");
        Add("rhetorical", @"(?<=^|[.!?]\s)(?:But|And|So)\s+(?=[a-z])", 70, 101, false, m => m.Value.Trim() switch { "But" => ["However, "], "And" => ["In addition, "], _ => ["Therefore, "] }, "正式文体避免用 But / And / So 开头", ignoreCase: false);
        Add("bold-request", @"(?<=^|[.!?\n]\s*)(?:I want you to|You must|You need to|Send me)\s+", 60, 101, false, m => m.Value.TrimStart().StartsWith("Send") ? ["Could you please send me "] : ["Could you please "], "语气偏命令，请求可以更委婉");
    }

    private void Words(int from, string id, string why, params (string, string)[] pairs) => Words(from, 101, id, why, false, pairs);
    private void Words(int from, string id, string why, bool academic, params (string, string)[] pairs) => Words(from, 101, id, why, academic, pairs);
    private void Words(int from, int to, string id, string why, params (string, string)[] pairs) => Words(from, to, id, why, false, pairs);
    private void Words(int from, int to, string id, string why, bool academic, params (string From, string To)[] pairs)
    {
        var map = pairs.ToDictionary(p => p.From, p => p.To.Split('|'), StringComparer.OrdinalIgnoreCase);
        var pattern = @"(?<![\w'’-])(?:" + string.Join('|', pairs.OrderByDescending(p => p.From.Length).Select(p => Regex.Escape(p.From).Replace("'", "['’]"))) + @")(?![\w'’-])";
        Add(id, pattern, from, to, academic, m => map.GetValueOrDefault(m.Value.Replace('’', '\''), []), why);
    }

    private void Add(string id, string pattern, int from, int to, bool academic, Func<Match, string[]> fix, string why, bool ignoreCase = true) =>
        _rules.Add(new Rule(id, new Regex(pattern, (ignoreCase ? RegexOptions.IgnoreCase : 0) | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200)), from, to, academic, fix, why));

    private static bool Plural(string w) => w is "people" or "children" or "men" or "women" or "students" || w.Length > 3 && w[^1] == 's' && !w.EndsWith("ss", StringComparison.Ordinal) && !w.EndsWith("us", StringComparison.Ordinal) && !w.EndsWith("is", StringComparison.Ordinal) && w is not ("news" or "physics" or "mathematics" or "economics" or "always");
    [GeneratedRegex(@"^(?:time|money|work|information|research|energy|effort|water|knowledge|attention|evidence|data|progress|space|experience|advice|help|noise|pressure|stress|traffic|homework)$")] private static partial Regex Mass();

    private static readonly StyleRules One = new();
    /// <summary>Contractions written out, for rewrites that must be formal. Quotations stay.</summary>
    public static string Expand(string text) => Edits.Apply(text, One.Check(text, new Tone(WritingMode.Business, 74)).Where(i => i.Rule == "contraction" && i.Fixes.Count > 0).Select(i => new Edit(i.Start, i.Length, i.Original, i.Fixes[0].Text)));

    /// <summary>The first offer of every hint about too casual words.</summary>
    public static string Raise(string text, Tone tone)
    {
        var last = -1; var edits = new List<Edit>();
        foreach (var i in One.Check(text, tone).Where(i => i.Fixes.Count > 0 && i.Rule is "contraction" or "academic-word" or "casual-word" or "informal").OrderBy(i => i.Start)) if (i.Start >= last) { edits.Add(new Edit(i.Start, i.Length, i.Original, i.Fixes[0].Text)); last = i.End; }
        return Edits.Apply(text, edits);
    }

    public List<Issue> Check(string text, Tone tone)
    {
        var found = new List<Issue>(); var quotes = Regex.Matches(text, "[\"“][^\"”\n]{2,300}[\"”]").Select(m => new Span(m.Index, m.Length)).ToList();
        foreach (var r in _rules)
        {
            if (tone.Level < r.From || tone.Level >= r.To || r.AcademicOnly && tone.Mode != WritingMode.Academic) continue;
            foreach (Match m in r.Pattern.Matches(text))
            {
                if (quotes.Any(q => q.Touches(m.Index, m.Index + m.Length))) continue;
                int start = m.Index, length = m.Length; var lead = m.Value.Length - m.Value.TrimStart().Length; start += lead; length -= lead;
                var old = text.Substring(start, length);
                if (r.Id == "overclaim" && old.StartsWith("prove", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(text[Math.Max(0, start - 400)..Math.Min(text.Length, start + length + 200)], @"\b(?:lemma|theorem|proposition|corollary|proof|estimator|bound|rate|converges?|inequality|minimax|asymptotic\w*|assumptions?)\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(text[start..Math.Min(text.Length, start + length + 160)], @"\bcaus\w+", RegexOptions.IgnoreCase)) continue;      // mathematics does prove
                if (r.Id is "academic-word" && old.Equals("get", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(text[(start + length)..], @"^\s+(?:up|to|rid|used|along|back)\b")) continue;
                if (old.StartsWith("get", StringComparison.OrdinalIgnoreCase) || old.Equals("got", StringComparison.OrdinalIgnoreCase)) if (Regex.IsMatch(text[(start + length)..], @"^\s+(?:up|to|rid|used|along|back|better|worse|\w+ed)\b")) continue;
                // "It is not always better" already leaves room.
                if (r.Id == "overclaim" && Regex.IsMatch(text[..start], @"(?:\b(?:not|cannot|no|nor|without|hardly)\b|n['’]t\b)[^.!?;\n]*$", RegexOptions.IgnoreCase)) continue;
                var fixes = r.Fix(m).Select(f =>
                {
                    if (f.Length > 0) return new Fix(TextTools.MatchCase(old.Length > 1 && old.All(c => !char.IsLower(c)) ? "x" : old, f));
                    return new Fix("");
                }).ToList();
                // Deleting a word takes one space with it.
                if (fixes is [{ Text: "" }] && start + length < text.Length && text[start + length] == ' ') { length++; old += " "; if (char.IsUpper(old[0]) && start + length < text.Length) { var c = text[start + length]; length++; old += c; fixes = [new Fix(char.ToUpperInvariant(c).ToString())]; } }
                found.Add(new Issue(start, length, IssueKind.Style, r.Id, old, fixes, r.Why, "style"));
            }
        }
        return found;
    }
}
