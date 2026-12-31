using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace WriteLark.Core;

/// <param name="Tags">Parts of speech: n v a r(adverb) i(preposition) p(pronoun) ...</param>
public sealed record WordEntry(string Word, string Phonetic, string Zh, string Lemma, int Rank, string Tags, IReadOnlyDictionary<char, string> Forms)
{
    public bool Is(char tag) => Tags.Split(' ').Any(t => t.Length == 1 && t[0] == tag);
}

/// <summary>Read-only English-Chinese dictionary (assets/dict.db, built from ECDICT by tools/build_dict.py).</summary>
public sealed class WordBook : IDisposable
{
    // First senses that ECDICT orders badly for everyday writing.
    private static readonly Dictionary<string, string> Better = new(StringComparer.OrdinalIgnoreCase)
    {
        ["attachment"] = "n. 附件；附加物", ["can"] = "aux. 能；可以", ["will"] = "aux. 将；会", ["may"] = "aux. 可以；可能", ["must"] = "aux. 必须",
        ["whether"] = "conj. 是否；不论", ["too"] = "adv. 太；也", ["than"] = "conj. 比", ["then"] = "adv. 然后；那时", ["its"] = "pron. 它的",
        ["it's"] = "= it is，它是", ["you're"] = "= you are，你是", ["your"] = "pron. 你的", ["their"] = "pron. 他们的", ["there"] = "adv. 那里",
        ["they're"] = "= they are，他们是", ["who's"] = "= who is，谁是", ["whose"] = "pron. 谁的", ["affect"] = "vt. 影响", ["effect"] = "n. 影响；效果",
        ["advise"] = "v. 建议；劝告", ["advice"] = "n. 建议；忠告（不可数）", ["lose"] = "v. 丢失；输掉", ["loose"] = "a. 松的", ["except"] = "prep. 除了",
        ["accept"] = "v. 接受", ["information"] = "n. 信息（不可数）", ["quite"] = "adv. 相当", ["quiet"] = "a. 安静的", ["passed"] = "v. 通过；经过（过去式）",
        ["past"] = "n./a. 过去；过去的", ["principal"] = "n. 校长；a. 主要的", ["principle"] = "n. 原则；原理", ["definitely"] = "adv. 肯定地；一定",
        ["response"] = "n. 回复；反应", ["interested"] = "a. 感兴趣的", ["interesting"] = "a. 有趣的", ["accommodate"] = "v. 容纳；提供住宿；适应",
        ["are"] = "be 动词，用于 you / we / they 和复数：是", ["is"] = "be 动词，用于 he / she / it 和单数：是", ["am"] = "be 动词，用于 I：是", ["was"] = "is / am 的过去式：是", ["were"] = "are 的过去式：是", ["has"] = "v. 有（主语是 he / she / it）", ["have"] = "v. 有；吃；已经（完成时）", ["had"] = "have 的过去式：有；已经",
        ["an"] = "一个（用在元音读音前）", ["a"] = "一个", ["the"] = "这个；那个（特指）", ["do"] = "v. 做", ["does"] = "do 的第三人称单数", ["did"] = "do 的过去式", ["to"] = "到；向；（to + 动词原形）去做", ["of"] = "prep. ……的", ["it"] = "pron. 它", ["ice cream"] = "n. 冰淇淋",
        ["go"] = "v. 去", ["eat"] = "v. 吃", ["get"] = "v. 得到；变得", ["take"] = "v. 拿；带走；花费", ["make"] = "v. 做；使", ["see"] = "v. 看见", ["come"] = "v. 来", ["say"] = "v. 说", ["tell"] = "v. 告诉", ["give"] = "v. 给", ["find"] = "v. 找到；发现", ["think"] = "v. 想；认为", ["know"] = "v. 知道", ["write"] = "v. 写",
        ["buy"] = "v. 买", ["bring"] = "v. 带来", ["teach"] = "v. 教", ["speak"] = "v. 说（语言）", ["leave"] = "v. 离开；留下", ["feel"] = "v. 感觉", ["keep"] = "v. 保持；保留", ["begin"] = "v. 开始", ["run"] = "v. 跑；经营", ["put"] = "v. 放", ["let"] = "v. 让", ["meet"] = "v. 见面；遇见", ["pay"] = "v. 付款", ["send"] = "v. 发送", ["sit"] = "v. 坐", ["stand"] = "v. 站",
        ["understand"] = "v. 理解", ["become"] = "v. 变成", ["call"] = "v. 叫；打电话", ["try"] = "v. 尝试", ["ask"] = "v. 问；请求", ["need"] = "v. 需要", ["use"] = "v. 使用", ["want"] = "v. 想要", ["look"] = "v. 看", ["play"] = "v. 玩；演奏", ["move"] = "v. 移动；搬家", ["live"] = "v. 住；生活", ["believe"] = "v. 相信", ["happen"] = "v. 发生",
        ["learn"] = "v. 学习；得知", ["borrow"] = "v. 借入", ["lend"] = "v. 借出", ["spend"] = "v. 花费", ["catch"] = "v. 抓住；赶上", ["break"] = "v. 打破", ["drink"] = "v. 喝", ["sleep"] = "v. 睡觉", ["wear"] = "v. 穿；戴", ["win"] = "v. 赢", ["fall"] = "v. 落下", ["grow"] = "v. 生长；增长", ["choose"] = "v. 选择", ["drive"] = "v. 开车", ["help"] = "v./n. 帮助", ["like"] = "v. 喜欢 prep. 像", ["people"] = "n. 人们（复数）",
        ["isn't"] = "不是", ["that's"] = "那是", ["it's"] = "它是", ["there's"] = "有", ["what's"] = "是什么", ["i'm"] = "我是", ["aren't"] = "不是（复数）", ["wasn't"] = "不是（过去，单数）", ["weren't"] = "不是（过去，复数）", ["don't"] = "不", ["doesn't"] = "不（主语是 he / she / it）", ["didn't"] = "没有（过去）", ["well"] = "adv. 好；很好地", ["work"] = "v. 工作 n. 工作；作品", ["cat"] = "n. 猫", ["photo"] = "n. 照片", ["save"] = "v. 节省；保存；救", ["a lot"] = "很多；非常", ["a lot of"] = "许多", ["as well"] = "也", ["in fact"] = "事实上", ["in case"] = "以防", ["at least"] = "至少", ["each other"] = "互相", ["no one"] = "没有人", ["until"] = "conj./prep. 直到",
        ["bored"] = "a. 感到无聊的", ["boring"] = "a. 令人无聊的", ["excited"] = "a. 感到兴奋的", ["exciting"] = "a. 令人兴奋的", ["piece"] = "n. 块；片；件",
    };
    private static readonly HashSet<string> NoGloss = new(StringComparer.OrdinalIgnoreCase)
    { "a", "an", "the", "i", "is", "are", "am", "was", "were", "be", "been", "being", "do", "does", "did", "has", "have", "had", "to", "of", "it", "by", "at", "in", "on", "for", "with", "that", "which", "there" };

    private readonly SqliteConnection _db;
    private readonly ConcurrentDictionary<string, WordEntry?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public WordBook(string path)
    {
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly }.ToString());
        _db.Open();
    }

    public WordEntry? Find(string word)
    {
        if (word.Length is 0 or > 40) return null;
        if (_cache.Count > 20_000) _cache.Clear();
        return _cache.GetOrAdd(word, Load);
    }

    private WordEntry? Load(string word)
    {
        lock (_db)
        {
            using var c = _db.CreateCommand();
            c.CommandText = "select word,ph,zh,lemma,frq,tags,ex from w where word=$w";
            c.Parameters.AddWithValue("$w", word);
            using var r = c.ExecuteReader();
            if (!r.Read()) return null;
            var forms = new Dictionary<char, string>();
            foreach (var part in r.GetString(6).Split('/'))
                if (part.Length > 2 && part[1] == ':') forms.TryAdd(part[0], part[2..]);
            return new WordEntry(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4), r.GetString(5), forms);
        }
    }

    public string BaseOf(string word) => Find(word) is { Lemma.Length: > 0 } e ? e.Lemma : word.ToLowerInvariant();

    /// <summary>Short Chinese meaning, going back to the base form for "went", "studies"... Phrases have none.</summary>
    public string Gloss(string text, bool verb)
    {
        // "costs" in "it costs": the verb, not "a price"
        var word = text.Trim().TrimEnd('.', ',', ';', ':', '!', '?'); if (!verb || word.Contains(' ') || NoGloss.Contains(word)) return Gloss(text);
        var root = BaseOf(word); if (Better.TryGetValue(root, out var own)) { var part = Regex.Match(own, @"(?:^|\s)(v\..*)$").Groups[1].Value; return part.Length > 0 ? part : own; }
        return Find(root) is { } e && Regex.Match(e.Zh, @"(?:^|\s)(v[ti]?\..*)$", RegexOptions.Singleline) is { Success: true } m ? Short(m.Groups[1].Value) : Gloss(text);
    }

    /// <summary>"cats": the animal, not the rare verb.</summary>
    public string NounGloss(string text)
    {
        var word = text.Trim().TrimEnd('.', ',', ';', ':', '!', '?'); if (word.Contains(' ')) return Gloss(text); var root = BaseOf(word);
        var zh = Better.GetValueOrDefault(root) ?? Find(root)?.Zh; return zh is not null && Regex.Match(zh, @"(?:^|\s)(n\..*?)(?=\s(?:v[ti]?|a|adj|ad|adv|prep|pron)\.|$)", RegexOptions.Singleline) is { Success: true } m ? Short(m.Groups[1].Value) : Gloss(text);
    }

    public string Gloss(string text)
    {
        var word = text.Trim().TrimEnd('.', ',', ';', ':', '!', '?');
        if (Better.TryGetValue(word, out var own)) return own;
        // "forward to meeting": the verb, not "a meeting"
        if (word.EndsWith("ing", StringComparison.OrdinalIgnoreCase) && Find(word) is { Lemma.Length: > 0 } f && Find(f.Lemma) is { } root && root.Is('v') && root.Forms.GetValueOrDefault('i') == f.Word) return Better.GetValueOrDefault(f.Lemma) ?? Short(root.Zh);
        if (word.EndsWith("ed", StringComparison.OrdinalIgnoreCase) && Find(word) is { Lemma.Length: > 0 } past && Find(past.Lemma) is { } does && does.Is('v') && (does.Forms.GetValueOrDefault('p') == past.Word || does.Forms.GetValueOrDefault('d') == past.Word)
            && Regex.Match(does.Zh, @"(?:^|\s)(v[ti]?\..*)$", RegexOptions.Singleline) is { Success: true } verb) return Better.GetValueOrDefault(past.Lemma) ?? Short(verb.Groups[1].Value);       // designed: the verb, not "a design"
        // went: "to go"
        if (Find(word) is { Lemma.Length: > 0 } w && Find(w.Lemma) is { } v && v.Is('v') && v.Forms.GetValueOrDefault('p') == w.Word && Better.GetValueOrDefault(w.Lemma) is { } known) return known;
        return Short(Meaning(word));
    }

    /// <summary>The first two senses of the first part of speech: a beginner cannot choose among eight.</summary>
    public static string Short(string zh)
    {
        var parts = Regex.Split(zh.Trim(), @"\s+(?=(?:n|v|vt|vi|a|adj|adv|ad|prep|conj|pron|num|int|aux|art)\.)"); var first = parts[0]; if (first.Length == 0) return "";
        return string.Join('；', first.Split(['；', ';', '，', ',']).Take(3)).Trim();
    }

    private string Meaning(string word)
    {
        if (word.Contains(' '))
        {   // "to finish" / "are interested": explain the one content word
            var content = word.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !NoGloss.Contains(w) && Find(w) is { } e && !e.Is('i')).ToList();
            if (content.Count != 1) return "";
            word = content[0];
        }
        if (NoGloss.Contains(word)) return "";
        if (Better.TryGetValue(word, out var better)) return better;
        var entry = Find(word);
        if (entry is null) return "";
        if (entry.Lemma.Length > 0 && (entry.Zh.Contains("的过去") || entry.Zh.Contains("分词") || entry.Zh.Contains("复数") || entry.Zh.Contains("单数") || entry.Rank == 0))
        {
            var meaning = Better.GetValueOrDefault(entry.Lemma) ?? Find(entry.Lemma)?.Zh;
            if (!string.IsNullOrEmpty(meaning)) return meaning;
        }
        // "writing" in "I am writing": the verb, unless the word is common in its own right (meeting, building).
        if (entry.Lemma.Length > 0 && Find(entry.Lemma) is { Rank: > 0 } b && b.Is('v') && entry.Rank > b.Rank * 2.5 && (b.Forms.GetValueOrDefault('i') == entry.Word || b.Forms.GetValueOrDefault('d') == entry.Word || b.Forms.GetValueOrDefault('p') == entry.Word)) return Better.GetValueOrDefault(entry.Lemma) ?? b.Zh;
        return entry.Zh;
    }

    private string? Form(string word, char kind) => Find(BaseOf(word))?.Forms.GetValueOrDefault(kind);
    public string Third(string v) => v switch { "have" => "has", "be" => "is", "do" => "does", "go" => "goes", _ => Form(v, '3') ?? AddS(BaseOf(v)) };
    public string Ing(string v) => v == "be" ? "being" : Form(v, 'i') ?? Regex.Replace(BaseOf(v), "(?<![eoy])e$", "") + "ing";
    public string Plural(string n) => Form(n, 's') ?? AddS(BaseOf(n));
    public string Past(string v) => v == "be" ? "was" : Form(v, 'p') ?? BaseOf(v) + (v.EndsWith('e') ? "d" : "ed");
    public string Participle(string v) => v == "be" ? "been" : Form(v, 'd') ?? Past(v);
    private static string AddS(string w) => Regex.IsMatch(w, "[^aeiou]y$") ? w[..^1] + "ies" : Regex.IsMatch(w, "(s|x|z|ch|sh)$") ? w + "es" : w + "s";

    public void Dispose() => _db.Dispose();
}
