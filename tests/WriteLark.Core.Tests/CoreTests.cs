using WriteLark.Ai;
using System.Runtime.CompilerServices;
using WriteLark.Contracts;
using WriteLark.Core;

namespace WriteLark.Tests;

public static class Repo
{
    public static string Root { get; } = Find();
    private static string Find([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "../.."));
    public static HarperClient NewHarper() => new(Path.Combine(Root, "data/downloads/x-harper/harper-ls.exe"), ChildProcesses.Add);
    public static readonly WordBook Book = new(Path.Combine(Root, "assets/dict.db"));
}

public sealed class Clock : TimeProvider { public DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero); public override DateTimeOffset GetUtcNow() => Now; }

public class SkipTests
{
    private static Issue Bad(string w, int at) => new(at, w.Length, IssueKind.Spelling, "spelling", w, [new Fix("x")], "", "harper");

    [Fact] public void Typing_the_same_word_again_after_seeing_the_hint_means_on_purpose()
    {
        var clock = new Clock(); var t = new SkipTracker(clock);
        Assert.Single(t.Filter("d", "", [Bad("gr8", 0)]).Show);
        clock.Now += TimeSpan.FromSeconds(8);
        Assert.Single(t.Filter("d", "", [Bad("gr8", 0)]).Show);                       // still only once: keep showing
        var (show, skipped) = t.Filter("d", "", [Bad("gr8", 0), Bad("GR8", 20)]);
        Assert.Empty(show); Assert.Equal(["gr8"], skipped);
        Assert.Single(t.Filter("other", "", [Bad("gr8", 0)]).Show);                   // other documents are not affected
        t.Restore("d"); Assert.Equal(2, t.Filter("d", "", [Bad("gr8", 0), Bad("gr8", 20)]).Show.Count);
        clock.Now += TimeSpan.FromSeconds(8);
        Assert.Equal(3, t.Filter("d", "", [Bad("gr8", 0), Bad("gr8", 20), Bad("gr8", 40)]).Show.Count);   // asked to see it: never auto-skipped again
    }

    [Fact] public void Pasting_the_same_mistake_twice_is_not_on_purpose()
    {
        var clock = new Clock(); var t = new SkipTracker(clock);
        Assert.Equal(2, t.Filter("d", "", [Bad("teh", 0), Bad("teh", 9)]).Show.Count);
        clock.Now += TimeSpan.FromMinutes(1);
        Assert.Equal(2, t.Filter("d", "", [Bad("teh", 0), Bad("teh", 9)]).Show.Count);
    }

    [Fact] public void Paragraphs_of_one_document_are_counted_together()
    {
        var clock = new Clock(); var t = new SkipTracker(clock);
        t.Filter("d", "p1", [Bad("gr8", 0)]); clock.Now += TimeSpan.FromSeconds(9);
        Assert.Empty(t.Filter("d", "p2", [Bad("gr8", 0)]).Show);
    }

    [Fact] public void A_message_that_was_sent_with_the_hint_on_show_settles_the_word()
    {
        var clock = new Clock(); var t = new SkipTracker(clock); Assert.Single(t.Filter("d", "", [Bad("forgor", 12)], "tom said he forgor again").Show); clock.Now += TimeSpan.FromSeconds(3);
        t.Filter("d", "", [], "lol"); Assert.Empty(t.Filter("d", "", [Bad("forgor", 4)], "lol forgor").Show);
        t.Filter("e", "", [Bad("recieve", 2)], "I recieve your letter"); clock.Now += TimeSpan.FromSeconds(9); t.Filter("e", "", [], "I receive your letter"); Assert.Single(t.Filter("e", "", [Bad("recieve", 30)], "I receive your letter and I recieve").Show);      // corrected in between
    }
    [Fact] public void The_next_message_may_begin_with_the_same_words()
    {
        var clock = new Clock(); var t = new SkipTracker(clock); Assert.Single(t.Filter("d", "", [Bad("pupperr", 7)], "my gud pupperr", chat: true).Show); clock.Now += TimeSpan.FromSeconds(5);
        t.Filter("d", "", [], "", chat: true); Assert.Empty(t.Filter("d", "", [Bad("pupperr", 7)], "my gud pupperr", chat: true).Show); Assert.Empty(t.Filter("d", "", [Bad("pupperr", 7)], "my gud pupperr is back", chat: true).Show);
    }
    [Fact] public void Ignore_works_at_once() { var t = new SkipTracker(); t.Ignore("d", "teh", "spelling", true); Assert.Empty(t.Filter("d", "", [Bad("Teh", 0)]).Show); }
}

public class EditTests
{
    [Theory]
    [InlineData("I am student.", "I am a student.")]
    [InlineData("He go home and she cook.", "He goes home, and she cooks.")]
    [InlineData("discuss about the plan", "discuss the plan")]
    [InlineData("a\n\nb c", "a\n\nb d e")]
    [InlineData("", "new text")]
    [InlineData("all gone", "")]
    [InlineData("Hello world", "Hello, big world!")]
    public void Applying_all_edits_gives_the_new_text(string a, string b) => Assert.Equal(b, Edits.Apply(a, Edits.Diff(a, b)));

    [Fact] public void Random_edits_round_trip()
    {
        var r = new Random(7); string[] w = ["a", "the", "cat", "sat", ",", ".", "on", "\n", "it's", "\\beta", "3.5"];
        for (var i = 0; i < 3000; i++)
        {
            string Make() => string.Join(r.Next(4) == 0 ? "" : " ", Enumerable.Range(0, r.Next(9)).Select(_ => w[r.Next(w.Length)]));
            var (a, b) = (Make(), Make()); Assert.Equal(b, Edits.Apply(a, Edits.Diff(a, b)));
        }
    }

    [Fact] public void Insertion_is_anchored_to_a_word() { var e = Assert.Single(Edits.Diff("I am student.", "I am a student.")); Assert.Equal(("student", "a student"), (e.Old, e.Text)); }

    [Theory]
    [InlineData("go", "goes", "agreement")] [InlineData("student", "a student", "article")] [InlineData("in", "on", "preposition")]
    [InlineData("recieve", "receive", "spelling")] [InlineData("play", "playing", "verb-form")] [InlineData("the the", "the", "repeat")]
    [InlineData("paper", "papers", "number")] [InlineData("careful", "carefully", "word-form")]
    public void Reasons(string old, string neu, string rule) => Assert.Equal(rule, Edits.Explain(old, neu, Repo.Book).Rule);
}

public class TextTests
{
    [Fact] public void Sentences_know_abbreviations_numbers_and_latex()
    {
        var t = "Dr. Smith paid $3.50 at 5 p.m. today. See Fig. 2, e.g. the left one! Is $x. y$ ok? Yes";
        Assert.Equal(["Dr. Smith paid $3.50 at 5 p.m. today.", "See Fig. 2, e.g. the left one!", "Is $x. y$ ok?", "Yes"], TextTools.Sentences(t).Select(s => t.Substring(s.Start, s.Length)));
    }
    [Fact] public void Lost_reports_changed_numbers_citations_and_latex()
    {
        var before = "We used $\\alpha = 0.05$ and 120 samples \\cite{lee2020} (Smith et al., 2019) [3].";
        Assert.Empty(TextTools.Lost(before, "With $\\alpha = 0.05$, 120 samples were used \\cite{lee2020} (Smith et al., 2019) [3]."));
        Assert.Equal(["120"], TextTools.Lost(before, before.Replace("120", "100")));
        Assert.Contains("\\cite{lee2020}", TextTools.Lost(before, before.Replace("lee2020", "li2020")));
    }
    [Theory] [InlineData("receive", "收到")] [InlineData("went", "")] [InlineData("a student", "学生")] [InlineData("interested", "感兴趣")] [InlineData("libraries", "图书馆")]
    public void Gloss_is_short_chinese(string w, string part) { var g = Repo.Book.Gloss(w); Assert.Contains(part, g); Assert.InRange(g.Length, 1, 60); }
    [Theory] [InlineData("study", "studies", "studying", "studied")] [InlineData("go", "goes", "going", "went")] [InlineData("make", "makes", "making", "made")]
    public void Forms(string v, string third, string ing, string past) => Assert.Equal((third, ing, past), (Repo.Book.Third(v), Repo.Book.Ing(v), Repo.Book.Past(v)));
}

public class ToneTests
{
    private static List<Issue> Style(string t, WritingMode m, int level) => new StyleRules().Check(t, new Tone(m, level));

    [Fact] public void Slider_switches_rules()
    {
        const string t = "I don't wanna wait, thanks!!";
        Assert.Empty(Style(t, WritingMode.Chat, 15));
        Assert.Equal(["wanna", "!!"], Style(t, WritingMode.Email, 50).OrderBy(i => i.Start).Select(i => i.Original));
        Assert.DoesNotContain(Style(t, WritingMode.Business, 70), i => i.Rule == "contraction");       // a warm business mail
        Assert.Contains(Style(t, WritingMode.Business, 80), i => i.Original == "don't" && i.Fixes[0].Text == "do not");
    }
    [Fact] public void Chat_flags_stiff_words() => Assert.Contains(Style("Could you purchase milk?", WritingMode.Chat, 15), i => i.Rule == "stiff");
    [Fact] public void Academic_rules_only_in_academic_mode()
    {
        const string t = "Obviously, this proves that the model is good.";
        Assert.DoesNotContain(Style(t, WritingMode.Business, 90), i => i.Rule == "overclaim");
        Assert.Equal(2, Style(t, WritingMode.Academic, 80).Count(i => i.Rule == "overclaim"));
    }
    [Fact] public void Quotations_are_left_alone() => Assert.Empty(Style("She said \"I don't wanna go\" to him.", WritingMode.Essay, 75));

    [Theory]
    [InlineData("", "www.overleaf.com", "", WritingMode.Academic)]
    [InlineData("Dear Professor Li,\nI am writing to ask about the deadline.\nKind regards,\nWei", "mail.google.com", "", WritingMode.Business)]
    [InlineData("Hey dude, wanna hang out this weekend? lol", "mail.google.com", "", WritingMode.Chat)]
    [InlineData("Hi Tom,\nThe file is ready.\nBest,\nWei", "mail.google.com", "", WritingMode.Email)]
    [InlineData("ok see you", "", "WeChat", WritingMode.Chat)]
    [InlineData("In this paper, we propose a new estimator (Lee et al., 2020). Our results show that it works.", "", "WINWORD", WritingMode.Academic)]
    [InlineData("- Led a team of five\n- Developed a dashboard used by 300 people\n- Reduced costs by 18%", "", "WINWORD", WritingMode.Job)]
    [InlineData("The weather is nice today.", "", "notepad", WritingMode.General)]
    [InlineData("hello there my friend", "notoverleaf.com", "", WritingMode.General)]
    public void Scene(string text, string host, string app, WritingMode mode) => Assert.Equal(mode, SceneDetector.Detect(text, new FieldContext(host, app)).Mode);

    [Fact] public void Tips_for_a_formal_mail_without_greeting()
    {
        var tips = Tips.For("I am writing to ask about the invoice that we received last week because the amount does not match the contract that we signed in March this year.", new Tone(WritingMode.Business, 70), new());
        Assert.Contains(tips, t => t.Contains("称呼")); Assert.Contains(tips, t => t.Contains("落款"));
    }
}

public class RuleTests
{
    private static readonly EslRules Rules = new(Repo.Book);
    [Theory]
    [InlineData("I am agree with you.", "I agree with you.")] [InlineData("She don't like it.", "She doesn't like it.")] [InlineData("There have two rooms.", "There are two rooms.")]
    [InlineData("I will sent it.", "I will send it.")] [InlineData("We enjoy to read books.", "We enjoy reading books.")] [InlineData("He explained me the rule.", "He explained to me the rule.")]
    public void Fixes(string bad, string good) => Assert.Equal(good, Edits.Apply(bad, Rules.Check(bad).Select(i => new Edit(i.Start, i.Length, i.Original, i.Fixes[0].Text))));
    [Theory]
    [InlineData("I suggest that he take a break.")] [InlineData("Did she have lunch?")] [InlineData("Let it go.")] [InlineData("I used to get up early.")] [InlineData("We have to go in May.")]
    [InlineData("I saw her and she can swim.")] [InlineData("They made him wait.")] [InlineData("These are my friends.")] [InlineData("I like it when he sings.")] [InlineData("Thank you for your help.")]
    public void Leaves_correct_text_alone(string text) => Assert.Empty(Rules.Check(text));
}

public class LongAndMixedTextTests
{
    private sealed class Slow(int ms) : ISentenceCorrector
    {
        public int Calls; public bool Ready => true;
        public async Task<string?> CorrectAsync(string s, CancellationToken ct) { Interlocked.Increment(ref Calls); await Task.Delay(ms, ct); return s.Replace("She walk", "She walks"); }
    }
    [Theory]
    [InlineData("你好 he go home.", "he go home.")] [InlineData("请把 report 发给 John。", "")] [InlineData("I like it.", "I like it.")] [InlineData("我说 I am very tired，然后 she go to bed", "I am very tired|she go to bed")]
    public void English_parts_of_mixed_sentences(string text, string parts) => Assert.Equal(parts, string.Join("|", TextTools.EnglishParts(text, new Span(0, text.Length)).Select(p => text.Substring(p.Start, p.Length))));
    [Fact] public async Task A_long_text_is_read_in_turns_and_starts_at_the_caret()
    {
        await using var harper = Repo.NewHarper(); var model = new Slow(100); var checker = new Checker(harper, Repo.Book, new SkipTracker(), model); var tone = new Tone(WritingMode.General, 50);
        var text = string.Join(" ", Enumerable.Range(0, 40).Select(k => $"She walk to house number {k} today.")); var at = text.IndexOf("number 30 ", StringComparison.Ordinal);
        await checker.CheckAsync(text, new(DocId: "d"), tone, false); var first = await checker.CheckAsync(text, new(DocId: "d", Caret: at), tone, true); Assert.True(first.More); Assert.InRange(model.Calls, 4, 24);
        Assert.Contains(first.Issues, i => Math.Abs(i.Start - at) < 40); CheckResult r; var turns = 0; do r = await checker.CheckAsync(text, new(DocId: "d", Caret: at), tone, true); while (r.More && ++turns < 30); Assert.Equal(40, model.Calls); Assert.Equal(40, r.Issues.Count(i => i.Fixes.Any(f => f.Text == "walks")));
    }
}

public class SlowModelTests
{
    [Fact] public void A_slow_model_is_tried_again_after_longer_and_longer_pauses()
    {
        var m = new LocalModel("none", () => null); long now = Environment.TickCount64, minute = 60_000; void Slow() { for (var k = 0; k < 5; k++) m.Took(4000); }
        Slow(); Assert.True(m.TooSlowForTyping); Assert.False(m.SecondChance(now + minute / 2)); Assert.True(m.SecondChance(now + 2 * minute)); Assert.False(m.TooSlowForTyping);
        Slow(); Assert.False(m.SecondChance(now + minute + 30_000)); Assert.True(m.SecondChance(now + 3 * minute));
        for (var k = 0; k < 15; k++) m.Took(120); Slow(); Assert.False(m.TooSlowForTyping);          // a few slow ones among many fast ones do not count
    }
}

public class ReasonTests
{
    [Theory]
    [InlineData("you", "your", "……的")] [InlineData("me", "I", "主格")] [InlineData("he", "him", "宾格")] [InlineData("my", "mine", "mine")] [InlineData("good", "better", "比较级")] [InlineData("goes", "go", "原形")]
    public void Reasons_name_the_rule(string wrong, string right, string part) => Assert.Contains(part, Edits.Explain(wrong, right, Repo.Book).Why);
}
