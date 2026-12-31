namespace WriteLark.App.Services;

/// <summary>Portable: everything the program writes is in "data" beside the exe, unless that folder is read-only.</summary>
public sealed class AppPaths
{
    public string Root { get; } = AppContext.BaseDirectory;
    public string Data { get; }
    public string Settings => Path.Combine(Data, "settings.json");
    public string Models => Path.Combine(Data, "models");
    public string Log => Path.Combine(Data, "log.txt");
    public string Harper => Path.Combine(Root, "engine", "harper-ls.exe");
    public string Llama => Path.Combine(Root, "engine", "llama", "llama-server.exe");
    public string Dictionary => Path.Combine(Root, "engine", "dict.db");
    public string ExtraWords => Path.Combine(Root, "engine", "extra-words.txt");
    public string Extension => Path.Combine(Root, "extension");
    public string Host => Path.Combine(Root, "WriteLarkHost.exe");

    public AppPaths(string? data)
    {
        Data = Path.GetFullPath(data ?? Path.Combine(Root, "data"));
        try { Directory.CreateDirectory(Data); var probe = Path.Combine(Data, ".probe"); File.WriteAllText(probe, ""); File.Delete(probe); }
        catch (Exception e) when (data is null && e is UnauthorizedAccessException or IOException)
        {
            Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WriteLark"); Directory.CreateDirectory(Data);
        }
    }
}

/// <summary>Short technical notes. Never what the user writes.</summary>
public static class AppLog
{
    private static readonly Lock Gate = new();
    public static string? File { get; set; }
    public static void Note(string text)
    {
        if (File is null) return;
        try { lock (Gate) { if (System.IO.File.Exists(File) && new FileInfo(File).Length > 500_000) System.IO.File.Move(File, File + ".old", true); System.IO.File.AppendAllText(File, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}\n"); } }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    public static void Error(string where, Exception e) => Note($"{where}: {e.GetType().Name} {(e.StackTrace ?? "").Split('\n').FirstOrDefault(l => l.Contains("WriteLark"))?.Trim()}");
}
