using System.Text.RegularExpressions;
using WriteLark.Contracts;

namespace WriteLark.Core;

/// <summary>
/// Exact rules for mistakes typical of Chinese learners. They answer at once and without a model, and cover what the
/// small local model tends to miss. A rule belongs here only if it is practically never wrong.
/// </summary>
public sealed class EslRules
{
    private static readonly Dictionary<string, string> Participles = "went=gone|saw=seen|took=taken|wrote=written|ate=eaten|began=begun|broke=broken|spoke=spoken|chose=chosen|drove=driven|gave=given|knew=known|forgot=forgotten|drank=drunk|sang=sung|swam=swum|fell=fallen|flew=flown|grew=grown|threw=thrown|wore=worn|stole=stolen|rode=ridden|came=come|became=become|ran=run|did=done".Split('|').Select(x => x.Split('=')).ToDictionary(x => x[0], x => x[1]);

    private sealed record Rule(string Id, Regex Pattern, Func<Match, string?> Fix, string Why);
    private readonly WordBook _book;
    private readonly List<Rule> _rules = [];

    private const string Pron3 = "he|she|it", Months = "January|February|March|April|May|June|July|August|September|October|November|December",
        Days = "Monday|Tuesday|Wednesday|Thursday|Friday|Saturday|Sunday",
        Modal = "can|could|will|would|shall|should|may|might|must|can't|cannot|couldn't|won't|wouldn't|shouldn't|don't|doesn't|didn't",
        Counts = "two|three|four|five|six|seven|eight|nine|ten|many|several|these|those|both|various|a few";
    private static readonly HashSet<string> Uncountable = [.. "information advice furniture homework equipment luggage baggage knowledge news traffic research software hardware evidence progress feedback vocabulary scenery jewelry machinery cash bread weather".Split(' ')];
    private static readonly HashSet<string> SamePlural = [.. "people sheep fish deer series species means data media criteria phenomena police cattle aircraft staff works statistics mathematics physics economics politics headquarters percent".Split(' ')];
    private static readonly HashSet<string> NotVerbs = [.. "also always often never usually sometimes just really only still even almost already not then now all both".Split(' ')];

    private bool PluralNoun(string w) => w is "people" or "children" || !Uncountable.Contains(w) && !SamePlural.Contains(w) && _book.Find(w) is not null && _book.BaseOf(w) != w && _book.Find(_book.BaseOf(w)) is { } root && root.Is('n') && w is not ("times" or "hours" or "minutes" or "days" or "weeks" or "months" or "years" or "miles" or "dollars" or "pounds");

    public EslRules(WordBook book)
    {
        _book = book;
        Add("although-but", @"\b(?<a>(?:al)?though|even though)\b(?<m>[^.!?;\n]{3,90}?,\s*)but\s+", m => m.Groups["a"].Value + m.Groups["m"].Value, "although 和 but 不能同时用，保留一个即可");
        Add("because-so", @"(?<=^|[.!?]\s)(?<a>because|since)\b(?<m>[^.!?;\n]{3,90}?,\s*)so\s+(?!that\b|far\b|much\b|many\b)", m => m.Groups["a"].Value + m.Groups["m"].Value, "because 和 so 不能同时用，保留一个即可");
        // Word pairs carried over from Chinese. The part to change is matched alone; its surroundings are only looked at.
        Add("since-therefore", @"(?<=(?:^|[.!?]\s)(?:because|since|as)\b[^.!?;\n]{3,90}?,\s*)(?:therefore|thus|hence)\s+(?=\w)", _ => "", "because / since 已经表示因果，后面不再用 therefore");
        Add("despite-clause", @"\b(?:despite|in spite of)\s+(?=(?:I|he|she|we|they|there)\s+[a-z])", _ => "although ", "despite 后面接名词或 -ing；接句子用 although");
        Add("open-light", @"\b(?<v>open|opens|opened|opening|close|closes|closed|closing)(?=\s+(?:the|your|my|a|all the|both)?\s*(?:lights?|lamps?|TV|television|computers?|air[- ]?conditioner|radio|heater|fan)(?=\s*(?:[.,;!?]|$)|\s+(?:and|or|when|before|after|if|because|please|for|in|at|on|last|this|yesterday|today|tonight|tomorrow|while|so|then|now)\b))", m => m.Groups["v"].Value.ToLowerInvariant() switch { "open" => "turn on", "opens" => "turns on", "opened" => "turned on", "opening" => "turning on", "close" => "turn off", "closes" => "turns off", "closed" => "turned off", _ => "turning off" }, "开关电器用 turn on / turn off，open 和 close 用于门窗");
        Add("price-expensive", @"(?<=\bprices?\b[^.,;!?\n]{0,50}\b(?:is|are|was|were|be|seems?|looks?)\s+(?:(?:very|too|so|quite|really|not|a bit|a little|extremely)\s+)*)(?<a>expensive|cheap)\b", m => m.Groups["a"].Value.ToLowerInvariant() == "cheap" ? "low" : "high", "价格用 high / low，东西才用 expensive / cheap");
        Add("learn-knowledge", @"\b(?<v>learn|learns|learned|learnt|learning|study|studied|studying)(?=\s+(?:(?:a|lot|lots|of|much|more|some|new|the|many|useful|professional|basic|theoretical|practical|enough|different|kinds)\s+)*knowledge\b)", m => m.Groups["v"].Value.ToLowerInvariant() switch { "learns" => "gains", "learned" or "learnt" or "studied" => "gained", "learning" or "studying" => "gaining", _ => "gain" }, "knowledge 搭配 gain / acquire，不用 learn");
        Add("make-photo", @"\b(?<v>make|makes|made|making)(?=\s+(?:a|an|some|the|many|several|two|three|lots of|a lot of|a few)\s+(?:\w+\s+)?(?:photos?|photographs?|selfies?)(?=\s*(?:[.,;!?]|$)|\s+(?:and|or|when|before|after|if|because|please|for|in|at|on|last|this|yesterday|today|tonight|tomorrow|while|so|then|now)\b))", m => m.Groups["v"].Value.ToLowerInvariant() switch { "makes" => "takes", "made" => "took", "making" => "taking", _ => "take" }, "拍照用 take a photo");
        Add("big-rain", @"\bbig(?=\s+(?<n>rain|snow|wind|traffic|fog)(?=\s*(?:[.,;!?]|$)|\s+(?:and|or|when|before|after|if|because|please|for|in|at|on|last|this|yesterday|today|tonight|tomorrow|while|so|then|now)\b))", m => m.Groups["n"].Value.ToLowerInvariant() switch { "wind" => "strong", "fog" => "thick", _ => "heavy" }, "雨雪、车流用 heavy，风用 strong，不用 big");
        Add("traffic-crowded", @"(?<=\btraffic\s+(?:is|was|gets|got|becomes|became)\s+(?:(?:very|too|so|quite|really|always|often|extremely)\s+)*)(?:crowded|busy and crowded|jammed)\b", _ => "heavy", "traffic 用 heavy 形容；道路、车厢才用 crowded");
        Add("make-experiment", @"\b(?<v>make|makes|made|making)(?=\s+(?:an|the|some|several|many|two|three|this|these|our)\s+(?:\w+\s+)?experiments?(?=\s*(?:[.,;!?]|$)|\s+(?:and|or|when|before|after|if|because|please|for|in|at|on|last|this|yesterday|today|tonight|tomorrow|while|so|then|now|to|with|by|about|of|on)\b))", m => m.Groups["v"].Value.ToLowerInvariant() switch { "makes" => "conducts", "made" => "conducted", "making" => "conducting", _ => "conduct" }, "做实验用 do / conduct an experiment");
        Add("do-call", @"\b(?<v>do|does|did|doing)(?=\s+(?:a|some|the|many|several)\s+phone\s+calls?\b)", m => m.Groups["v"].Value.ToLowerInvariant() switch { "does" => "makes", "did" => "made", "doing" => "making", _ => "make" }, "打电话用 make a phone call");
        Add("look-tv", @"\b(?<v>look|looks|looked|looking|see|saw|seeing)(?=\s+(?:the\s+)?(?:TV|television)(?=\s*(?:[.,;!?]|$)|\s+(?:and|or|when|before|after|if|because|please|for|in|at|on|last|this|yesterday|today|tonight|tomorrow|while|so|then|now)\b))", m => m.Groups["v"].Value.ToLowerInvariant() switch { "looks" => "watches", "looked" or "saw" => "watched", "looking" or "seeing" => "watching", _ => "watch" }, "看电视用 watch TV");
        Add("pieces-of", @"\b(?<c>two|three|four|five|six|seven|eight|nine|ten|several|many|\d+)\s+(?<x>new\s+|old\s+|useful\s+|important\s+)?(?<n>equipment|furniture|luggage|baggage|advice|information|evidence|news|clothing|jewell?ery)s?(?=\s*(?:[.,;!?]|$)|\s+(?:last|this|yesterday|in|for|from|to|on|and|that|which|about|were|are|with)\b)", m => $"{m.Groups["c"].Value} {(m.Groups["x"].Value.Length > 0 ? m.Groups["x"].Value : "")}pieces of {m.Groups["n"].Value}", "不可数名词，计数用 a piece of / two pieces of");
        Add("sense-adverb", @"(?<=\b(?:sounds?|sounded|smells?|smelled|tastes?|tasted|feels?|felt|looks?|looked)\s+(?:(?:very|so|really|quite)\s+)?)(?<a>beautiful|nice|wonderful|terrib|delicious|strange|great|horrib)ly(?=\s*(?:[.,;!?]|$))", m => m.Groups["a"].Value + (m.Groups["a"].Value.EndsWith('b') ? "le" : ""), "sound、look、taste 等后面用形容词");
        Add("feeling-ing", @"(?<=\b(?:(?:I|we)\s+(?:am|are|was|were|feel|felt|got|get)|I'm|we're)\s+(?:(?:very|so|really|too|quite|extremely|a bit|a little)\s+)?)(?<a>bor|excit|surpris|tir|embarrass|confus|disappoint|frustrat|interest)ing(?=\s*(?:[.,;!?]|$)|\s+(?:about|with|by|at|in|that|when|during|because|after)\b)", m => m.Groups["a"].Value + "ed", "形容人的感受用 -ed，形容事物用 -ing");
        Add("quite-quiet", @"\b(?<=\b(?:very|so|too|keep|stay|be|kept)\s+)quite\b(?!\s+(?:a|an|the|some)\b)|\bquite(?=\s*[.;!?]|\s+(?:here|during|on\s+(?:week\w+|\w+day)|at\s+night|in\s+the\s+(?:morning|evening|library|room)))(?<=\b(?:is|are|was|were|usually|always|it's)\s+quite)", _ => "quiet", "“安静”是 quiet，quite 是“相当”");
        Add("until-by", @"(?<=\b(?<!\bnot\s|n't\s|\bnot be\s|\bcannot\s)(?:send|finish|deliver|pay|complete|reply|submit|ship|confirm|return|provide|sent|finished|delivered|paid|completed|submitted|shipped|confirmed|returned|done|ready)\b[^.!?;,\n]{0,60}?\s)until(?=\s+(?:the end of|\d|next|this|tomorrow|tonight|noon|(?:Mon|Tues|Wednes|Thurs|Fri|Satur|Sun)day|(?:January|February|March|April|May|June|July|August|September|October|November|December)\b))", m => "by", "截止时间用 by（不晚于）；until 表示一直持续到");
        Add("fewer", @"\bless(?=\s+(?<n>[a-z]{3,}s)\b(?!\s+(?:is|was)\b))", m => PluralNoun(m.Groups["n"].Value) ? "fewer" : null, "可数名词复数前用 fewer，less 用于不可数名词");
        Add("most-of", @"\b(?<q>[Mm]ost) of (?=(?<n>[a-z]{3,}s|people|children)\b)", m => PluralNoun(m.Groups["n"].Value) ? m.Groups["q"].Value + " " : null, "泛指时说 most students；有 the / my 时才用 most of the students");
        Add("masters", @"\bmaster(?=\s+(?:students?|degree|thesis|programs?|programmes?)\b)", _ => "master's", "“硕士的”是 master's，要加 's");
        Add("i-first", @"(?<=^|[.!?,]\s*|\b(?:and|but|so|because|when)\s+)(?<i>I|Me|me)\s+and\s+(?<w>(?:my|the|his|her|our)\s+(?:\w+\s+)?(?:mother|father|mom|mum|dad|parents|brother|sister|friends?|classmates?|roommates?|wife|husband|family|teacher|colleagues?|boss|team|girlfriend|boyfriend|cousin|grandmother|grandfather))\b", m => char.ToUpperInvariant(m.Groups["w"].Value[0]) + m.Groups["w"].Value[1..] + " and I", "英语里把自己放在后面：My mother and I");
        Add("persons", @"(?<=\b(?:two|three|four|five|six|seven|eight|nine|ten|\d+|many|several|some)\s+)persons\b", _ => "people", "person 的复数一般用 people");
        Add("play-computer", @"(?<=\bplay(?:s|ed|ing)?\s+)(?:the\s+)?computer(?=\s*(?:[.,;!?]|$)|\s+(?:with|in|on|at|and|all|every|for|after|until)\b)", _ => "computer games", "“玩电脑”说 play computer games，或 play on the computer");
        Add("weekend", @"\b[Ii]n(?=\s+(?:the|this|last|every)\s+weekends?\b)", m => m.Value[0] == 'I' ? "At" : "at", "周末用 at / on，不用 in");
        Add("compared", @"(?<=^|[.!?]\s)Compare(?=\s+(?:with|to)\s+(?:[^.!?;\n]|\bal\.){3,80},\s*(?:our|the|this|these|it|we|they|my|his|her)\b)", _ => "Compared", "“与……相比”用 Compared with");
        Add("principal", @"\bprinciple(?=\s+of\s+(?:our|the|my|a|his|her|their|this)\s+(?:\w+\s+){0,2}(?:school|college|academy|kindergarten)\b)|(?<=\b(?:school|vice|assistant)\s+)principle\b", _ => "principal", "“校长”是 principal，principle 是“原则”");
        Add("or-else", @"(?<=(?:^|[.!?]\s)(?:hurry(?: up)?|be quick|be careful|study hard\w*|work hard\w*|get up[^,.]{0,20}|leave now|put on[^,.]{0,25}|take[^,.]{0,25})\s*,\s*)and(?=\s+you(?:'ll|\s+will)\s+(?:miss|fail|lose|be late|get hurt|regret|fall|catch a cold|get wet|be sick)\b)", _ => "or", "“否则”用 or，and 表示“那么就会”");
        Add("the-life", @"(?<=^|[.!?]\s)The\s+life(?=\s+is\s+(?:full|short|too short|hard|beautiful|like|not|difficult|wonderful|about)\b)", _ => "Life", "泛指“人生、生活”时 life 前不加 the");
        Add("which-superlative", @"(?<=\bwhich\s+(?:\w+\s+){1,3}(?:is|are|was|were)\s+)the\s+more(?=\s+\w+\s+(?:in\s+(?:the\s+)?(?:world|\w+)|of\s+all)\b)", _ => "the most", "三者以上比较用最高级");
        Add("be-agree", @"\b(?:am|is|are|was|were)\s+(?<v>agree|disagree)\b", m => m.Groups["v"].Value, "agree 本身是动词，前面不加 be 动词");
        Add("there-have", @"\bthere\s+(?:have|has)(?=\s+(?<n>\w+))(?!\s+(?:been|to|always|never|not|also|already)\b)", m => Keep(m, "there ") + (m.Groups["n"].Value.ToLowerInvariant() is "a" or "an" or "no" or "one" ? "is" : "are"), "表示\"有\"用 there is / there are");
        Add("opinion-think", @"\bin my opinion,?\s+I (?:think|believe|feel)(?: that)?\s+", _ => "in my opinion, ", "in my opinion 和 I think 意思重复，保留一个");
        Add("reason-because", @"\b(?<a>reason(?:s)?\b[^.!?,;\n]{0,60}?\b(?:is|was))\s+because\b", m => m.Groups["a"].Value + " that", "the reason is 后面用 that，不用 because");
        Add("double-comparative", @"\bmore\s+(?<w>\w+er)\b", m => IsDegree(m, 'r') ? m.Groups["w"].Value : null, "比较级已含\"更\"，不再加 more");
        Add("double-superlative", @"\bmost\s+(?<w>\w+est)\b", m => IsDegree(m, 't') ? m.Groups["w"].Value : null, "最高级已含\"最\"，不再加 most");
        Add("explain-me", @"\b(?<v>explain|explained|explains|describe|described|suggest|suggested)\s+(?<p>me|him|us|them)\s+(?=the|a|an|this|that|how|why|what|it|my|your|his|her|our|their)\b(?!that\b)", m => $"{m.Groups["v"].Value} to {m.Groups["p"].Value} ", "这个动词后接人要加 to：explain to sb.");
        Add("good-in", @"\b(?<a>good|bad|great|excellent|terrible)\s+in\s+(?=math|maths|english|chinese|physics|chemistry|history|science|sports|cooking|playing|singing|writing|speaking|drawing|swimming|programming)", m => m.Groups["a"].Value + " at ", "擅长某事用 be good at");
        Add("article-vowel", @"(?<![\w.'’-])a(?=\s+(?!eu|one\b|once\b|ewe|oui)[aeio][a-z]{2,})", m => Before(m, 1) is "(" or "\"" || Before(m, 8).EndsWith("type ", StringComparison.OrdinalIgnoreCase) ? null : m.Value == "A" ? "An" : "an", "元音开头的读音前用 an");
        Add("article-math", @"(?<![\w.'’-])a(?=\s+\$[aefhilmnorsxFHLMNRSX](?![A-Za-z]))", m => m.Value == "A" ? "An" : "an", "字母读音以元音开头（如 n 读 en），用 an");
        Add("compare-with", @"\b(?:(?<=(?:\d(?:\.\d+)?\s?(?:\\?%|percent)|times|higher|lower|better|worse|faster|slower|larger|smaller|fewer|less|more|improvement|reduction|increase|decrease)\s+))compare(?=\s+(?:with|to)\b)", _ => "compared", "和……相比：用过去分词 compared with");
        Add("each-of", @"\b(?<a>(?:each|one|neither|either) of (?:the|these|those|our|my|their)\s+(?:[a-z]+\s+){1,3}?)are(?=\s+[a-z]+(?:ed|ly|en|wn)\b)", m => m.Groups["a"].Value.Contains(" that ") || m.Groups["a"].Value.Contains(" who ") || m.Groups["a"].Value.Contains(" which ") ? null : m.Groups["a"].Value + "is", "each / one of … 的主语是单数，用 is");
        Add("each-plural", @"\beach\s+(?<n>[a-z]{4,}s)(?=\s+(?:is|are|was|were|has|have|in|of|from|with|and)\b|[.,;])", m => _book.Find(m.Groups["n"].Value) is { Lemma.Length: > 0 } p && _book.Find(p.Lemma) is { } one && one.Is('n') && one.Forms.GetValueOrDefault('s') == p.Word ? m.Value[..^m.Groups["n"].Length] + one.Word : null, "each 后面用名词单数");
        Add("there-math", @"\bthere\s+(?<b>is|was)(?=\s+\$[a-zA-Z]\$\s+[a-z]+(?<!s)s\b)", m => Keep(m, "there ") + (m.Groups["b"].Value == "is" ? "are" : "were"), "后面是复数名词，用 there are");
        Add("number-noun", @"(?<=\b(?:the|of|on|in|for|with|use|used|using|uses|have|has|had|from|and|by|these|those|about|over|only|contains?|collected)\s+(?:[2-9]|[1-9]\d)\s+)(?<n>[a-z]{4,})(?=\s+(?:and|in|of|from|with|were|are|have|to)\b|[.,;](?:\s|$)|$)", m => m.Groups["n"].Value is not ("percent" or "million" or "billion" or "thousand" or "hundred" or "dozen" or "people" or "data" or "times" or "more" or "less" or "male" or "female") && _book.Find(m.Groups["n"].Value) is { Lemma.Length: 0 } w && (w.Is('n') || w.Word is "dataset") && !w.Is('j') && w.Rank is 0 or > 0 && w.Forms.GetValueOrDefault('s', w.Word + "s") is { } s && s != w.Word ? s : null, "数量大于 1，名词用复数", false);
        Add("i-and-my", @"(?<=(?:^|[.!?,]\s+|\b(?:and|so|then|because|when|weekend|yesterday|today)\s+))I and (?<f>my [a-z]+(?: [A-Z][a-z]+){0,2})(?=\s+(?!and\b)[a-z])", m => (m.Index == 0 || Before(m, 3).TrimEnd() is { Length: > 0 } b && ".!?".Contains(b[^1]) ? "My" + m.Groups["f"].Value[2..] : m.Groups["f"].Value) + " and I", "英语里把自己放在后面：my friend and I", false);
        Add("he-very-love", @"\b(?<s>he|she|it|I|we|they|you)\s+(?:is|am|are|was|were)?\s*very\s+(?<v>love|like|miss|hate|enjoy)\s+(?<o>me|you|him|her|it|us|them|my [a-z]+|this [a-z]+)\b", m => m.Groups["s"].Value + " really " + m.Groups["v"].Value + (m.Groups["s"].Value.ToLowerInvariant() is "he" or "she" or "it" ? "s " : " ") + m.Groups["o"].Value, "very 不能直接修饰动词，用 really + 动词");
        Add("however-splice", @"(?<=[a-z\d)%]),\s+however,?\s+(?=(?:the|this|these|that|those|it|they|we|he|she|I|there|treatment|its|his|her|our|their|my|some|many|most)\s+(?:[\w-]+\s+){0,4}?(?:is|are|was|were|has|have|had|do|does|did|can|could|will|would|may|might|must|should|ignores?|fails?|shows?|seems?|remains?|needs?)\b)", m => m.Index > 60 && _text.LastIndexOfAny(['.', '!', '?', ';', '\n'], m.Index - 1) is var from && Regex.IsMatch(_text[(from + 1)..m.Index], @"^\s*(?:if|when|although|while|because|since|as|after|before|in|on|for|with)\b", RegexOptions.IgnoreCase) ? null : Regex.IsMatch(m.Value, @",$|however,") && Before(m, 40).Contains(';') ? null : "; however, ", "however 不能只用逗号连接两个句子，前面用分号或句号", false);
        Add("have-not-done", @"\b(?<h>(?:have|has|had)(?:n['’]t)?(?:\s+(?:not|never|already|just|also|recently|still|yet))*)\s+(?<v>[a-z]{3,})\b", m => Regex.IsMatch(m.Groups["h"].Value, @"\s|n['’]t$") && m.Groups["v"].Value is not ("time" or "money" or "need" or "cause" or "reason" or "interest" or "hope" or "room" or "plan" or "work" or "much" or "many" or "one" or "any" or "access" or "enough" or "control" or "evidence" or "better") && _book.Find(m.Groups["v"].Value) is { Lemma.Length: 0 } b && b.Is('v') && !b.Is('j') && b.Forms.GetValueOrDefault('d', b.Forms.GetValueOrDefault('p', "")) is { Length: > 0 } done && done != b.Word ? m.Groups["h"].Value + " " + done : null, "have / has 后面用过去分词", false);
        Add("still-waiting", @"(?<=^|[.!?;,]\s+|\b(?:and|but|because|so)\s+)(?<s>I|We|we|You|you|They|they|He|he|She|she)\s+(?<a>still|also|now|currently|just|really)\s+(?<v>[a-z]{2,}ing)\b(?=\s+(?:for|on|to|the|a|an|my|your|our|at|in|with|about)\b)", m => m.Groups["s"].Value + (m.Groups["s"].Value switch { "I" => " am ", "He" or "he" or "She" or "she" => " is ", _ => " are " }) + m.Groups["a"].Value + " " + m.Groups["v"].Value, "正在做某事：be + 动词 -ing，不能漏掉 be", false);
        Add("the-rest-number", @"\b(?<t>[Tt]he) rest (?=\d+\s+[a-z]+s\b)", m => m.Groups["t"].Value + " remaining ", "数字前用 remaining；the rest 后面接 of");
        Add("wish-reply", @"\b(?<w>[Ww]ish)\s+you\s+(?:to\s+|can\s+|could\s+|will\s+|would\s+)?(?<v>reply|answer|give|send|consider|contact|tell|help|inform|check|write|call|come|accept|provide)\b(?:\s+(?<m>me)\b(?=\s+(?:as|soon|back|by|before|today|tomorrow|quickly|early)|[.!,]))?", m => (m.Groups["w"].Value == "Wish" && !Regex.IsMatch(Before(m, 4), @"\bI\s+$") ? "I hope" : m.Groups["w"].Value == "Wish" ? "Hope" : "hope") + " you can " + m.Groups["v"].Value + (!m.Groups["m"].Success ? "" : m.Groups["v"].Value is "reply" or "write" ? " to me" : " me"), "希望对方做某事用 hope；wish 后面接祝愿或不太可能的事", false);
        Add("led", @"(?<=(?:^|\n)[ \t]*(?:[-–•*][ \t]*)?)Lead (?=(?:a|an|the|\d+)\b[^\n]*(?:\bin (?:19|20)\d\d\b|\blast (?:year|summer|semester|term)\b|\band (?:won|built|wrote|made|[a-z]{3,}ed)\b))", _ => "Led ", "lead 的过去式是 led", false);
        Add("skills", @"(?<!\b(?:a|an|one|the|this|that|each|every|any|another|my best|key|only)\s+(?:\w+\s+)?)\b(?<n>communication|teamwork|language|computer|programming|problem-solving|leadership|writing|presentation|organi[sz]ational|interpersonal) skill\b(?=\s*(?:[.,;\n]|$|and\b|in\b))", m => m.Groups["n"].Value + " skills", "泛指能力时用复数 skills");
        Add("comply-with", @"\b(?<v>compl(?:y|ies|ied|ying)) to\b", m => m.Groups["v"].Value + " with", "comply 固定搭配 with", false);
        Add("control-check", @"\b(?<v>[Cc]ontrol)(?= (?:the|our|your|this|these|all|attached)\s+(?:\w+ )?(?:invoices?|documents?|lists?|attachments?|contracts?|figures|numbers|details|drafts?|files?|quotations?)\b)", m => m.Groups["v"].Value == "Control" ? "Check" : "check", "“核对”用 check；control 是“控制”", false);
        Add("actual-current", @"\b(?<v>[Aa]ctual)(?= (?:price list|catalogu?e|version|address|phone number|offer|brochure|contact details)\b)", m => m.Groups["v"].Value == "Actual" ? "Current" : "current", "“现行的”用 current；actual 是“实际的”", false);
        Add("batch-was", @"\b(?:[Tt]he|[Tt]his|[Aa]) (?:batch|shipment|consignment|list|quality|price|cost|delivery) of [^,.;!?\n]{2,60}?\b(?:that|which) (?:we|you|they|I) \w+(?:ed|t|nt) [^,.;!?\n]{2,60}?\s(?<v>were|are|have)\b(?! (?:we|you|they|I)\b)", m => m.Value[..^m.Groups["v"].Length] + m.Groups["v"].Value switch { "were" => "was", "are" => "is", _ => "has" }, "主语是前面的单数名词（batch、list 等），动词用单数", false);
        Add("dangling", @"(?<=(?:^|[.!?\n])\s*(?:After|When|While|On|Upon) (?:reviewing|checking|reading|inspecting|examining|testing|analy[sz]ing|opening|comparing) [^,.;!?\n]{3,70}, )(?=(?:the|a|an|some|several|two|three) (?:\w+ )?(?:defects?|problems?|errors?|mistakes?|faults?|differences?|damage|scratch\w*|discrepanc\w+)\b)(?:(?<d>\w+ (?:\w+ )?\w+) (?:was|were) (?:found|discovered|noticed)\b|\w+)", m => "we found " + (m.Groups["d"].Success ? m.Groups["d"].Value : m.Value), "前半句的动作要有人来做：主句主语应是做这个动作的人", false);
        Add("as-a-customer", @"(?<=(?:^|[.!?\n])\s*)As (?<a>an?|our) (?<n>(?:[\w-]+ ){0,3}(?:customer|client|partner|supplier|member|distributor)), (?=(?:we|I) (?:would like to |are (?:happy|pleased) to |can |will |want to )?(?:offer|give|invite|send|grant|provide) you\b)", m => "As you are " + m.Groups["a"].Value + " " + m.Groups["n"].Value + ", ", "As a customer 说的是主句主语 we；这里要说明是“你”", false);
        Add("did-base", @"\b(?<h>didnt|dont|doesnt|didn['’]t)\s+(?<v>[a-z]{3,})\b", m => _book.BaseOf(m.Groups["v"].Value) is { Length: > 0 } root && root != m.Groups["v"].Value && _book.Past(root) == m.Groups["v"].Value && root is not ("find" or "found") && m.Groups["v"].Value is not ("found" or "saw" or "felt" or "left" or "lay" or "bore" or "wound" or "ground") ? (m.Groups["h"].Value switch { "didnt" => "didn't", "dont" => "didn't", "doesnt" => "didn't", var h => h }) + " " + root : null, "did / didn't 后面用动词原形", false);
        Add("arrive-to", @"\b(?<v>arrive[sd]?|arriving) to (?=(?:the|my|our|your|this) (?<n>[a-z]+))", m => m.Groups["v"].Value + (Regex.IsMatch(_text[(m.Index + m.Length)..], @"^\w+ (?:city|country|town|capital)\b") ? " in " : " at "), "到达用 arrive at（地点）或 arrive in（城市、国家）", false);
        Add("been-last", @"\b(?<s>[Ii]|we|they|you|We|They|You|he|she|He|She) (?:have|has) been (?=[^.!?,;\n]{0,40}\b(?:last (?:year|month|week|summer|winter|spring|autumn|night)|yesterday)\b)", m => m.Groups["s"].Value + (m.Groups["s"].Value.ToLowerInvariant() is "we" or "they" or "you" ? " were " : " was "), "有明确的过去时间（last summer）用一般过去时", false);
        // "She have went": with a past time "went", otherwise "has gone".
        Add("have-went", @"(?<=(?:^|[.!?,;:\n]\s*|\b(?:and|but|because|when|if|so|since|although|think|know|said|hope)\s+)(?:I|[Ww]e|[Yy]ou|[Tt]hey|[Hh]e|[Ss]he|[Ii]t|(?:[Tt]he|[Mm]y|[Oo]ur|[Hh]is|[Hh]er|[Tt]heir|[Yy]our|[Tt]his|[Tt]hese|[Tt]hose)\s+\w+)\s+)(?:have|has)\s+(?<v>" + string.Join("|", Participles.Keys) + @")\b(?=[^.!?;\n]{0,60}\b(?:yesterday|ago|last (?:night|week|weekend|month|year|summer|winter|spring|autumn)|in (?:19|20)\d\d)\b)(?![^.!?;\n]{0,60}\bsince\b)", m => m.Groups["v"].Value, "有明确的过去时间，用一般过去式，不加 have / has");
        Add("have-went", @"(?<=(?:^|[.!?,;:\n]\s*|\b(?:and|but|because|when|if|so|since|although|think|know|said|hope)\s+)(?:I|[Ww]e|[Yy]ou|[Tt]hey|[Hh]e|[Ss]he|[Ii]t|(?:[Tt]he|[Mm]y|[Oo]ur|[Hh]is|[Hh]er|[Tt]heir|[Yy]our|[Tt]his|[Tt]hese|[Tt]hose)\s+\w+)(?:\s+(?:have|has|had)|['’]ve)\s+(?:(?:already|never|just|ever|not|always)\s+)?)(?<v>" + string.Join("|", Participles.Keys) + @")\b", m => Participles[m.Value], "have / has / had 后面用过去分词");
        Add("forgot", @"(?<=\b(?:I|i|we|they|you) )forget\b(?=[^.!?,;\n]{0,50}\b(?:yesterday|last (?:week|month|year|night)|this morning)\b)", _ => "forgot", "有过去时间，用过去式", false);
        Add("written-apart", @"\b(?:alot|aswell|infact|incase|atleast|eachother|inspite|noone)\b", m => m.Value.ToLowerInvariant() switch { "alot" => "a lot", "aswell" => "as well", "infact" => "in fact", "incase" => "in case", "atleast" => "at least", "eachother" => "each other", "inspite" => "in spite", _ => "no one" }, "这是两个词，要分开写");
        Add("costed", @"\bcosted\b(?=\s+(?:me|you|him|her|us|them|a|an|about|too|more|less|only|over|\$|£|€|\d))", _ => "cost", "不规则动词：cost 的过去式还是 cost");
        Add("two-word-verb", @"(?<=\b(?:will|would|can|could|should|must|may|might|to|please|don't|didn't|cannot|can't)\s+)(?<v>rollback|login|logout|signup|setup|backup|shutdown|checkout|followup|lookup|cleanup|startup|breakdown|workout)(?=\s+(?:the|a|an|my|your|our|this|these|all|to|with|on|and)\b)", m => Regex.Replace(m.Value, "(back|in|out|up|down)$", " $1"), "作动词时分开写；连写的是名词");
        Add("tell-to", @"\b(?<v>tell|told|tells|telling) to(?=\s+(?:all|everyone|everybody|him|her|me|us|them|you|my|your|our|his|their)\b)", m => m.Groups["v"].Value, "tell 后面直接接人，不加 to");
        Add("borrow-me", @"\bborrow(?=\s+(?:me|him|her|us|them)\b)", _ => "lend", "borrow 是“借入”，“借给某人”用 lend");
        Add("he-dont", @"(?<=\b(?:he|she|it)\s+(?:just\s+|really\s+|still\s+)?)(?<v>dont)\b", _ => "doesn't", "主语是 he / she / it，用 doesn't");
        Add("noun-dont", @"(?<=(?:^|[.!?,;\n]\s*|\b(?:and|but|because|so|that|if|when)\s+)(?:(?:[Mm]y|[Yy]our|[Hh]is|[Hh]er|[Oo]ur|[Tt]heir|[Tt]he|[Tt]his|[Tt]hat|[Aa]n?)\s+(?<n>[a-z]+)|(?:Mr|Ms|Mrs|Dr)\.?\s+[A-Z][a-z]+)\s+)(?:dont|don['’]t)\b", m => Regex.Match(_text[..m.Index], @"([A-Za-z]+)\s+$").Groups[1].Value is var n && (char.IsUpper(n[0]) || n is not ("people" or "police" or "staff" or "team" or "family" or "children" or "men" or "women" or "data" or "government" or "couple") && _book.Find(n) is { Lemma.Length: 0 } && !PluralNoun(n) && n[^1] != 's') ? "doesn't" : null, "主语是第三人称单数，用 doesn't", false);
        Add("until-by", @"(?<=\b(?:finish|complete|submit|send|deliver|build|pay|return|reply|hand in)\b(?: [\w'-]+){1,5} )until(?= (?:(?:next |this )?(?:Mon|Tues|Wednes|Thurs|Fri|Satur|Sun)day|tomorrow|the end of|\d{1,2} [A-Z]))", _ => "by", "“在……之前完成”用 by；until 表示一直持续到", false);
        Add("am-very-like", @"\b(?:am|is|are|'m|'s|'re)\s+(?:very|really|so)\s+(?<v>(?<!very )like|(?<!very )love|want|enjoy|hope|agree|miss|need)(?=\s+(?:to\b|the\b|this\b|that\b|your\b|my\b|his\b|her\b|it\b|you\b|u\b|him\b|them\b))", m => "really " + m.Groups["v"].Value, "动词前不用 be very，用 really + 动词");
        Add("many-uncountable", @"\b(?<m>[Mm])any\s+(?<n>homework|information|advice|equipment|luggage|baggage|furniture|knowledge|progress|feedback|evidence|traffic|news|software)s?\b", m => m.Groups["m"].Value + "uch " + m.Groups["n"].Value, "不可数名词用 much（或 a lot of），不加 -s");
        Add("familiar-to", @"(?<=(?:^|\n)\s*(?:[-–•*]\s*)?|\b(?:I am|I'm|am|we are)\s+(?:very |quite |also |more )?)(?<f>[Ff]amiliar) to(?=\s+[A-Za-z])", m => m.Groups["f"].Value + " with", "人熟悉某物用 familiar with；familiar to 是“为某人所熟悉”");
        Add("many-experience", @"\b(?:many|much|several|a lot of)\s+experiences\s+(?=(?:in|with|of)\s+(?!my\b))", _ => "a lot of experience ", "“经验”不可数，不加 -s；experiences 是“经历”");
        Add("since-duration", @"\bsince(?=\s+(?:a|one|two|three|four|five|six|seven|eight|nine|ten|\d{1,2}|several|many|half a)\s+(?:years?|months?|weeks?|days?|hours?)\b(?!\s+(?:ago|before|old)))", _ => "for", "一段时间用 for（for one year）；since 后面接起点（since 2025）");
        Add("last-perfect", @"(?<=\b(?:last\s+(?:summer|winter|spring|autumn|year|month|week|semester|term)|yesterday)\s*,\s*)(?<s>I|we|you|they|he|she)\s+(?:have|has)\s+(?<v>\w+)(?!\s+(?:been|since))\b", PerfectAgo, "有 last summer 等明确过去时间，用一般过去时");
        Add("have-discuss", @"(?<=\b(?:have|has|had)\s+(?:already\s+|just\s+|not\s+)?)(?<v>discuss|mention|emphasize)\b(?:\s+about(?=\s))?", m => _book.Past(m.Groups["v"].Value), "have 后用过去分词；discuss 等后面直接接内容，不加 about");
        Add("committed-to", @"\b(?<a>(?:is|are|am|was|were|be|been|remain|remains|'re|'m|'s)\s+(?:fully\s+|firmly\s+)?(?:committed|dedicated|devoted)\s+to)\s+(?<v>[a-z]{3,})\b(?=\s+(?:the|a|an|our|your|their|its|this|these|all|high|good|you|on|in|by))", m => _book.Find(m.Groups["v"].Value) is { } e && e.Is('v') && !e.Is('n') && _book.BaseOf(m.Groups["v"].Value) == m.Groups["v"].Value.ToLowerInvariant() ? m.Groups["a"].Value + " " + _book.Ing(m.Groups["v"].Value) : null, "committed to 的 to 是介词，后面用动词 -ing");
        Add("discuss-about", @"(?<!\b(?:have|has|had)\s+)\b(?<v>discuss|discussed|discusses|discussing|mention|mentioned|emphasize|emphasized)\s+about\s+", m => m.Groups["v"].Value + " ", "discuss 等是及物动词，后面直接接内容，不加 about");
        Add("contact-with", @"\b(?<!\b(?:in|into|the|a|no|any|of|have|lost|eye|close|direct|physical|personal|regular|frequent) )(?<v>contact|contacted|contacting)\s+with\s+(?=me|us|him|her|them|you|our|the|my)\b", m => m.Groups["v"].Value + " ", "contact 作动词时直接接人，不加 with");
        Add("married-with", @"\bmarried\s+with\s+(?=a|an|the|my|his|her|him|me|[A-Z])(?!\w+ (?:kids|children))", _ => "married to ", "与某人结婚用 be married to");
        Add("responsible-of", @"\bresponsible\s+(?:of|to)\s+(?=the\s+(?:budget|project|design|work|team)|\w+ing\b)|\bresponsible\s+of\s+", _ => "responsible for ", "对某事负责用 be responsible for");
        Add("depend-of", @"\b(?<v>depend|depends|depended|depending)\s+(?:of|to|in)\s+", m => m.Groups["v"].Value + " on ", "取决于用 depend on");
        Add("interested-on", @"\binterested\s+(?:on|at|about|with)\s+", _ => "interested in ", "对……感兴趣用 be interested in");
        Add("attention-on", @"\b(?<a>(?:pay|pays|paid|paying)\s+(?:\w+\s+)?attention)\s+(?:on|at|in)\s+", m => m.Groups["a"].Value + " to ", "注意用 pay attention to");
        Add("different-with", @"\bdifferent\s+(?:with|as)\s+", _ => "different from ", "与……不同用 different from");
        Add("in-day", @"\bin\s+(?<d>" + Days + @")\b", m => "on " + m.Groups["d"].Value, "具体某一天前用 on");
        Add("on-month", @"(?<!\b(?:move|moves|moved|moving|based|focus|focused|focuses|go|went|carry|carried|book|books|article|report|data)\s)\bon\s+(?<d>(?:" + Months + @")(?!\s+\d)|(?:19|20)\d\d(?![-/\d]))\b", m => "in " + m.Groups["d"].Value, "年份、月份前用 in");
        Add("at-day-part", @"\b(?:at|on)\s+the\s+(?<d>morning|afternoon|evening)\b(?!\s+of)", m => "in the " + m.Groups["d"].Value, "上午、下午、晚上用 in the ...");
        Add("your-welcome", @"\byour\s+(?=welcome\b(?!\s+(?:email|message|letter|gift|page|party|speech|package|kit)))", _ => "you're ", "这里是 you are 的缩写 you're");
        Add("loose-lose", @"\b(?<!\b(?:the|a|is|are|was|were|too|so|very|some|on|come|cut|let) )loose\s+(?=my|your|his|her|our|their|the|it|weight|money|time|control)\b", _ => "lose ", "lose 是动词\"丢失\"，loose 是形容词\"松的\"");
        Add("advice-verb", @"\b(?<a>please|will|would|can|could|should|to|kindly)\s+advice\s+(?=me|us|him|her|them|you|on|if|whether|the|how)\b", m => m.Groups["a"].Value + " advise ", "动词\"建议\"是 advise，advice 是名词");
        Add("very-like", @"\b(?<s>I|we|they|you)\s+very\s+(?<v>like|love|enjoy|want|appreciate|hope|miss|hate)\b", m => $"{m.Groups["s"].Value} really {m.Groups["v"].Value}", "very 不能直接修饰动词，用 really");
        Add("to-too", @"\b(?<b>is|are|am|was|were|I'm|he's|she's|it's|be|been)\s+to\s+(?<a>tired|late|busy|expensive|difficult|small|big|young|old|heavy|slow|fast|hot|cold|long|short|sick|shy|afraid|weak)\b(?!\s+(?:down|up|age)\b)", m => $"{m.Groups["b"].Value} too {m.Groups["a"].Value}", "表示\"太……\"用 too");
        Add("weather-whether", @"\b(?<a>know|wonder|ask|asked|sure|decide|see|check|unsure)\s+weather\s+(?=I|he|she|it|we|you|they|the|this|that|or|to|there)\b", m => m.Groups["a"].Value + " whether ", "表示\"是否\"用 whether，weather 是天气");
        Add("apostrophe", @"\b(?<a>do|does|did|is|are|was|were|has|have|had|could|would|should|ca|wo)nt\b|\b(?<b>I)(?<c>m|ve)\b|\b(?<b>you|they)(?<c>re|ve)\b|\b(?<b>that|what|there|he|she)(?<c>s)\b(?=\s+(?:a|an|the|not|my|your|why|how|really|so|very|going|been)\b)",
            m => m.Groups["a"].Success ? m.Groups["a"].Value + "n't" : m.Groups["b"].Value + "'" + m.Groups["c"].Value, "缩写要加撇号");
        Add("except-accept", @"\b(?<s>I|we|they|you|to|please|will|would|can|cannot|can't|gladly|happily)\s+except\s+(?=(?:your|the|my|his|her|our|their|this|that|it|an?)\b)(?!the\s+(?:last|first|one)\b)", m => m.Groups["s"].Value + " accept ", "\"接受\"是 accept，except 是\"除了\"");
        Add("borrow-me", @"\bborrow\s+(?=(?:me|us|him|them)\s+(?:your|a|an|the|some|this|that|his|her|\d+)\b)", _ => "lend ", "借给别人用 lend，borrow 是向别人借");
        Add("enough-adj", @"\bnot\s+enough\s+(?<a>big|large|small|good|strong|old|young|long|fast|high|tall|warm|clear|close|brave|rich|smart|careful|clean|easy)\b(?=\s*(?:[.,;!?]|to\b|for\b|$))", m => $"not {m.Groups["a"].Value} enough", "enough 要放在形容词后面");
        Add("in-date", @"\bin\s+(?=(?:\d{1,2}(?:st|nd|rd|th)?\s+(?:" + Months + @")|(?:" + Months + @")\s+\d{1,2}(?:st|nd|rd|th)?)\b(?!\s*[-–]))", _ => "on ", "具体日期前用 on");
        Add("do-singular", @"(?<=^|[.!?]\s|\b(?:what|when|where|why|how)\s)do\s+(?<n>(?:my|your|his|her|our|their)\s+(?:sister|brother|mother|father|mom|dad|wife|husband|friend|teacher|boss|son|daughter|roommate|classmate|company|school|team|dog|cat)|he|she|it)\s+(?!who\b)", m => Keep(m, "does ") + m.Groups["n"].Value + " ", "主语是第三人称单数，用 does");
        Add("could-of", @"\b(?<a>could|should|would|must|might)\s+of\b(?!\s+course)", m => m.Groups["a"].Value + " have", "应为 have，读音像 of 但不能写成 of");
        Add("however-comma", @"(?<=^|[.!?;]\s)(?<h>However|Therefore|Moreover|Furthermore|In addition|For example|As a result|In conclusion|On the other hand|Nevertheless|Finally)\s+(?=(?:the|it|he|she|we|they|I|this|these|those|there|you|my|our|his|her|their)\b)", m => m.Groups["h"].Value + ", ", "句首的连接词后面要加逗号", ignoreCase: false);
        Add("adverb", @"\b(?<v>drives?|drove|speaks?|spoke|works?|worked|listens?|listened|runs?|ran|writes?|wrote|sings?|sang|reads?|plays?|played)\s+(?<x>(?:English|Chinese|very|so|really|too)\s+)*(?<a>careful|quick|slow|good|bad|clear|quiet|beautiful|polite|fluent|happy|serious)(?=\s*(?:[.,;!?]|$|and\b|when\b|because\b|every\b|now\b))",
            m => Regex.Replace(m.Value, m.Groups["a"].Value + "$", m.Groups["a"].Value switch { "good" => "well", "happy" => "happily", var a => a + "ly" }), "修饰动词要用副词");
        Add("modal-form", @"\b(?<m>" + Modal + @"|to)\s+(?<x>not\s+|also\s+|always\s+|never\s+)?(?<v>[a-z]+)\b", ModalForm, "情态动词、助动词和 to 后面用动词原形");
        Add("modal-to", @"\b(?<m>can|could|should|must|may|might)\s+to\s+(?=[a-z]+)", m => m.Groups["m"].Value + " ", "情态动词后直接接动词原形，不加 to");
        Add("gerund", @"\b(?<a>look(?:ing|s|ed)?\s+forward\s+to|(?:enjoy|avoid|finish|mind|suggest|consider|practice|keep)(?:s|ed|es|ing)?\s+to|(?:\b(?:I|we|you|he|she|they|people|everyone)\s+(?:am|is|are|was|were)|\b(?:get|gets|got|getting))\s+used\s+to|(?:interested|succeed|succeeded)\s+in|good\s+at|(?:thanks?|thank\s+you)\s+(?:very much\s+)?for|instead\s+of|without)\s+(?<v>[a-z]+)\b", Gerund, "这里后面接动名词 (-ing)");
        Add("he-verb", @"(?<=^|[.!?;,]\s|\b(?:and|but|because|that|if|when|so|think|thinks|says|said|know|although|while)\s)(?<s>" + Pron3 + @")\s+(?<x>(?:also|always|often|never|usually|sometimes|really|only|still|just)\s+)?(?<v>don't|[a-z]+)\b(?!')", ThirdPerson, "主语是第三人称单数，动词要加 -s / -es");
        Add("everyone-have", @"\b(?<s>everyone|everybody|someone|somebody|nobody|no one|everything|something|nothing|each of (?:the|my|our|your|these|those) \w+|one of (?:the|my|our|your|his|her|their|these|those) (?:\w+ )?\w+s)\s+(?<v>have|are|were|do|don't)\b(?!\s+\w+ing\s+\w+\s+(?:is|has)\b)",
            m => Regex.IsMatch(Before(m, 12), @"\b(?:do|does|did|let|make|made|if|can|will|would|should|may)\s+$", RegexOptions.IgnoreCase) ? null : $"{m.Groups["s"].Value} {m.Groups["v"].Value.ToLowerInvariant() switch { "have" => "has", "are" => "is", "were" => "was", "do" => "does", _ => "doesn't" }}", "everyone / each / one of ... 作主语时动词用单数");
        Add("there-is-many", @"\bthere\s+(?<b>is|was)\s+(?=(?:many|several|two|three|four|five|six|seven|eight|nine|ten|some \w+s|a lot of \w+s|lots of \w+s|a few)\b)", m => Keep(m, "there ") + (m.Groups["b"].Value == "is" ? "are " : "were "), "后面是复数名词，用 there are");
        Add("plural-noun", @"\b(?<q>" + Counts + @"|one of (?:the|my|our|your|his|her|their|these|those)(?: most \w+)?)\s+(?<n>[a-z]+)(?=\s*(?:[.,;!?]|$)|\s+(?:is|are|was|were|have|has|in|on|at|for|to|of|from|with|and|who|that|which|about|yesterday|today|can|will)\b)", PluralNoun, "这里要用名词复数");
        Add("uncountable", @"\b(?<n>informations|advices|furnitures|homeworks|equipments|luggages|baggages|knowledges|softwares|hardwares|evidences|feedbacks|sceneries|machineries|researches(?=\s+(?:show|have|on|about)))\b", m => m.Value.ToLowerInvariant() is "sceneries" ? "scenery" : m.Value.ToLowerInvariant() is "machineries" ? "machinery" : m.Value.ToLowerInvariant() is "researches" ? "research" : m.Value[..^1], "这个词不可数，没有复数形式");
        Add("a-uncountable", @"\b(?:a|an)\s+(?<x>(?:good|bad|nice|great|useful|new|important|beautiful|terrible|big)\s+)?(?<n>weather|information|advice|furniture|homework|equipment|luggage|traffic|progress|feedback|evidence)\b(?!\s+\w*(?:forecast|system|station|session|report|desk|app|form|center|centre|jam|light|bar|assignment|store|loop|meeting|update|channel|vane))", m => m.Groups["x"].Value + m.Groups["n"].Value, "这个名词不可数，前面不加 a / an");
        Add("childs", @"\bchilds\b", _ => "children", "child 的复数是 children");
        Add("perfect-ago", @"\b(?<s>I|we|you|they|he|she|it)\s+(?:have|has)\s+(?<v>\w+)(?=[^.!?,;\n]{0,50}\b(?:yesterday|ago|last\s+(?:week|month|year|night)|in\s+(?:19|20)\d\d)\b)(?![^.!?,;\n]{0,50}\bsince\b)", PerfectAgo, "有 yesterday / ago 等明确过去时间，用一般过去时");
        Add("present-yesterday", @"\b(?<s>I|we|you|they)\s+(?<v>go|come|see|meet|buy|visit|eat|finish|receive|send|call|have|take|watch|play|study|work|talk|write|get|make)\b(?=[^.!?,;\n]{0,50}\b(?:yesterday|last\s+(?:week|month|year|night)|\w+\s+(?:days|weeks|months|years)\s+ago)\b)", m => Regex.IsMatch(Before(m, 14), @"\b(?:did|do|didn't|can|could|if|to|when|let|help)\s+$", RegexOptions.IgnoreCase) ? null : $"{m.Groups["s"].Value} {_book.Past(m.Groups["v"].Value.ToLowerInvariant())}", "有明确的过去时间，动词用过去式");
        Add("where-is", @"\b(?<a>(?:tell|show|ask|asked|told|know|wonder|remember|understand)(?:\s+(?:me|us|him|her|them))?\s+(?:where|what|who|when|how))\s+(?<b>is|are|was|were)\s+(?<n>(?:the|my|your|his|her|our|their)\s+[a-z]+|it|he|she|they)(?=\s*(?:[.?!]|$))", m => $"{m.Groups["a"].Value} {m.Groups["n"].Value} {m.Groups["b"].Value}", "从句里用陈述语序：主语在前，动词在后");
        Add("question-mark", @"(?<=^|[.!?]\s+)(?<q>(?:What|When|Where|Who|Why|How|Which|What time|How much|How many \w+|How long|How often)\s+(?:is|are|was|were|do|does|did|can|could|should|would|will|have|has)\b[^.!?\n,]{2,80}|(?:Could|Can|Would|Will|Do|Does|Did|Are|Is|Have|Has)\s+(?:you|he|she|they|we|it|this|that|there|your)\b[^.!?\n]{2,90})\.(?=\s|$)", m => m.Groups["q"].Value + "?", "疑问句末尾用问号", ignoreCase: false);
        Add("fullwidth", @"(?<=[A-Za-z0-9)""'])\s*(?<p>[，。；：？！])\s*(?=[A-Za-z""'(]|$|\n)", m => m.Groups["p"].Value switch { "，" => ",", "。" => ".", "；" => ";", "：" => ":", "？" => "?", _ => "!" } + (m.Index + m.Length < _text.Length && _text[m.Index + m.Length] != '\n' ? " " : ""), "英文里用半角标点");
        Add("space-before-comma", @"(?<=[a-z])\s+(?<p>[,;])\s*(?=[a-z])", m => m.Groups["p"].Value + " ", "逗号前不空格，逗号后空一格");
        Add("lower-i", @"(?<=^|\s)i(?=\s|'|’)", _ => "I", "\"我\"永远大写为 I", ignoreCase: false);
    }

    [ThreadStatic] private static string _text = "";
    private static string Before(Match m, int n) => _text.Substring(Math.Max(0, m.Index - n), m.Index - Math.Max(0, m.Index - n));
    private static string Keep(Match m, string lower) => char.IsUpper(m.Value[0]) ? char.ToUpperInvariant(lower[0]) + lower[1..] : lower;
    private void Add(string id, string pattern, Func<Match, string?> fix, string why, bool ignoreCase = true) =>
        _rules.Add(new Rule(id, new Regex(pattern, (ignoreCase ? RegexOptions.IgnoreCase : 0) | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200)), fix, why));

    public List<Issue> Check(string text)
    {
        var found = new List<Issue>();
        foreach (var rule in _rules)
        {
            _text = text;
            try
            {
                foreach (Match m in rule.Pattern.Matches(text))
                {
                    if (rule.Fix(m) is not { } fix) continue;
                    if (rule.Id != "i-and-my" && m.Length > 0 && char.IsUpper(m.Value[0]) && fix.Length > 0 && char.IsLower(fix[0])) fix = char.ToUpperInvariant(fix[0]) + fix[1..];
                    if (fix == m.Value) continue;
                    var issue = Trim(m.Index, m.Value, fix);
                    found.Add(new Issue(issue.Start, issue.Old.Length, IssueKind.Grammar, rule.Id, issue.Old, [new Fix(issue.New, _book.Gloss(issue.New, Edits.IsVerbRule(rule.Id) || rule.Id is "costed" or "have-discuss" or "last-perfect" or "perfect-ago" or "present-yesterday"))], rule.Why, "rules"));
                }
            }
            catch (RegexMatchTimeoutException) { }
        }
        return found;
    }

    /// <summary>Keeps only the words that change, at word borders, so that the underline is as short as possible.</summary>
    internal static (int Start, string Old, string New) Trim(int start, string old, string fix)
    {
        var a = 0; while (a < old.Length && a < fix.Length && old[a] == fix[a]) a++;
        while (a > 0 && !(char.IsWhiteSpace(old[a - 1]) && a <= old.Length)) a--;
        var b = 0; while (b < old.Length - a && b < fix.Length - a && old[^(b + 1)] == fix[^(b + 1)]) b++;
        while (b > 0 && !char.IsWhiteSpace(old[^b])) b--;
        var o = old[a..^b]; var n = fix[a..^b];
        if (o.Length > 0 && !string.IsNullOrWhiteSpace(o)) { if (n.Length > 0 || b > 0) { var t = 0; while (t < o.Length && t < n.Length && char.IsWhiteSpace(o[^(t + 1)]) && o[^(t + 1)] == n[^(t + 1)]) t++; return (start + a, o[..^t], n[..^t]); } return (start + a, o, n); }
        // Pure insertion: mark the following word, "student" -> "a student".
        var rest = old[a..]; var word = Regex.Match(rest, @"^\s*\S+").Value;
        if (word.Length == 0) return (start, old, fix);
        return (start + a, word, fix[a..(fix.Length - (rest.Length - word.Length))]);
    }

    private bool IsDegree(Match m, char kind)
    {
        var w = m.Groups["w"].Value.ToLowerInvariant();
        return _book.Find(w) is { Lemma.Length: > 0 } e && _book.Find(e.Lemma)?.Forms.GetValueOrDefault(kind) == w && w is not ("latter" or "interest" or "other");
    }

    private bool IsVerb(string w) => _book.Find(w) is { } e && e.Is('v') && e.Lemma.Length == 0;

    private string? ModalForm(Match m)
    {
        string modal = m.Groups["m"].Value.ToLowerInvariant(), v = m.Groups["v"].Value; var low = v.ToLowerInvariant();
        if (low is "is" or "was" or "has" or "does" && modal == "to") return null;
        if (_book.Find(low) is not { Lemma.Length: > 0 } e || _book.Find(e.Lemma) is not { } b || !b.Is('v') || e.Lemma == low) return null;
        var third = b.Forms.GetValueOrDefault('3') == low; var past = b.Forms.GetValueOrDefault('p') == low; var ing = b.Forms.GetValueOrDefault('i') == low;
        if (modal == "to")
        {   // "to schools", "to left", "looking forward to seeing": only clear verb forms after verbs that take "to do"
            if (!past || low == b.Word || e.Is('n') || e.Is('a') || !Regex.IsMatch(Before(m, 16), @"\b(?:want|wants|wanted|need|needs|have|has|had|going|like|try|tried|decided|hope|plan)\s+$", RegexOptions.IgnoreCase)) return null;
        }
        else if (!(third || past && low != b.Word && low is not ("left" or "found") || ing && modal is not ("will" or "may") && !e.Is('n'))) return null;
        if (modal is "will" or "may" or "might" or "can" or "must" && m.Groups["m"].Value != modal && Before(m, 2).Trim().Length > 0) return null;  // names: Will, May
        if (low is "found" or "ground" or "wound" or "saw" && modal == "to") return null;
        return $"{m.Groups["m"].Value} {m.Groups["x"].Value}{e.Lemma}";
    }

    private string? Gerund(Match m)
    {
        var lead = m.Groups["a"].Value; var v = m.Groups["v"].Value.ToLowerInvariant(); var entry = _book.Find(v);
        var drop = Regex.IsMatch(lead, @"^(?:enjoy|avoid|finish|mind|suggest|consider|practice|keep)", RegexOptions.IgnoreCase);
        if (!IsVerb(v) || v is "be" && !lead.EndsWith("to", StringComparison.OrdinalIgnoreCase)) return null;
        var after = _text[(m.Index + m.Length)..];
        // "good at work", "without help", "thanks for help": a noun unless an object follows
        if (!drop && entry!.Is('n') && !Regex.IsMatch(after, @"^\s+(?:me|us|him|them|you|it|the|a|an|my|your|our|his|her|their|with you|from you|early|up|novels|books|this|that)\b", RegexOptions.IgnoreCase)) return null;
        if (!drop && (entry!.Is('a') || entry.Is('i') || entry.Is('p'))) { if (v is not ("clean" or "open" or "live")) return null; }
        if (Regex.IsMatch(lead, @"^keep\w*\s+to$", RegexOptions.IgnoreCase)) return null;
        return (drop ? Regex.Replace(lead, @"\s+to$", "", RegexOptions.IgnoreCase) : lead) + " " + _book.Ing(v);
    }

    private string? ThirdPerson(Match m)
    {
        var v = m.Groups["v"].Value; var low = v.ToLowerInvariant(); var s = m.Groups["s"].Value; var x = m.Groups["x"].Value;
        if (NotVerbs.Contains(low)) return null;
        // "suggest that he take", "make it work", "if it be"
        if (Regex.IsMatch(Before(m, 60), @"\b(?:suggest|recommend|insist|require|request|demand|propose|essential|important|necessary|vital|ask|advise|let|make|made|help|helped|see|saw|watch|have|had|did|does|do|will|would|can|could|should|may|might|must)\w*\b[^.!?;,]*$", RegexOptions.IgnoreCase)
            && !Regex.IsMatch(Before(m, 6), @"(?:^|[.!?,;]\s|and\s|but\s|so\s)$")) return null;
        if (Regex.IsMatch(Before(m, 40), @"\b(?:did|does|will|would|can|could|should|may|might|must|let|make|made|to)\b[^.!?;]*$", RegexOptions.IgnoreCase) && Regex.IsMatch(Before(m, 5), @"(?:and|or)\s$")) return null;
        if (low == "don't") return $"{s} {x}doesn't";
        if (low is "have" or "do" or "go" or "make" or "help" or "require") return $"{s} {x}{_book.Third(low)}";
        var e = _book.Find(low);
        if (e is null || !IsVerb(low) || e.Is('i') || e.Is('a') || e.Is('r') || e.Is('x') || e.Forms.GetValueOrDefault('p') == low) return null;
        if (low is "can" or "will" or "may" or "must" or "might" or "shall" or "need" or "dare" or "be") return null;
        return $"{s} {x}{_book.Third(low)}";
    }

    private string? PluralNoun(Match m)
    {
        var n = m.Groups["n"].Value; var low = n.ToLowerInvariant(); var q = m.Groups["q"].Value.ToLowerInvariant();
        if (SamePlural.Contains(low) || Uncountable.Contains(low) || _book.Find(low) is not { } e) return null;
        if (!e.Is('n') || e.Lemma.Length > 0 || low.EndsWith('s') || !e.Forms.TryGetValue('s', out var plural) || plural == low) return null;
        // "these are", "many in", "both work", "several have", "those left"
        if (e.Is('i') || e.Is('r') || e.Is('p') || e.Is('x') || e.Is('c') || e.Is('m')) return null;
        if (q is "both" or "those" or "these" or "many" or "several" && e.Is('v') && !Regex.IsMatch(low, "^(?:book|method|student|paper|question|factor|result|reason|problem|study|test|plan|project|report|picture|phone|letter|house|room|name|place|point|word|group|model|sample|experience|answer|change|issue|program|step|task|value|view|rule|color|colour|idea|car|friend|company)$")) return null;
        if (q.StartsWith("one of") && e.Is('a') && !e.Is('n')) return null;
        if (Regex.IsMatch(Before(m, 8), @"\b(?:at|chapter|page|step|part|section|table|figure|unit|room|the)\s+$", RegexOptions.IgnoreCase) && q.Length < 6 && q != "many") return null;
        return $"{m.Groups["q"].Value} {plural}";
    }

    private string? PerfectAgo(Match m)
    {
        var v = m.Groups["v"].Value.ToLowerInvariant(); var e = _book.Find(v);
        if (e is null || e.Lemma.Length == 0) return null;
        var b = _book.Find(e.Lemma);
        return b is not null && (b.Forms.GetValueOrDefault('d') == v || b.Forms.GetValueOrDefault('p') == v) ? $"{m.Groups["s"].Value} {_book.Past(e.Lemma)}" : null;
    }
}
