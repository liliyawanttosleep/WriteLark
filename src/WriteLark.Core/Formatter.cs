using System.Text;
using System.Text.RegularExpressions;

namespace WriteLark.Core;

/// <summary>Tidies spaces, punctuation marks, quotation marks, list marks and blank lines. Changes no word, needs no model. Code, formulas, addresses and LaTeX commands stay.</summary>
public static partial class Formatter
{
    public static string Tidy(string text)
    {
        var nl = text.Contains("\r\n") ? "\r\n" : "\n"; var lines = text.Replace("\r\n", "\n").Split('\n'); var fence = false; var result = new List<string>(); var curly = text.Count(c => c is '“' or '”') > text.Count(c => c == '"');
        var bullet = lines.Select(l => Bullet().Match(l)).Where(m => m.Success).GroupBy(m => m.Groups["m"].Value).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault("-"); var markdown = lines.Any(l => Regex.IsMatch(l, @"^(?:#{1,6} |```|\|.*\|)")); var latex = text.Contains("\\begin{") || text.Contains("\\documentclass");
        foreach (var line in lines)
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal)) { fence = !fence; result.Add(line.TrimEnd()); continue; }
            if (fence || line.StartsWith("    ", StringComparison.Ordinal) && markdown || line.StartsWith('|') || latex && Regex.IsMatch(line, @"^\s*[\\%&]|&")) { result.Add(line); continue; }
            // Two spaces at the end are a line break in Markdown.
            var l = Line(line, curly && !latex, latex); if (markdown && line.EndsWith("  ", StringComparison.Ordinal) && l.Length > 0) l += "  ";
            if (!latex && Bullet().Match(l) is { Success: true } b) l = b.Groups["i"].Value + bullet + " " + l[b.Length..].TrimStart();
            result.Add(l);
        }
        // One blank line is enough between paragraphs.
        var s = new StringBuilder(); var empty = 0; fence = false; for (var k = 0; k < result.Count; k++) { if (result[k].TrimStart().StartsWith("```", StringComparison.Ordinal)) fence = !fence; empty = result[k].Trim().Length == 0 ? empty + 1 : 0; if (empty > 1 && !fence) continue; s.Append(result[k]); if (k < result.Count - 1) s.Append('\n'); }
        return s.ToString().Replace("\n", nl);
    }

    private static string Line(string line, bool curly, bool latex)
    {
        var lead = line.Length - line.TrimStart().Length; var body = line[lead..].TrimEnd(); if (!TextTools.HasEnglish(body)) return line.TrimEnd();
        var kept = new List<string>(); body = Keep().Replace(body, m => { kept.Add(m.Value); return "\uE000" + (char)(0xE100 + kept.Count - 1) + "\uE001"; }); if (kept.Count > 5000) return line;
        if (!TextTools.IsMostlyCjk(body))      // Chinese marks inside English
            body = Regex.Replace(body, @"(?<=[A-Za-z0-9)\]'""”’])\s*([，。；：？！、])\s*(?=(.?))", m => (m.Groups[1].Value[0] switch { '，' or '、' => ",", '。' => ".", '；' => ";", '：' => ":", '？' => "?", _ => "!" }) + (m.Groups[2].Value is "" or "\"" or "”" or ")" ? "" : " ")).Replace('（', '(').Replace('）', ')');
        body = Regex.Replace(body, @"[ \t\u00A0]{2,}", " ");
        body = Regex.Replace(body, @"(?<=[\p{L}\p{N})\]”’""']) +(?=[,;:!?](?:\s|$)|\.(?:\s|$))", "");
        body = Regex.Replace(body, @"(?<=[\p{L}\p{N})]) +([,;])(?=[A-Za-z])", "$1 ");
        body = Regex.Replace(body, @"(?<=[a-z]{2}[)\]”’""]?)([,;])(?=[A-Za-z])", "$1 ");
        body = Regex.Replace(body, @"(?<=(?<![\w.])[a-z]{2,})([.!?])(?=(?:[A-Z][a-z]+|I)\b(?![(.]))", "$1 ");
        body = Regex.Replace(body, @"\( +(?=\S)", "("); body = Regex.Replace(body, @"(?<=\S) +\)", ")"); body = Regex.Replace(body, @"(?<=[a-z]{2})\((?=[a-z]{3,}[ ,)])(?!s\)|es\))", " (");
        if (!latex) body = Regex.Replace(body, @"(?<=[A-Za-z]) (?:--|–) (?=[A-Za-z])", " — ");
        if (curly && body.Count(c => c == '"') % 2 == 0) { var open = true; body = Regex.Replace(body, "\"", _ => { var q = open ? "“" : "”"; open = !open; return q; }); }
        for (var k = kept.Count - 1; k >= 0; k--) body = body.Replace("\uE000" + (char)(0xE100 + k) + "\uE001", kept[k]);
        return line[..lead] + body;
    }

    [GeneratedRegex(@"`[^`]+`|\$\$.+?\$\$|(?<!\\)\$[^$\n]+?\$|\\[A-Za-z]+(?:\[[^\]]*\])?(?:\{[^{}]*\})*|(?:https?://|www\.)\S+|\S+@\S+\.\w+|\b[\w-]+\.(?:com|org|net|edu|io|cn|js|py|cs|txt|md|docx?|pdf|exe)\b\S*|(?:[A-Za-z]:)?(?:[\\/][\w.\-]+){2,}|(?<![\p{L}\p{N}])[:;]-?[)(DPp](?![\p{L}\p{N}])|\.{3,}")] private static partial Regex Keep();
    [GeneratedRegex(@"^(?<i>\s*)(?<m>[-*•·])\s+(?=\S)(?!\*)")] private static partial Regex Bullet();
}
