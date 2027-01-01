using System.Text;
using WriteLark.Ai;
using WriteLark.Core;
using Xunit;

namespace WriteLark.Core.Tests;

public class FormatterTests
{
    [Theory]
    [InlineData("I like tea ,coffee  and milk .", "I like tea, coffee and milk.")]
    [InlineData("It works，but slowly。Try again！", "It works, but slowly. Try again!")]
    [InlineData("We stopped.Then we left ( at last ).", "We stopped. Then we left (at last).")]
    [InlineData("Check it.Then go.I know System.Text and Foo.Bar.", "Check it. Then go. I know System.Text and Foo.Bar.")]
    [InlineData("See `a ,b` and https://x.com/a,b ok :) then... $x ,y$.", "See `a ,b` and https://x.com/a,b ok :) then... $x ,y$.")]
    [InlineData("It costs 1,200.50 at 10:30, e.g. in the U.S. today.", "It costs 1,200.50 at 10:30, e.g. in the U.S. today.")]
    [InlineData("the file(s) and f(x) stay, version 2.0.1 too", "the file(s) and f(x) stay, version 2.0.1 too")]
    [InlineData("今天很冷 ，不想出门。", "今天很冷 ，不想出门。")]
    [InlineData("- one\n* two\n- three\n\n\n\nEnd", "- one\n- two\n- three\n\nEnd")]
    [InlineData("# T\n```\na  ,b\n\n\n```\nword  \nnext", "# T\n```\na  ,b\n\n\n```\nword  \nnext")]
    [InlineData("**Bold** text\r\nnext  one", "**Bold** text\r\nnext one")]
    public void Tidies_without_touching_words(string before, string after) { Assert.Equal(after, Formatter.Tidy(before)); Assert.Equal(after, Formatter.Tidy(after)); }

    [Fact] public void A_file_keeps_its_encoding_and_foreign_changes()
    {
        var p = Path.GetTempFileName(); try
        {
            File.WriteAllBytes(p, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("He go.\r\n中文\r\n")]); var f = TextFile.Read(p).File!; Assert.Equal("He go.\n中文\n", f.Text); Assert.Equal("", f.Write("He goes.\n中文\n"));
            Assert.Equal([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("He goes.\r\n中文\r\n")], File.ReadAllBytes(p)); Assert.Equal("", f.Write("again")); File.SetLastWriteTimeUtc(p, DateTime.UtcNow.AddMinutes(-9)); Assert.NotEqual("", f.Write("x")); Assert.Equal("again", File.ReadAllText(p));
            File.WriteAllBytes(p, [1, 0, 2]); Assert.Null(TextFile.Read(p).File);
        }
        finally { File.Delete(p); }
    }

    [Fact] public void Finds_models_and_picks_what_fits()
    {
        var root = Directory.CreateTempSubdirectory("wl-models").FullName;
        try
        {
            void Make(string name, string type, bool chat, long size) { Directory.CreateDirectory(Path.Combine(root, name)); using var w = new BinaryWriter(File.Create(Path.Combine(root, name, name + ".gguf"))); void S(string t) { w.Write((ulong)t.Length); w.Write(Encoding.ASCII.GetBytes(t)); } w.Write(0x46554747); w.Write(3); w.Write(0UL); w.Write(chat ? 4UL : 3UL); S("general.architecture"); w.Write(8); S("qwen3"); S("general.type"); w.Write(8); S(type); S("tokenizer.ggml.tokens"); w.Write(9); w.Write(8); w.Write(2UL); S("a"); S("bc"); if (chat) { S("tokenizer.chat_template"); w.Write(8); S("x"); } w.BaseStream.SetLength(size); }
            Make("Qwen3-4B-Q4_K_M", "model", true, 2_500_000); Make("Other-7B-Instruct-Q4_K_M", "model", true, 4_000_000); Make("Big-30B-Q4_K_M", "model", true, 9_000_000); Make("no-chat-3B", "model", false, 1_000_000); Make("some-mmproj", "mmproj", true, 1_000_000); File.WriteAllText(Path.Combine(root, "broken.gguf"), "GGUF?");
            var l = new ModelLibrary(() => [root, root, root + "-none"]); Assert.Equal(3, l.Refresh().Count); Assert.Equal(4, l.Found[0].Billions);
            Assert.StartsWith("Qwen3-4B", l.Pick(12000)!.Name);        // tested before larger
            Assert.Equal(["Qwen3-4B-Q4_K_M", "Big-30B-Q4_K_M", "Other-7B-Instruct-Q4_K_M"], l.Found.Select(m => m.Name));
            File.Delete(l.Found[0].Path); l.Refresh(); Assert.StartsWith("Other-7B", l.Pick(12000)!.Name);      // never the 30B
            l.Avoid(l.Found[0].Path); Assert.StartsWith("Other-7B", l.Pick(12000)!.Name); l.Avoid(l.Found[1].Path); Assert.StartsWith("Other-7B", l.Pick(12000)!.Name);     // slow: a smaller one, never a larger one
            Assert.NotNull(l.Pick(0)); Assert.Null(new ModelLibrary(() => []).Pick(9999));
        }
        finally { Directory.Delete(root, true); }
    }
}
