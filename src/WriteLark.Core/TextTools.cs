using System.Text.RegularExpressions;

namespace WriteLark.Core;

public readonly record struct Span(int Start, int Length)
{
    public int End => Start + Length;
    public bool Touches(int start, int end) => Start < end && start < End;
}

public static partial class TextTools
{
    [GeneratedRegex(@"\$\$[\s\S]+?\$\$|\$(?!\s|\d+(?:[.,]\d+)*(?:\s|$))[^$\n]+?\$|\\\([\s\S]+?\\\)|\\\[[\s\S]+?\\\]|\\(?:cite|ref|label|eqref|autoref|citep|citet|url|includegraphics|begin|end|input|bibliography\w*)\*?(?:\[[^\]]*\])*\{[^}]*\}|\\[A-Za-z]+\*?|```[\s\S]*?```|`[^`\n]+`|https?://\S+|www\.\S+|[\w.+-]+@[\w-]+(?:\.[\w-]+)+|(?<![\w@])[@#]\w+|\b[A-Za-z]:\\\S+|\[\d+(?:\s*[,–-]\s*\d+)*\]|\((?:(?:see |e\.g\.,? |cf\. )?[A-Z][\w'’-]+(?: (?:et al\.|(?:and|&) [A-Z][\w'’-]+))?,? \d{4}[a-z]?(?:, pp?\. ?[\d–-]+)?(?:; )?)+\)")]
    private static partial Regex ProtectedPattern();

    [GeneratedRegex(@"\d+(?:[.,:/]\d+)*%?")] private static partial Regex Number();
    [GeneratedRegex(@"[\u3400-\u9fff\u3040-\u30ff\uac00-\ud7af]")] private static partial Regex Cjk();
    [GeneratedRegex(@"[A-Za-z]")] private static partial Regex Latin();
    [GeneratedRegex(@"(?:\b(?:Mr|Mrs|Ms|Dr|Prof|St|vs|etc|Fig|Figs|Eq|Eqs|No|Vol|pp|cf|al|Inc|Ltd|Co|Jr|Sr|approx|e\.g|i\.e|a\.m|p\.m|U\.S|U\.K|Ph\.D)|\b[A-Z])\.$")]
    private static partial Regex Abbreviation();

    /// <summary>LaTeX, code, addresses, mentions and citations: never flagged and never allowed to change in a rewrite.</summary>
    public static List<Span> Protected(string text) => ProtectedPattern().Matches(text).Select(m => new Span(m.Index, m.Length)).ToList();

    /// <summary>What a rewrite must still contain: the protected parts and every number.</summary>
    public static List<string> MustKeep(string text)
    {
        var parts = Protected(text);
        var keep = parts.Select(p => text.Substring(p.Start, p.Length)).ToList();
        keep.AddRange(Number().Matches(text).Where(m => !parts.Any(p => p.Touches(m.Index, m.Index + m.Length))).Select(m => m.Value));
        return keep;
    }

    /// <summary>Items of the original that a rewrite lost or changed.</summary>
    public static List<string> Lost(string before, string after)
    {
        var left = after; var lost = new List<string>();
        foreach (var item in MustKeep(before).OrderByDescending(x => x.Length))
        {
            var at = left.IndexOf(item, StringComparison.Ordinal);
            if (at < 0) lost.Add(item); else left = left.Remove(at, item.Length).Insert(at, " ");
        }
        return lost;
    }

    public static bool HasEnglish(string text) => Latin().Count(text) >= 2;

    /// <summary>Mostly Chinese (or Japanese/Korean): not checked.</summary>
    public static bool IsMostlyCjk(string text) { var c = Cjk().Count(text); return c > 0 && c * 3 > Latin().Count(text); }
    public static bool IsCjk(char c) => c is >= '\u3400' and <= '\u9fff' or >= '\u3040' and <= '\u30ff' or >= '\uac00' and <= '\ud7af';

    /// <summary>The English stretches of a sentence that also has Chinese in it; the sentence itself if it has none.</summary>
    public static IEnumerable<Span> EnglishParts(string text, Span s)
    {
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
