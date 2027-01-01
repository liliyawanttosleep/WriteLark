using System.Text.RegularExpressions;

namespace WriteLark.Core;

public readonly record struct Span(int Start, int Length)
{
    public int End => Start + Length;
    public bool Touches(int start, int end) => Start < end && start < End;
}

public static partial class TextTools
{
    [GeneratedRegex(@"\\begin\{(?<env>equation|align|alignat|gather|multline|eqnarray|displaymath|math|flalign|split|tabular|array|verbatim|lstlisting|tikzpicture|algorithm|algorithmic|thebibliography)\*?\}[\s\S]*?(?:\\end\{\k<env>\*?\}|\n\s*\n|\z)|\$\$[\s\S]+?\$\$|\$(?!\s|\d+(?:[.,]\d+)*(?:\s|$))[^$\n]+?\$|\\\([\s\S]+?\\\)|\\\[[\s\S]+?\\\]|\\(?:cite|ref|label|eqref|autoref|citep|citet|url|includegraphics|begin|end|input|bibliography\w*)\*?(?:\[[^\]]*\])*\{[^}]*\}|\\[A-Za-z]+\*?|```[\s\S]*?```|`[^`\n]+`|https?://\S+|www\.\S+|[\w.+-]+@[\w-]+(?:\.[\w-]+)+|(?<![\w@])[@#]\w+|\b[A-Za-z]:\\\S+|\[\d+(?:\s*[,–-]\s*\d+)*\]|\((?:(?:see |e\.g\.,? |cf\. )?[A-Z][\w'’-]+(?: (?:et al\.|(?:and|&) [A-Z][\w'’-]+))?,? \d{4}[a-z]?(?:, pp?\. ?[\d–-]+)?(?:; )?)+\)")]
    private static partial Regex ProtectedPattern();

    [GeneratedRegex(@"\d+(?:[.,:/]\d+)*%?")] private static partial Regex Number();
    [GeneratedRegex(@"[\u3400-\u9fff\u3040-\u30ff\uac00-\ud7af]")] private static partial Regex Cjk();
    [GeneratedRegex(@"[A-Za-z]")] private static partial Regex Latin();
    [GeneratedRegex(@"(?:\b(?:Mr|Mrs|Ms|Dr|Prof|St|vs|etc|Fig|Figs|Eq|Eqs|No|Vol|pp|cf|al|Inc|Ltd|Co|Jr|Sr|approx|e\.g|i\.e|a\.m|p\.m|U\.S|U\.K|Ph\.D)|\b[A-Z])\.$")]
    private static partial Regex Abbreviation();

    /// <summary>LaTeX, code, addresses, mentions and citations: never flagged and never allowed to change in a rewrite.</summary>
    public static List<Span> Protected(string text)
    {
        var list = ProtectedPattern().Matches(text).Select(m => new Span(m.Index, m.Length)).ToList(); if (!text.Contains('\\')) return list;
        list.AddRange(LatexOnly().Matches(text).Select(m => new Span(m.Index, m.Length))); return list;
    }
    // Package names, settings and comments of a LaTeX file; "50\%" is no comment.
    [GeneratedRegex(@"\\(?:documentclass|usepackage|RequirePackage|bibliographystyle|pagestyle|thispagestyle|newcommand|renewcommand|providecommand|DeclareMathOperator|newtheorem|theoremstyle|hypersetup|geometry|setlength|addtolength|setcounter|graphicspath|lstset|sisetup|usetikzlibrary|vspace|hspace|color|textcolor|pageref|cref|Cref|nocite|citeauthor|citeyear|parencite|textcite|footcite|href|includepdf|lstinputlisting|affiliation|email|orcid)\*?(?:\[[^\]\n]*\]|\{(?:[^{}]|\{[^{}]*\})*\})*|(?<!\\)%[^\n]*")] private static partial Regex LatexOnly();

    /// <summary>What a rewrite must still contain: the protected parts and every number.</summary>
    public static List<string> MustKeep(string text)
    {
        var parts = Protected(text);
        var keep = parts.Select(p => text.Substring(p.Start, p.Length)).ToList();
        keep.AddRange(Number().Matches(text).Where(m => !parts.Any(p => p.Touches(m.Index, m.Index + m.Length))).Select(m => m.Value));
        keep.AddRange(NumberWord().Matches(text).Select(m => m.Value));
        return keep;
    }
    [GeneratedRegex(@"\b(?:(?:twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety)(?:[- ](?:one|two|three|four|five|six|seven|eight|nine))?|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|hundred|thousand|million|billion|dozen)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NumberWord();

    private static readonly string[] Small = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"];

    /// <summary>"3" that the model wrote as "three" is written as before.</summary>
    public static string KeepDigits(string before, string after)
    {
        for (var n = 1; n < Small.Length; n++)
            if (Regex.IsMatch(before, $@"(?<![\w.,:/-]){n}(?![\w:/-]|[.,]\d)") && !Regex.IsMatch(after, $@"\b{n}\b") && !Regex.IsMatch(before, $@"\b{Small[n]}\b", RegexOptions.IgnoreCase)) after = Regex.Replace(after, $@"\b{Small[n]}\b", n.ToString(), RegexOptions.IgnoreCase);
        // "3 March" is as good as "March 3".
        foreach (Match m in Regex.Matches(before, @"\b(\d{1,2}(?:st|nd|rd|th)?) (January|February|March|April|May|June|July|August|September|October|November|December)\b")) after = Regex.Replace(after, $@"\b{m.Groups[2].Value} {m.Groups[1].Value}\b", m.Value);
        return after;
    }

    /// <summary>Items of the original that a rewrite lost or changed.</summary>
    public static List<string> Lost(string before, string after)
    {
        var left = after; var lost = new List<string>();
        foreach (var item in MustKeep(before).OrderByDescending(x => x.Length))
        {
            var at = left.IndexOf(item, char.IsLetter(item[0]) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
            if (at < 0 && int.TryParse(item, out var n) && n < Small.Length && Regex.IsMatch(left, $@"\b{Small[n]}\b", RegexOptions.IgnoreCase)) continue;       // 3 -> three
            if (at < 0) lost.Add(item); else left = left.Remove(at, item.Length).Insert(at, " ");
        }
        return lost;
    }

    private static readonly HashSet<string> Empty = [.. "the a an and or but of to in on at for with by from as is are was were be been being have has had do does did will would can could shall should i you he she it we they me him her us them my your his its our their this that these those there here not no so if then than very really just also too about into out up down over more most some any all".Split(' ')];
    private static List<string> Stems(string s) => Word().Matches(s.ToLowerInvariant()).Select(m => m.Value).Where(w => !Empty.Contains(w)).Select(w => w.Length > 5 ? w[..5] : w).ToList();
    [GeneratedRegex(@"[a-z]+(?:'[a-z]+)?")] private static partial Regex Word();

    /// <summary>Sentences of the original of which practically nothing is left.</summary>
    public static List<string> Dropped(string before, string after)
    {
        var there = Stems(after).ToHashSet();
        return Sentences(before).Select(s => before.Substring(s.Start, s.Length)).Where(s => Stems(s) is { Count: >= 4 } w && w.Count(there.Contains) < w.Count * .34).ToList();
    }

    /// <summary>Two sentences that say nearly the same.</summary>
    public static bool Alike(string a, string b) { var x = Stems(a).ToHashSet(); var y = Stems(b).ToHashSet(); return Math.Min(x.Count, y.Count) >= 4 && x.Count(y.Contains) >= Math.Max(x.Count, y.Count) * .7; }

    [GeneratedRegex(@"\b(?:significant(?:ly)?|excellent|outstanding|exceptional(?:ly)?|superior(?:ity)?|remarkabl[ey]|meticulous(?:ly)?|undoubtedly|clearly|definitely|certainly|always|never|perfect(?:ly)?|guarantees?|guaranteed|proves?|proven|demonstrates? that|crucial|vital|competent|extensive(?:ly)?|substantial(?:ly)?|considerabl[ey]|dramatic(?:ally)?|severe(?:ly)?|unparalleled|groundbreaking|state-of-the-art|optimal|without hesitation|must|high(?:ly)? effective)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Strong();
    [GeneratedRegex(@"\b(?:may|might|could|perhaps|possibly|probably|likely|seems?|seemed|appears?|appeared|suggests?|suggested|potentially|tends? to|roughly|approximately|(?:about|around)(?=\s+(?:\d|half|a (?:third|quarter|dozen|hundred)|two|three|four|five|six|ten|twenty|one))|nearly|almost|partly|somewhat|not yet|not sure|uncertain|unclear)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Hedge();

    /// <summary>Words that make a statement stronger and were not there before, and hedges that disappeared.</summary>
    /// <summary>"Seems to reject" that became "exhibits", or "comes from" that became "may come from".</summary>
    public static (bool Less, string More) HedgeChange(string before, string after)
    {
        var a = Soft().Count(before); var b = Soft().Count(after); return (b < a, b > a ? string.Join("、", Soft().Matches(after).Select(m => m.Value.ToLowerInvariant()).Except(Soft().Matches(before).Select(m => m.Value.ToLowerInvariant())).Take(3)) : "");
    }
    [GeneratedRegex(@"\b(?:may|might|could|seems?|seemed|appears?|appeared|perhaps|maybe|probably|possibly|likely|suggests?|suggested|tends? to|tended to|potentially|presumably|apparently|I (?:think|guess|believe))\b", RegexOptions.IgnoreCase)] private static partial Regex Soft();

    public static (List<string> Stronger, bool HedgeLost) Shifted(string before, string after)
    {
        static string Key(string w) => w.ToLowerInvariant()[..Math.Min(w.Length, 6)];
        var had = Strong().Matches(before).Select(m => Key(m.Value)).ToHashSet();
        if (Regex.IsMatch(before, @"\bprove[sdn]?\b", RegexOptions.IgnoreCase)) had.UnionWith(["demons", "proves", "proven"]);
        if (Much().IsMatch(before)) had.UnionWith(["consid", "substa"]);
        return (Strong().Matches(after).Where(m => !had.Contains(Key(m.Value))).Select(m => m.Value.ToLowerInvariant()).Distinct().ToList(), Hedge().Count(before) > Hedge().Count(after) && Hedge().Count(after) == 0);
    }

    /// <summary>"- ", "• ", "2) " in front of a list item, or "".</summary>
    public static string Bullet(string line) => Regex.Match(line, @"^\s*(?:[-–—•*▪◦·]|\d{1,2}[.)])\s+").Value;

    /// <summary>"A little" must not become "familiarity with", and a statement no demand ("... is required").</summary>
    public static IEnumerable<string> Raised(string before, string after)
    {
        var low = Regex.Match(before, @"\b(?:a little|a bit|a basic|basic|beginners?|elementary|limited)\b", RegexOptions.IgnoreCase);
        if (low.Success && !Regex.IsMatch(after, @"\b(?:little|bit|basics?|beginners?|elementary|limited|slight(?:ly)?|introductory|modest|not (?:very|much)|somewhat|briefly)\b", RegexOptions.IgnoreCase)) yield return $"'{low.Value}' must stay a low level (basic, limited)";
        var ask = Regex.Match(after, @"\b(?:(?:is|are) (?:a |an )?(?:\w+ )?(?:required|requirements?|recommended|mandatory|necessary|essential|preferred))\b", RegexOptions.IgnoreCase);
        if (ask.Success && !Regex.IsMatch(before, @"\b(?:requir\w*|recommend\w*|mandatory|necess\w*|essential|prefer\w*|must|needs?|have to|has to|important|should)\b", RegexOptions.IgnoreCase)) yield return $"nobody said that it '{ask.Value}'";
    }
    /// <summary>Verdicts, and who did what: "left the sample" is not "were excluded", "not fatal" is not "not critical", "I am not convinced" is not "does not show".</summary>
    public static IEnumerable<string> Judged(string before, string after) => Changed(before, after).Concat(LimitWords.Where(l => l.Is.IsMatch(before) && !l.Stays.IsMatch(after)).Select(l => l.Is.Match(before).Value + " → ?"));

    /// <summary>Words that limit a promise or a duty, and what may stand for them.</summary>
    private static readonly (Regex Is, Regex Stays)[] LimitWords = [.. new (string, string)[]
    {
        (@"\bat the earliest\b|\bno earlier than\b", @"\bearliest\b|\bno(?:t|t any)? (?:earlier|sooner|before)\b|\bnot before\b"), (@"\bat the latest\b|\bno later than\b", @"\blatest\b|\bno(?:t)? later\b|\bby\b"),
        (@"\bat least\b", @"\bat least\b|\bminimum\b|\bno (?:less|fewer)\b|\bor more\b|\bat a minimum\b"), (@"\bat most\b|\bup to\b(?! date)|\bno more than\b", @"\bat most\b|\bup to\b|\bno more\b|\bmaximum\b|\bnot (?:more|exceed)|\bor (?:less|fewer)\b"),
        (@"\bonly\b", @"\b(?:only|just|solely|merely|exclusively|alone|nothing but|limited)\b"), (@"\bunless\b", @"\b(?:unless|except|if|provided|until|without)\b"),
        (@"\byou (?:owe|must pay|will pay|have to pay|pay)\b", @"\byou(?:r)?\b"),
    }.Select(p => (new Regex(p.Item1, RegexOptions.IgnoreCase), new Regex(p.Item2, RegexOptions.IgnoreCase)))];

    /// <summary>Quotations of three words or more.</summary>
    [GeneratedRegex("[\"“][^\"“”\n]*\\s[^\"“”\n]*\\s[^\"“”\n]*[\"”]")] private static partial Regex Quotation();
    public static IReadOnlyList<Match> Quotations(string text) => [.. Quotation().Matches(text).Cast<Match>()];
    /// <summary>What somebody said stays as it was said; if the quotations no longer match, the whole text does.</summary>
    public static string KeepQuotes(string before, string after)
    {
        if (before.Count(c => c == '"') % 2 != 0) return after; var (a, b) = (Quotations(before), Quotations(after)); if (a.Count == 0) return after; if (a.Count != b.Count) return before;
        for (var k = b.Count - 1; k >= 0; k--) after = after.Remove(b[k].Index, b[k].Length).Insert(b[k].Index, a[k].Value);
        return after;
    }

    private static IEnumerable<string> Changed(string before, string after)
    {
        foreach (var w in Verdict().Matches(before).Select(m => m.Value.ToLowerInvariant()).Distinct()) if (!after.Contains(w[..Math.Min(6, w.Length)], StringComparison.OrdinalIgnoreCase)) yield return w;
        if (Own().Match(before) is { Success: true } own && !Regex.IsMatch(after, @"\b(?:I|my|me|we|our|us)\b", RegexOptions.IgnoreCase)) yield return own.Value;
        if (Regex.Match(after, @"\b(?:excluded|removed|eliminated|discarded|omitted)\b", RegexOptions.IgnoreCase) is { Success: true } act && !Regex.IsMatch(before, @"\b(?:exclu|remov|eliminat|discard|omit|delet|drop|cut|took out|taken out|get rid|got rid)\w*", RegexOptions.IgnoreCase)) yield return act.Value;
        if (Regex.IsMatch(after, @"\bfail(?:s|ed)? to\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(before, @"\bfail|\bunable", RegexOptions.IgnoreCase)) yield return "fail to";
        if (Regex.Match(after, @"\b(?:(?i:(?:re)?visit(?:s|ed|ing)?)\b|return(?:ing)? to [A-Z])") is { Success: true } go && !Regex.IsMatch(before, @"\bvisit|\bsee you|\bcome|\breturn", RegexOptions.IgnoreCase)) yield return go.Value;       // "go back to Haoran" is a question to Haoran
        if (Regex.IsMatch(before, @"\btake (?:\w+ ){0,3}back\b", RegexOptions.IgnoreCase) && Regex.IsMatch(after, @"\bwe (?:can|will|could|would)?\s*(?:, however, )?\s*return\b|\b(?:send|ship) (?:\w+ ){0,4}back\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(before, @"\breturn|\bsend", RegexOptions.IgnoreCase)) yield return "take back → return";
        if (Regex.IsMatch(before, @"\b(?:don['’]?t|do not) want to\b", RegexOptions.IgnoreCase) && Regex.IsMatch(after, @"\b(?:not willing|unwilling|refuse)\b", RegexOptions.IgnoreCase)) yield return "not want → refuse";
        // "before 5 May" does not include that day, "by 5 May" does.
        foreach (Match m in Regex.Matches(before, @"\b(?<w>before|by|until|after|from|since) (?<d>(?:the )?(?:\d[\w:.,/]*(?: (?:January|February|March|April|May|June|July|August|September|October|November|December|[ap]\.?m\b))?|(?:January|February|March|April|May|June|July|August|September|October|November|December) \d+|(?:Mon|Tues|Wednes|Thurs|Fri|Satur|Sun)day|noon|midnight))", RegexOptions.IgnoreCase))
            if (Regex.Matches(after, @"\b(?<w>before|by|on|until|after|from|since|prior to|no later than|till) (?:the )?" + Regex.Escape(Regex.Replace(m.Groups["d"].Value.TrimEnd('.', ','), "^the ", "", RegexOptions.IgnoreCase)), RegexOptions.IgnoreCase).Select(x => x.Groups["w"].Value.ToLowerInvariant()).Select(w => w is "prior to" ? "before" : w is "no later than" ? "by" : w is "till" ? "until" : w).ToList() is { Count: > 0 } there && !there.Contains(m.Groups["w"].Value.ToLowerInvariant())) { yield return m.Value + " → " + there[0]; }
        // "cant make it tmrw" is about the writer: not "you can't make it".
        static IEnumerable<string> Told(string s) => Regex.Matches(s, @"(?:^|[.!?,;\n]\s*|\b(?:hey|yo|hi|and|but|so|as)\s+)(?<w>(?:you|u)\s+(?:can(?:not|['’]?t)?|have|had|want|wanna|are|got|will|need|am|won['’]?t)|(?:you|u)['’]re)\b", RegexOptions.IgnoreCase).Select(m => m.Groups["w"].Value);
        if (Told(after).Count() > Told(before).Count() && Regex.Count(before, @"\b(?:you|u)\b", RegexOptions.IgnoreCase) - Regex.Count(before, @"\b(?:luv|love|thank|thx|miss) (?:you|u)\b", RegexOptions.IgnoreCase) < Regex.Count(after, @"\b(?:you|u)\b", RegexOptions.IgnoreCase) - Regex.Count(after, @"\b(?:luv|love|thank|miss) (?:you|u)\b", RegexOptions.IgnoreCase) + (Regex.IsMatch(before, @"\bI\b", RegexOptions.IgnoreCase) ? 1 : 0)) yield return "I → you";
        if (Regex.IsMatch(before, @"\b(?:fingers crossed|hopefully|I hope|we hope)\b", RegexOptions.IgnoreCase) && Regex.Count(after, @"\bwill\b") > Regex.Count(before, @"\bwill\b|['’]ll\b") && !Regex.IsMatch(after, @"\bhope", RegexOptions.IgnoreCase)) yield return "hope → will";
        if (Reason().Match(after) is { Success: true } why && !Reason().IsMatch(before) && !Regex.IsMatch(before, @"\b(?:so|since|as|for|cause\w*|reason\w*|result\w*|mean\w*|lead\w*)\b", RegexOptions.IgnoreCase)) yield return why.Value;       // two facts side by side are no cause and effect
    }
    [GeneratedRegex(@"\b(?:due to|because|therefore|thus|hence|consequently|as a result|thereby|owing to)\b", RegexOptions.IgnoreCase)] private static partial Regex Reason();
    [GeneratedRegex(@"\b(?:fatal|convinced|unconvinced|reservations?|hesitant|hesitate|potentially|promising|reject(?:ed|ion)?|left|disappoint\w*|serious(?:ly)?|minor|major|acceptable|unacceptable)\b", RegexOptions.IgnoreCase)] private static partial Regex Verdict();
    [GeneratedRegex(@"\bI (?:am not|was not|am|would(?: not|n't)?|do not|don't|cannot|can't) (?:\w+ly |yet |fully )?(?:convinced|support|recommend|think|believe|agree|see|find|hesitant|follow)\b|\bin my (?:view|opinion)\b", RegexOptions.IgnoreCase)] private static partial Regex Own();

    /// <summary>The words of doubt in a text (may, probably).</summary>
    public static string Hedges(string text) => string.Join("、", Hedge().Matches(text).Select(m => m.Value.ToLowerInvariant()).Distinct().Take(3));

    [GeneratedRegex(@"\b(?:a lot|lots|much|far|big(?:ger|gest)?|great(?:ly)?|large(?:ly|r)?|huge|very|many)\b", RegexOptions.IgnoreCase)] private static partial Regex Much();

    /// <summary>"Significant" has a meaning of its own in research: it only stays when the writer said it.</summary>
    public static string NotSignificant(string before, string after) => Regex.IsMatch(before, @"\bsignifican", RegexOptions.IgnoreCase) || !Much().IsMatch(before) ? after
        : Regex.Replace(Regex.Replace(after, @"\b([Ss])ignificantly\b", m => m.Value[0] == 'S' ? "Considerably" : "considerably"), @"\b(a )?significant\b", m => m.Groups[1].Value + "considerable");

    private static readonly (string Name, Regex Is)[] Limits =
    [
        ("a lowest limit became a highest one", new(@"\b(?:maximum|at most|no more than|not more than|highest|cannot exceed|can't exceed|upper limit|up to)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        ("a highest limit became a lowest one", new(@"\b(?:minimum|at least|no less than|not less than|lowest|cannot go below|can't go below|lower limit|no lower than)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
    ];
    /// <summary>"As far as we can go" for a price must not turn into "the maximum we can agree to": a limit may keep its direction, never get a new one.</summary>
    public static IEnumerable<string> LimitsTurned(string before, string after) => Limits.Where(l => l.Is.IsMatch(after) && !l.Is.IsMatch(before)).Select(l => l.Name + ": keep the wording of the limit");

    public static bool HasEnglish(string text) => Latin().Count(text) >= 2;

    /// <summary>Mostly Chinese (or Japanese/Korean): not checked.</summary>
    public static bool IsMostlyCjk(string text) { var c = Cjk().Count(text); return c > 0 && c * 3 > Latin().Count(text); }
    public static bool IsCjk(char c) => c is >= '\u3400' and <= '\u9fff' or >= '\u3040' and <= '\u30ff' or >= '\uac00' and <= '\ud7af';

    /// <summary>The English stretches of a sentence that also has Chinese in it; the sentence itself if it has none.</summary>
    public static IEnumerable<Span> EnglishParts(string text, Span s, int whole = 0)
    {
        if (whole > 0 && Cjk().Count(text.Substring(s.Start, s.Length)) is > 0 and var few && few <= whole && text.AsSpan(s.Start, s.Length).Count(' ') >= 4) return [s];      // "My 老师 say ..." is one sentence
        if (!Cjk().IsMatch(text.AsSpan(s.Start, s.Length))) return [s];
        return EnglishPart().Matches(text.Substring(s.Start, s.Length)).Where(m => m.Value.Count(c => c == ' ') >= 2).Select(m => { var t = m.Value.TrimEnd(); return new Span(s.Start + m.Index, t.Length); });
    }
    [GeneratedRegex(@"[A-Za-z][^\u3000-\u303f\u3040-\u30ff\u3400-\u9fff\uac00-\ud7af\uff00-\uffef]*")] private static partial Regex EnglishPart();

    /// <summary>Sentences without surrounding white space. Line breaks always end one.</summary>
    public static List<Span> Sentences(string text)
    {
        var keep = Protected(text); var result = new List<Span>(); var start = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] is not ('\n' or '\r' or '\v' or '\u2029'))
            {
                if (text[i] is not ('.' or '!' or '?' or '。' or '！' or '？')) continue;
                if (keep.Any(p => i >= p.Start && i < p.End - 1)) continue;
                var end = i + 1;
                while (end < text.Length && text[end] is '.' or '!' or '?' or '"' or '\'' or '”' or '’' or ')') end++;
                if (end < text.Length && !char.IsWhiteSpace(text[end]) && !IsCjk(text[end]) && text[i] < '\u3000') continue;
                if (text[i] == '.' && end == i + 1 && Abbreviation().IsMatch(text.AsSpan(Math.Max(start, i - 8), i + 1 - Math.Max(start, i - 8)))) continue;
                Add(end); i = end - 1;
            }
            else Add(i);
        }
        return result;

        void Add(int end)
        {
            var s = start; var e = end;
            while (s < e && char.IsWhiteSpace(text[s])) s++;
            while (e > s && char.IsWhiteSpace(text[e - 1])) e--;
            if (e > s) result.Add(new Span(s, e - s));
            start = Math.Min(end, text.Length);
        }
    }

    public static string MatchCase(string like, string word) =>
        like.Length == 0 || word.Length == 0 ? word :
        like.Length > 1 && like.All(c => !char.IsLetter(c) || char.IsUpper(c)) && like.Any(char.IsLetter) ? word.ToUpperInvariant() :
        char.IsUpper(like[0]) ? char.ToUpperInvariant(word[0]) + word[1..] : word;
}
