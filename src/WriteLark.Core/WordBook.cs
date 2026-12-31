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
        ["bored"] = "a. 感到无聊的", ["boring"] = "a. 令人无聊的", ["excited"] = "a. 感到兴奋的", ["exciting"] = "a. 令人兴奋的", ["piece"] = "n. 块；片；件",
    };
    private static readonly HashSet<string> NoGloss = new(StringComparer.OrdinalIgnoreCase)
    { "a", "an", "the", "i", "is", "are", "am", "was", "were", "be", "been", "being", "do", "does", "did", "has", "have", "had", "to", "of", "it" };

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
    public string Gloss(string text)
    {
        var word = text.Trim().TrimEnd('.', ',', ';', ':', '!', '?');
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
