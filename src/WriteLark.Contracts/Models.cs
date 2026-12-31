using System.Text.Json;
using System.Text.Json.Serialization;

namespace WriteLark.Contracts;

public enum IssueKind { Spelling, Grammar, Style }
public enum WritingMode { General, Chat, Email, Business, Job, Essay, Academic, Social, Article }

/// <param name="Gloss">Short Chinese meaning of the corrected word; empty when a gloss would not help (articles, commas...).</param>
public sealed record Fix(string Text, string Gloss = "");

/// <summary>One underlined place. Start and Length count UTF-16 units of the text that was sent, like JavaScript and Word.</summary>
public sealed record Issue(int Start, int Length, IssueKind Kind, string Rule, string Original, IReadOnlyList<Fix> Fixes, string Why, string Source, bool Unsure = false)
{
    [JsonIgnore] public int End => Start + Length;
    public bool Overlaps(Issue o) => Start < o.End && o.Start < End || Start == o.Start || (Length == 0 || o.Length == 0) && Start <= o.End && o.Start <= End;
}

/// <summary>Where the text is being written. Used on this computer only, to guess the scene.</summary>
public sealed record FieldContext(string Host = "", string App = "", string Title = "", string Nearby = "", string DocId = "", string Scope = "", int Caret = 0);

/// <param name="Level">0-100: formality, or academic density when Mode is Academic.</param>
/// <param name="Auto">False = the user chose it; it then wins over every guess.</param>
public sealed record Tone(WritingMode Mode, int Level, bool Auto = true, string Reason = "", string Section = "", string Citation = "");

/// <param name="More">A long text was only partly read by the model yet: ask again to get the rest.</param>
public sealed record CheckResult(IReadOnlyList<Issue> Issues, Tone Tone, IReadOnlyList<string> Tips, IReadOnlyList<string> Skipped, bool DeepAvailable, bool More = false);

public static class Modes
{
    public static readonly IReadOnlyDictionary<WritingMode, (string Name, int Level)> All = new Dictionary<WritingMode, (string, int)>
    {
        [WritingMode.General] = ("通用", 50), [WritingMode.Chat] = ("朋友聊天", 15), [WritingMode.Email] = ("日常邮件", 40),
        [WritingMode.Business] = ("商务 / 正式邮件", 70), [WritingMode.Job] = ("求职 / 申请文书", 80), [WritingMode.Essay] = ("课程作业 / 报告", 75),
        [WritingMode.Academic] = ("学术写作", 75), [WritingMode.Social] = ("社交媒体 / 公开帖子", 30), [WritingMode.Article] = ("文章 / 创作", 45),
    };
    public static string NameOf(WritingMode m) => All[m].Name;
    public static int DefaultLevel(WritingMode m) => All[m].Level;
}

public static class WlJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
}
