using System.Text;

namespace WriteLark.Core;

/// <summary>A text file on loan: written back with the encoding and line ends it came with, and never over somebody else's newer version.</summary>
public sealed class TextFile
{
    public string Path { get; } public string Text { get; } public string Shown { get; set; } = "";
    private readonly Encoding _encoding; private readonly bool _crlf; private DateTime _at;
    private TextFile(string path, string text, Encoding encoding) { (Path, Text, _encoding, _crlf, _at) = (path, text.Replace("\r\n", "\n"), encoding, text.Contains("\r\n"), File.GetLastWriteTimeUtc(path)); }

    public static (TextFile? File, string Problem) Read(string path)
    {
        try
        {
            if (new FileInfo(path).Length > 2_000_000) return (null, "文件太大，请分成小一些的文件"); var b = File.ReadAllBytes(path);
            if (b is [0xFF, 0xFE, ..]) return (new(path, Encoding.Unicode.GetString(b, 2, b.Length - 2), Encoding.Unicode), "");
            if (b.Contains((byte)0)) return (null, "这不是文字文件");
            if (b is [0xEF, 0xBB, 0xBF, ..]) return (new(path, Encoding.UTF8.GetString(b, 3, b.Length - 3), new UTF8Encoding(true)), "");
            try { return (new(path, new UTF8Encoding(false, true).GetString(b), new UTF8Encoding(false)), ""); } catch (DecoderFallbackException) { }
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); var gbk = Encoding.GetEncoding(936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback); return (new(path, gbk.GetString(b), gbk), "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DecoderFallbackException) { return (null, "打不开这个文件"); }
    }

    /// <summary>"" when it worked.</summary>
    public string Write(string text)
    {
        try
        {
            if (!File.Exists(Path) || File.GetLastWriteTimeUtc(Path) != _at) return "这个文件在别处被改过或移走了，没有覆盖。请重新打开，或先复制这里的文字。";
            text = text.Replace("\r\n", "\n"); if (_crlf) text = text.Replace("\n", "\r\n"); var temp = Path + ".wl-tmp"; byte[] b; try { b = [.. _encoding.GetPreamble(), .. _encoding.GetBytes(text)]; } catch (EncoderFallbackException) { b = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray(); }
            File.WriteAllBytes(temp, b); File.Replace(temp, Path, null); _at = File.GetLastWriteTimeUtc(Path); return "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "没有保存成功：文件是只读的，或正被别的程序占用"; }
    }
}
