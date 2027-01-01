using WriteLark.Ai;
using WriteLark.Contracts;
using WriteLark.Core;
using Xunit;

namespace WriteLark.Tests;

/// <summary>What the first round of role tests found.</summary>
public class RoundOneTests
{
    private static Tone Scene(string text, FieldContext? c = null) => SceneDetector.Detect(text, c ?? new());

    [Theory]
    [InlineData("As shown,\n\\begin{equation}\n\\sum_{i=1}^{n} x_i .\n\\end{equation}\nwe stop.", "\\sum_{i=1}^{n} x_i .")]
    [InlineData("\\begin{align*}\ny_i &= x_i, \\quad i = 1, \\dots, n .\n\\end{align*}", "i = 1, \\dots, n .")]
    [InlineData("\\begin{equation}\ny_i = 2", "y_i = 2")]
    public void Displayed_mathematics_is_protected(string text, string inside) { var at = text.IndexOf(inside, StringComparison.Ordinal); Assert.Contains(TextTools.Protected(text), p => p.Start <= at && p.End >= at + inside.Length); }

    [Fact] public void Numbers_in_words_must_stay() { Assert.Equal(["seventy-one"], TextTools.Lost("a woman of seventy-one", "a woman in her seventies")); Assert.Empty(TextTools.Lost("I read 3 articles.", "I read three articles.")); Assert.Equal(["23"], TextTools.Lost("We asked 23 writers.", "We asked writers.")); }

    [Theory]
    [InlineData("I can't wait anymore.", "I'm really looking forward to it.", true)]
    [InlineData("I can't wait anymore.", "Unfortunately, I am unable to wait any longer.", false)]
    [InlineData("Take the bus to the old harbour. Our writers met there last month.", "Take the bus to the old harbour.", true)]
    [InlineData("We ask 23 people about their daily work.", "We asked 23 people about their daily work.", false)]
    public void A_rewrite_that_changes_facts_is_refused(string before, string after, bool bad) => Assert.Equal(bad, Assistant.Doubts(before, after, "polite").Bad > 0);

    [Fact] public void Stronger_claims_are_named() { var (found, bad) = Assistant.Doubts("The coverage is good and may be small.", "The coverage is excellent and is small.", "improve"); Assert.Equal(0, bad); Assert.Contains("too strong: excellent", found); Assert.Equal(2, found.Count); }

    [Fact] public void Poorly_is_still_negative() => Assert.Equal(0, Assistant.Doubts("The Lasso doesn't work well with heavy tails.", "The Lasso performs poorly with heavy tails.", "academic").Bad);
    [Fact] public void Significant_is_not_invented() { Assert.Equal("The error is considerably smaller.", TextTools.NotSignificant("The error is a lot smaller.", "The error is significantly smaller.")); Assert.Equal("a significant effect", TextTools.NotSignificant("a big significant effect", "a significant effect")); }

    [Theory]
    [InlineData("USD 12.40 is as far as we can go.", "USD 12.40 is the maximum we can agree to.", true)]
    [InlineData("We need at least 5 people.", "We require a minimum of 5 people.", false)]
    [InlineData("USD 12.40 is as far as we can go.", "USD 12.40 is as far as we are able to go.", false)]
    public void Limits_keep_their_direction(string before, string after, bool bad) => Assert.Equal(bad, Assistant.Doubts(before, after, "formal").Bad > 0);
    [Fact] public void Formal_text_has_no_contractions() => Assert.Equal("We cannot go lower and will not ship.", StyleRules.Expand("We can't go lower and won't ship."));

    [Theory]
    [InlineData("Know a little about ROS", "Familiarity with ROS is required", true)]
    [InlineData("Know a little about ROS", "Basic knowledge of ROS", false)]
    [InlineData("You must sign it.", "Your signature is required.", false)]
    public void Skills_are_not_raised(string before, string after, bool bad) => Assert.Equal(bad, TextTools.Raised(before, after).Any());
    [Theory] [InlineData("- Assisted 3 students", "- ")] [InlineData("2) Led it", "2) ")] [InlineData("A plain line", "")] [InlineData("-5 degrees", "")]
    public void Bullets(string line, string mark) => Assert.Equal(mark, TextTools.Bullet(line));
    [Fact] public void A_resume_is_a_job_text() => Assert.Equal(WritingMode.Job, Scene("Education\nB.Eng. in Mechatronic Engineering, GPA 3.2\nProjects\n- Designed a small robot arm\n- Wrote 40 test cases in Python").Mode);

    [Fact] public void A_used_hint_is_gone()
    {
        var i = new Issue(4, 6, IssueKind.Grammar, "number", "vendor", [new Fix("vendors", "")], "", "rules"); Assert.Empty(Edits.Shift([i], "two vendor in May", "two vendors in May")); Assert.Single(Edits.Shift([i], "two vendor in May", "two vendor, in May")); Assert.Equal(6, Edits.Shift([i], "two vendor", "a two vendor")[0].Start);
    }
    [Fact] public void A_misspelling_found_later_in_a_long_text_is_not_deliberate()
    {
        var clock = new Clock(); var t = new SkipTracker(clock); Issue Bad(int at) => new(at, 8, IssueKind.Spelling, "spelling", "recieved", [], "", "harper"); const string text = "a long text with recieved and recieved";
        t.Filter("d", "", [Bad(17)], text); clock.Now += TimeSpan.FromSeconds(20); Assert.Equal(2, t.Filter("d", "", [Bad(17), Bad(30)], text).Show.Count);
    }

    [Fact] public void Deleted_and_brought_back_is_not_deliberate()
    {
        var clock = new Clock(); var t = new SkipTracker(clock); var bad = new Issue(4, 8, IssueKind.Spelling, "spelling", "estimatr", [], "", "harper"); const string text = "The estimatr is good and stable.";
        t.Filter("d", "", [bad], text); clock.Now += TimeSpan.FromSeconds(9); t.Filter("d", "", [], ""); Assert.Single(t.Filter("d", "", [bad], text).Show);
        clock.Now += TimeSpan.FromSeconds(9); t.Filter("d", "", [], "Something else entirely.", false); Assert.Single(t.Filter("d", "", [bad], "Another estimatr of ours.", false).Show);
    }
    [Fact] public void Latex_settings_and_comments_are_left_alone()
    {
        const string s = "\\usepackage{amsmath,graphicx}\n% w/ intercept\nWe see 50\\% growht."; var p = TextTools.Protected(s);
        Assert.Contains(p, x => x.Touches(s.IndexOf("graphicx"), s.IndexOf("graphicx") + 8)); Assert.Contains(p, x => x.Touches(s.IndexOf("w/"), s.IndexOf("w/") + 2)); Assert.DoesNotContain(p, x => x.Touches(s.IndexOf("growht"), s.IndexOf("growht") + 6));
    }

    [Fact] public void Verdicts_and_actors_stay()
    {
        Assert.NotEmpty(TextTools.Judged("38 banks left the sample.", "38 banks were excluded from the sample.")); Assert.NotEmpty(TextTools.Judged("The problem is not fatal.", "The problem is not critical."));
        Assert.NotEmpty(TextTools.Judged("I am not convinced that it holds.", "It does not hold.")); Assert.Empty(TextTools.Judged("I am not convinced that it holds.", "I am not fully convinced that this holds."));
        Assert.Equal(WritingMode.Academic, SceneDetector.Detect("Referee report\n\n1. The manuscript asks a good question. The authors should report the first stage.", new()).Mode);
    }

    [Fact] public void A_message_to_a_recruiter_is_no_chat() => Assert.Equal(WritingMode.Job, SceneDetector.Detect("Hi Ms. Bennett, Thanks for your message. I'm really keen on the test engineer job. I did an internship in Wuxi. btw, do you guys sponsor visas?", new()).Mode);

    [Fact] public void Asking_a_colleague_is_no_visit() => Assert.NotEmpty(TextTools.Judged("I'm happy to go back to Haoran.", "I would be happy to visit Haoran again."));

    [Fact] public void The_writer_stays_the_writer()
    {
        Assert.Contains("I → you", TextTools.Judged("yo cant make it tmrw, got a dentist appt at 3. luv u", "You can't make it tomorrow, as you have a dentist appt at 3. Love you!"));
        Assert.Contains("I → you", TextTools.Judged("I am writing to ask that if you have received the photos which I have sent to you", "u want to know if I got the photos u sent"));
        Assert.DoesNotContain("I → you", TextTools.Judged("Can you come? You are late.", "Could you come? You are late."));
        Assert.DoesNotContain("I → you", TextTools.Judged("I'm sorry I can't come tomorrow.", "sorry, I can't make it tomorrow! hope you have fun"));
    }

    [Fact] public void Before_a_day_is_not_by_that_day()
    {
        Assert.NotEmpty(TextTools.Judged("The rent must be paid before 5 May.", "The rent must be paid by 5 May.")); Assert.Empty(TextTools.Judged("The rent must be paid before 5 May.", "The rent must be paid prior to 5 May."));
    }

    [Theory]
    [InlineData("I can start at the earliest on 1 September.", "I can start on 1 September.", false)]
    [InlineData("I can start at the earliest on 1 September.", "The earliest I can start is 1 September.", true)]
    [InlineData("We can take back the three boxes.", "We can, however, return the three boxes.", false)]
    [InlineData("I don't want to stop paying.", "I'm not willing to stop paying.", false)]
    [InlineData("If you end it early, you owe us the rest.", "If it ends early, the rest is due.", false)]
    [InlineData("Only three came.", "Just three came.", true)]
    public void Limits_and_duties_stay(string before, string after, bool fine) => Assert.Equal(fine, !TextTools.Judged(before, after).Any());

    [Fact] public void Quotations_stay_word_for_word()
    {
        Assert.Equal("\"I fix the thing in front of me,\" he said.", TextTools.KeepQuotes("\"I fix the thing in front of me,\" he say.", "\"I fixed the thing in front of me,\" he said."));
        Assert.Equal("He says \"a b c\".", TextTools.KeepQuotes("He says \"a b c\".", "He says that a b c.")); Assert.Equal("new", TextTools.KeepQuotes("old", "new"));
    }

    [Fact] public void The_conclusion_goes_last()
    {
        string[] p = ["Nowadays many students miss lectures.", "In conclusion, record them.", "Firstly, they help.", "However, some disagree."]; var roles = new Dictionary<int, string> { [0] = "开头", [1] = "结论", [2] = "论点", [3] = "反方" };
        Assert.Equal([0, 2, 3, 1], Assistant.Order(p, roles)!); roles[1] = "论点"; Assert.Null(Assistant.Order(p, roles));
    }

    [Fact] public void Swapped_letters_are_one_slip() => Assert.Equal(1, Edits.Distance("recieve", "receive"));

    [Theory]
    [InlineData("Dear diary, yesterday was Sunday. We went out.", WritingMode.General)]
    [InlineData("Hello everyone, my name is Xiao Lin. I come from Wuhan.", WritingMode.General)]
    [InlineData("Hi professor, I could not finish the essay. Can I have more time?", WritingMode.Business)]
    [InlineData("Hi Anna,\nthanks for the photos. See you soon.\nBest,\nTom", WritingMode.Email)]
    public void Scenes(string text, WritingMode mode) => Assert.Equal(mode, Scene(text).Mode);

    [Theory]
    [InlineData("vi. 去；走；达到  vt. 以...打赌；对付", "vi. 去；走；达到")] [InlineData("n. 图书馆；藏书；库；房", "n. 图书馆；藏书；库")] [InlineData("", "")]
    public void Meanings_are_short(string zh, string want) => Assert.Equal(want, WordBook.Short(zh));
}
