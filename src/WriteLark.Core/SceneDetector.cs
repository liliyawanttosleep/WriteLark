using System.Text.RegularExpressions;
using WriteLark.Contracts;

namespace WriteLark.Core;

/// <summary>Guesses the writing scene from the site or program, the text itself and the words around the input box. Local only.</summary>
public static class SceneDetector
{
    private static readonly (string Host, WritingMode Mode)[] Hosts =
    [
        ("overleaf.com", WritingMode.Academic), ("arxiv.org", WritingMode.Academic), ("editorialmanager.com", WritingMode.Academic), ("manuscriptcentral.com", WritingMode.Academic), ("openreview.net", WritingMode.Academic),
        ("turnitin.com", WritingMode.Essay), ("instructure.com", WritingMode.Essay), ("blackboard.com", WritingMode.Essay), ("gradescope.com", WritingMode.Essay),
        ("linkedin.com/messaging", WritingMode.Business), ("linkedin.com", WritingMode.Job), ("indeed.com", WritingMode.Job), ("greenhouse.io", WritingMode.Job), ("lever.co", WritingMode.Job), ("myworkdayjobs.com", WritingMode.Job),
        ("web.whatsapp.com", WritingMode.Chat), ("web.telegram.org", WritingMode.Chat), ("messenger.com", WritingMode.Chat), ("discord.com", WritingMode.Chat), ("wx.qq.com", WritingMode.Chat), ("instagram.com", WritingMode.Social),
        ("twitter.com", WritingMode.Social), ("x.com", WritingMode.Social), ("facebook.com", WritingMode.Social), ("reddit.com", WritingMode.Social), ("weibo.com", WritingMode.Social), ("youtube.com", WritingMode.Social), ("tiktok.com", WritingMode.Social),
        ("slack.com", WritingMode.Email), ("teams.microsoft.com", WritingMode.Email), ("teams.live.com", WritingMode.Email),
    ];
    private static readonly string[] MailHosts = ["mail.google.com", "outlook.live.com", "outlook.office.com", "outlook.office365.com", "mail.qq.com", "exmail.qq.com", "mail.163.com", "mail.126.com", "mail.yahoo.com", "proton.me", "mail.sina.com.cn", "icloud.com/mail"];
    private static readonly Dictionary<string, WritingMode> Apps = new(StringComparer.OrdinalIgnoreCase)
    { ["WeChat"] = WritingMode.Chat, ["Weixin"] = WritingMode.Chat, ["QQ"] = WritingMode.Chat, ["Telegram"] = WritingMode.Chat, ["Discord"] = WritingMode.Chat, ["WhatsApp"] = WritingMode.Chat, ["OUTLOOK"] = WritingMode.Email, ["olk"] = WritingMode.Email, ["Thunderbird"] = WritingMode.Email, ["ms-teams"] = WritingMode.Email, ["slack"] = WritingMode.Email, ["DingTalk"] = WritingMode.Email, ["texstudio"] = WritingMode.Academic };

    private static int Count(string text, string pattern) => Regex.Count(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static Tone Detect(string text, FieldContext context)
    {
        var host = context.Host.ToLowerInvariant();
        bool On(string site) { var name = site.Split('/')[0]; var h = host.Split('/')[0]; return (h == name || h.EndsWith("." + name, StringComparison.Ordinal)) && (!site.Contains('/') || host.Contains(site[(site.IndexOf('/') + 1)..], StringComparison.Ordinal)); }
        if (MailHosts.Any(On) || Apps.GetValueOrDefault(context.App) == WritingMode.Email && context.App.ToLowerInvariant() is "outlook" or "olk" or "thunderbird") return Mail(text, context, context.App.Length > 0 && host.Length == 0 ? "邮件软件" : "网页邮箱");
        var site = Hosts.FirstOrDefault(h => On(h.Host));
        if (site.Host is not null && site.Mode is WritingMode.Academic or WritingMode.Chat) return Make(site.Mode, site.Host);
        if (context.App.Length > 0 && host.Length == 0 && Apps.TryGetValue(context.App, out var byApp) && byApp != WritingMode.Email) return Make(byApp, context.App);

        if (site.Host is null && Personal(text) is { } own) return new Tone(WritingMode.General, 45, true, own);
        var byText = FromText(text);
        if (byText is { } t && t.Score >= 3) return t.Mode is WritingMode.Email or WritingMode.Business ? Mail(text, context, "文字像邮件") : Make(t.Mode, "文字特征", text);
        if (site.Host is not null) return Make(site.Mode, site.Host);
        if (context.App.Length > 0 && host.Length == 0 && Apps.TryGetValue(context.App, out byApp)) return Make(byApp, context.App);
        var around = context.Title + "\n" + context.Nearby;
        if (Count(around, @"\b(?:cover letter|personal statement|why do you want|work experience|resume|curriculum vitae|job application)\b") > 0) return Make(WritingMode.Job, "页面内容");
        if (Count(around, @"\b(?:abstract|manuscript|thesis|dissertation|journal|peer review|reviewer)\b") > 1) return Make(WritingMode.Academic, "页面内容", text);
        if (Count(around, @"\b(?:essay|assignment|homework|report|coursework)\b") > 0) return Make(WritingMode.Essay, "页面内容");
        if (Count(around, @"\b(?:reply|forward|subject|inbox|cc|bcc)\b|回复|收件人|主题") > 1) return Mail(text, context, "页面内容");
        if (Count(around, @"\b(?:comment|post|tweet|share your thoughts)\b|评论") > 0) return Make(WritingMode.Social, "页面内容");
        if (byText is { Score: >= 2 } weak) return weak.Mode is WritingMode.Email or WritingMode.Business ? Mail(text, context, "文字像邮件") : Make(weak.Mode, "文字特征", text);
        return new Tone(WritingMode.General, Modes.DefaultLevel(WritingMode.General), true, "暂时看不出场景");
    }

    /// <summary>A diary or a self-introduction begins like a mail but is none.</summary>
    private static string? Personal(string text) => Regex.IsMatch(text, @"^\s*dear diary\b", RegexOptions.IgnoreCase) ? "文字像日记"
        : Regex.IsMatch(text, @"^\s*(?:(?:hello|hi|good (?:morning|afternoon|evening))[,!]?\s+(?:everyone|everybody|all|class|guys|ladies and gentlemen|dear \w+)\b|(?:hello|hi)?[,!.]?\s*my name (?:is|call\w*)\b)", RegexOptions.IgnoreCase) && Regex.IsMatch(text, @"\b(?:my name|I am from|I'm from|I come from|years old|introduce myself|my hobby|my hobbies|in my family)\b", RegexOptions.IgnoreCase) ? "文字像自我介绍" : null;

    private static (WritingMode Mode, int Score)? FromText(string text)
    {
        var words = Count(text, @"\b\w+\b"); if (words < 3) return null;
        if (Personal(text) is not null) return null;
        var items = Count(text, @"(?:^|\n)\s*(?:[-–•*]\s*)?(?!I\b)(?:[A-Z][a-z]+ed|Led|Built|Wrote|Won|Ran|Made|Taught|Cut|Drew|Held|Familiar (?:with|to)|Proficient in|Skilled in|Responsible for|Know)\b[^\n]{8,}");
        var heads = Count(text, @"(?:^|\n)\s*(?:education|(?:work |internship |project |research )?experiences?|projects?|(?:technical |language )?skills?|awards?(?: and honou?rs)?|honou?rs|certificates?|languages?)\s*:?\s*(?=\n|$)") + Count(text, @"\b(?:GPA|B\.?(?:Eng|Sc|A)\b|M\.?(?:Eng|Sc)\b|Bachelor of|Master of|CET-?[46]|IELTS|TOEFL)\b");
        if (items >= 2 && heads >= 1 || items >= 3 || heads >= 3) return (WritingMode.Job, 4);
        // To a recruiter.
        if (Regex.IsMatch(text, @"^\s*(?:hi|hello|dear)\s+(?:ms|mr|mrs|dr|hiring|recruit\w*)\b", RegexOptions.IgnoreCase) && Count(text, @"\b(?:recruit\w*|vacancy|internships?|intern|visas?|interview|graduat\w+|resume|résumé|cv|(?:the|this|your) [\w ]{0,30}(?:job|position|role)|salary|hiring)\b") >= 2) return (WritingMode.Job, 5);
        // A referee report, or an answer to one.
        if (Count(text, @"\b(?:referee|reviewer|the manuscript|the authors?|major (?:revision|comments|concerns)|minor (?:revision|comments|concerns)|resubmi\w+|robustness|identification strategy|the main claim|this (?:paper|submission)|the literature|causal|confound\w*)\b") >= 3 && !Regex.IsMatch(text, @"^\s*(?:dear|hi|hello)\b", RegexOptions.IgnoreCase)) return (WritingMode.Academic, 6);
        var scores = new Dictionary<WritingMode, int>
        {
            [WritingMode.Academic] = Math.Min(3, Count(text, @"\\(?:cite|ref|section|begin)|\bet al\.|\[\d+\]|\(\w+,? \d{4}\)")) * 2 + Math.Min(4, Count(text, @"\b(?:we propose|in this (?:paper|study|article)|our (?:results|findings|method|model|experiments)|hypothes[ie]s|p\s?[<=]\s?0?\.\d+|statistically significant|previous (?:studies|work|research)|literature|methodology|dataset|baseline|estimator|regression|theorem|participants were|state-of-the-art)\b")) + (Count(text, @"^\s*(?:Abstract|Introduction|Methods?|Results|Discussion|References)\s*$|\babstract\b[:.—-]") > 0 ? 2 : 0),
            [WritingMode.Email] = (Regex.IsMatch(text, @"^\s*(?:dear|hi|hello|hey|good (?:morning|afternoon|evening))\b[^\n]{0,50}[,，:!\n]", RegexOptions.IgnoreCase) ? 2 : 0) + (Count(text, @"(?:^|\n)\s*(?:best regards|kind regards|regards|sincerely|yours (?:sincerely|faithfully|truly)|best wishes|best|thanks|many thanks|cheers)\s*[,，!]?\s*(?:\n|$)") > 0 ? 2 : 0) + Math.Min(2, Count(text, @"\b(?:i am writing to|i hope this (?:email|finds)|please find attached|look forward to (?:hearing|your)|thank you for your (?:email|reply|time)|let me know if)\b")),
            [WritingMode.Job] = Math.Min(4, Count(text, @"\b(?:i am applying|apply for the|cover letter|years of experience|my (?:skills|qualifications)|internship|bachelor'?s|master'?s degree|proficient in|hiring manager|resume|responsible for (?:managing|leading))\b")) + (Count(text, @"(?:^|\n)\s*[•\-–*]\s*(?:led|managed|developed|designed|built|created|improved|reduced|increased|analyzed|implemented)\b") >= 2 ? 3 : 0),
            [WritingMode.Essay] = words < 40 ? 0 : Math.Min(4, Count(text, @"\b(?:in conclusion|firstly|secondly|to sum up|some people (?:think|believe|argue)|this essay|on the one hand|on the other hand|nowadays|in my opinion|advantages and disadvantages)\b")),
            [WritingMode.Chat] = Math.Min(4, Count(text, @"\b(?:lol|haha+|omg+|gm|hbu|wyd|tmrw|tmr|luv|fam|\w*([a-z])\1{2,}|gonna|wanna|btw|thx|u|ur|dude|bro|yeah|yep|nah|idk|tbh|brb|cya|see ya|wassup|what's up|pls|plz|ngl|ttyl|omw|lmao|smol|doggo|bestie\w*|fr fr|so{3,}|ikr|rn)\b|\uD83D[\uDE00-\uDE4F]|:\)|:D|😂") * 2),
            [WritingMode.Social] = Math.Min(3, Count(text, @"(?<!\w)#\w+") * 2),
        };
        var best = scores.MaxBy(s => s.Value);
        if (best.Value >= 2) return (best.Key, best.Value);
        // An article or a story: long, in paragraphs, with people who speak or an "I" who tells.
        return words >= 180 && Count(text, @"\n") >= 2 && Count(text, @"[""”]\s+(?:he|she|I|they)\s+(?:said|says|asked)|\b(?:he|she|I|they) (?:said|says|asked|told)\b|\b(?:once|one (?:morning|evening|day)|stories|story)\b") >= 2 ? (WritingMode.Article, 2) : null;
    }

    private static Tone Mail(string text, FieldContext context, string why)
    {
        var all = text + "\n" + context.Nearby;
        var chatty = Count(text, @"\b(?:lol|haha+|gonna|wanna|thx|yeah|dude|bro|see ya|hang out|miss you|weekend plans)\b|:\)|!{2,}") * 2 + Count(text, @"^\s*(?:hey|yo)\b|\bcheers\b|\blove,");
        var teacher = Regex.IsMatch(text, @"^\s*(?:hi|hello|hey|dear|good (?:morning|afternoon|evening))[,!]?\s+(?:professor|prof\b|dr\b|teacher|sir|madam)", RegexOptions.IgnoreCase) || Count(context.Nearby, @"\b(?:professor|prof\.)") > 0 ? 3 : 0;
        var formal = teacher + Count(text, @"\b(?:dear (?:professor|prof\.?|dr\.?|mr\.?|mrs\.?|ms\.?|sir|madam|hiring|editor|committee|team)|yours (?:sincerely|faithfully)|sincerely|kind regards|would appreciate|at your earliest convenience|pursuant|invoice|contract|proposal|quotation|client|deadline|payment terms|price per|per unit|purchase order|nda|shipment|supplier|warranty|liability|recommendation letter)\b") * 2
            + Math.Min(2, Count(text, @"\b(?:i am writing to|regarding|best regards|please find attached|i would like to)\b")) - (Regex.IsMatch(text, @"^\s*(?:hi|hey|hello)\b", RegexOptions.IgnoreCase) ? 1 : 0)
            + Math.Min(2, Count(context.Nearby + context.Title, @"\b(?:invoice|contract|proposal|quotation|purchase order|payment terms|unit price|nda|supplier|shipment|meeting|professor|application|interview|regards)\b"));
        if (Count(text, @"\b(?:apply for|application for|cover letter|position of|hiring manager|my resume|my cv)\b") > 0) return new Tone(WritingMode.Job, 80, true, why + "，内容是求职");
        if (chatty >= 2 && chatty > formal) return new Tone(WritingMode.Chat, 20, true, why + "，语气像朋友");
        return formal >= 2 ? new Tone(WritingMode.Business, 70, true, why + "，内容较正式") : new Tone(WritingMode.Email, 40, true, why);
    }

    private static Tone Make(WritingMode mode, string why, string text = "") => new(mode, Modes.DefaultLevel(mode), true, why, mode == WritingMode.Academic ? Section(text) : "");

    public static string Section(string text)
    {
        if (Regex.IsMatch(text, @"^\s*(?:\\begin\{abstract\}|abstract\b)", RegexOptions.IgnoreCase)) return "abstract";
        foreach (var (name, pattern) in new[] { ("introduction", "introduction"), ("methods", "(?:materials and )?methods?|methodology"), ("results", "results?|experiments?"), ("discussion", "discussion|conclusions?") })
            if (Regex.IsMatch(text, @"^\s*(?:\\section\*?\{)?(?:\d+\.?\s+)?(?:" + pattern + @")\b\}?\s*(?:\n|$)", RegexOptions.IgnoreCase)) return name;
        return "";
    }
}
