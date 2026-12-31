using System.Text.RegularExpressions;
using WriteLark.Contracts;

namespace WriteLark.Core;

/// <summary>What the whole text still lacks for its scene: shown in the panel, never as an underline.</summary>
public static class Tips
{
    private static bool Has(string text, string pattern) => Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private const string Greeting = @"^\s*(?:dear|hi|hello|hey|good (?:morning|afternoon|evening)|to whom it may concern)\b",
        Closing = @"(?:^|\n)\s*(?:best regards|kind regards|warm regards|regards|sincerely|yours (?:sincerely|faithfully|truly)|best wishes|best|thanks|thank you|many thanks|cheers)\s*[,，!.]?\s*(?:\n|$)";

    public static List<string> For(string text, Tone tone, FieldContext context)
    {
        var tips = new List<string>(); var words = Regex.Count(text, @"\b[A-Za-z][\w'’-]*\b");
        if (words < 15) return tips;
        switch (tone.Mode)
        {
            case WritingMode.Email or WritingMode.Business:
                if (!Has(text, Greeting)) tips.Add(tone.Level >= 60 ? "缺少称呼，例如 Dear Dr. Smith," : "可以加一句称呼，例如 Hi Anna,");
                if (words > 25 && !Has(text, Closing)) tips.Add(tone.Level >= 60 ? "缺少落款，例如 Kind regards, 加上姓名" : "可以加落款，例如 Best, 加上名字");
                if (Has(text, @"^\s*dear (?:sir|madam)") && Has(text, @"(?:^|\n)\s*(?:yours )?sincerely")) tips.Add("Dear Sir or Madam 配 Yours faithfully；写了姓名才配 Yours sincerely");
                if (tone.Level >= 60 && Has(text, @"^\s*(?:hi|hey)\b")) tips.Add("正文较正式，称呼宜用 Dear");
                if (words > 40 && !text.Contains('?') && !Has(text, @"\b(?:please|could you|would you|(?:ask|asking|wondering|wonder) (?:if|whether|for)|request(?:ing)?|(?:can|could|may) I|would like (?:to|you)|let me know|look forward|appreciate|must|need to|have to|confirm|send (?:me|us))\b")) tips.Add("没有看到明确的请求或下一步，对方可能不知道要做什么");
                if (Has(text, @"\battach(?:ed|ment)\b")) tips.Add("提到了附件，发送前确认已经添加");
                if (words > 180 && Regex.Count(text, @"\n\s*\n") < 2) tips.Add("内容较长，建议分成几个短段落");
                break;
            case WritingMode.Job:
                if (words > 40 && !Has(text, @"\d")) tips.Add("没有任何数字，可以用数据说明成果，例如规模、比例、时间");
                if (Has(text, @"\b(?:responsible for|in charge of|duties included)\b")) tips.Add("用 Led、Built、Improved 等动词开头，比 responsible for 更有力");
                if (Has(text, @"\b(?:hard-?working|team player|fast learner|detail-oriented|passionate)\b")) tips.Add("hard-working、team player 等说法较空，换成具体事例更可信");
                break;
            case WritingMode.Essay:
                if (words > 120 && !Has(text, @"\b(?:in conclusion|to conclude|to sum up|overall|in summary)\b")) tips.Add("还没有结论段");
                if (words > 120 && !Has(text, @"\b(?:for example|for instance|such as)\b")) tips.Add("可以补一个具体例子来支撑观点");
                if (Regex.Matches(text, @"[^\n]+").Any(p => Regex.Count(p.Value, @"\b\w+\b") > 220)) tips.Add("有段落超过 220 词，建议拆分，每段只讲一个论点");
                break;
            case WritingMode.Academic:
                var section = tone.Section.Length > 0 ? tone.Section : SceneDetector.Section(text);
                if (section == "abstract" && words > 60)
                {
                    if (!Has(text, @"\b(?:results?|find|found|show(?:s|ed)?|achieve[sd]?|demonstrate[sd]?|outperform)")) tips.Add("摘要里没有主要结果");
                    if (!Has(text, @"\b(?:propose|present|develop|introduce|method|approach|using|based on)\b")) tips.Add("摘要里没有说明方法");
                    if (words > 300) tips.Add($"摘要现在 {words} 词，多数期刊限制在 150–250 词");
                }
                if (section == "methods" && Regex.Count(text, @"\b(?:is|are) (?:collected|measured|recorded|performed|conducted|recruited)\b", RegexOptions.IgnoreCase) > 1) tips.Add("方法部分描述已完成的步骤，通常用过去时");
                if (Has(text, @"\b(?:previous (?:studies|work|research)|it has been shown|many studies|researchers have)\b") && !TextTools.Protected(text).Any(p => Has(text.Substring(p.Start, p.Length), @"cite|\d{4}|^\[\d"))) tips.Add("提到了前人研究，但没有看到引用");
                Citations(text, tone, tips);
                foreach (var (a, b) in new[] { ("data set", "dataset"), ("time series", "time-series"), ("modelling", "modeling"), ("behaviour", "behavior"), ("colour", "color"), ("e-mail", "email") })
                    if (Has(text, $@"\b{a}s?\b") && Has(text, $@"\b{b}s?\b")) tips.Add($"{a} 和 {b} 混用，全文统一一种写法");
                foreach (Match m in Regex.Matches(text, @"\b([A-Z]{2,6})s?\b").DistinctBy(m => m.Groups[1].Value).Take(12))
                    if (m.Groups[1].Value is { } abbr && !Has(text, $@"\(\s*{abbr}s?\s*\)|{abbr}\s*\(") && Regex.Count(text, $@"\b{abbr}s?\b") > 1 && abbr is not ("USA" or "UK" or "US" or "EU" or "DNA" or "RNA" or "GPU" or "CPU" or "PDF" or "II" or "III" or "IV")) { tips.Add($"缩写 {abbr} 第一次出现时应写出全称"); break; }
                break;
        }
        return tips;
    }

    private static void Citations(string text, Tone tone, List<string> tips)
    {
        var numbered = Has(text, @"\[\d+(?:\s*[,–-]\s*\d+)*\]"); var authors = Has(text, @"\([A-Z][\w'’-]+[^()\n]{0,40}\d{4}[a-z]?\)");
        if (numbered && authors) tips.Add("同时出现了编号引用 [1] 和作者年份引用，全文应统一");
        else if (tone.Citation == "IEEE" && authors) tips.Add("IEEE 格式用编号引用，例如 [1]");
        else if (tone.Citation is "APA" or "MLA" && numbered) tips.Add($"{tone.Citation} 格式不用编号，用括号内作者{(tone.Citation == "APA" ? "和年份 (Smith, 2020)" : "和页码 (Smith 42)")}");
        if (tone.Citation == "APA" && Has(text, @"\([A-Z][\w'’-]+ and [A-Z][\w'’-]+,? \d{4}\)")) tips.Add("APA 括号内两位作者之间用 &，例如 (Smith & Lee, 2020)");
    }
}
