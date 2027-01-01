using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WriteLark.Ai;

/// <summary>A language model file on this computer. Score: how well it did in our own tests (0 = not tested).</summary>
public sealed record ModelFile(string Path, string Name, string Architecture, double Billions, long Bytes, int Score)
{
    /// <summary>Graphics memory with the context the program uses, in MiB. Measured: 8B Q4 = 7050.</summary>
    public int Needs => (int)(Bytes / 1048576.0 * 1.1 + 1700);
}

/// <summary>Finds the models that are already on this computer (own folder, LM Studio, Ollama) and picks the best one that fits into the graphics memory now.</summary>
public sealed class ModelLibrary(Func<IEnumerable<string>> folders, Func<string?>? ollama = null)
{
    private static readonly ConcurrentDictionary<(string, long, DateTime), ModelFile?> Seen = new();
    private readonly ConcurrentDictionary<string, long> _avoid = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<ModelFile> _found = []; private long _at = -1;

    /// <summary>Results of tools/compare_models.py and the sentence tests; see docs/MODELS.md.</summary>
    private static readonly (string Name, int Score)[] Tested = [("qwen3-4b", 90), ("qwen3-8b", 70), ("qwen3.5-9b", 50), ("gemma-4-12b", 45), ("qwen3.5-4b", 40)];

    /// <summary>What was found; looked up again after a minute.</summary>
    public IReadOnlyList<ModelFile> Found { get { if (_at < 0) Refresh(); else if (Environment.TickCount64 - _at > 60_000) { _at = Environment.TickCount64; _ = Task.Run(Refresh); } return _found; } }

    public IReadOnlyList<ModelFile> Refresh()
    {
        var files = folders().Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(Ggufs).Select(p => (Path: p, Name: System.IO.Path.GetFileNameWithoutExtension(p)));
        if (ollama?.Invoke() is { } o) files = files.Concat(Ollama(o));
        var list = new List<ModelFile>();
        foreach (var (path, name) in files) if (Read(path, name) is { } m && !list.Any(x => x.Bytes == m.Bytes && x.Name == m.Name)) list.Add(m);
        _at = Environment.TickCount64; return _found = [.. list.OrderByDescending(m => m.Score).ThenByDescending(m => m.Billions)];
    }

    private static IEnumerable<string> Ggufs(string folder)
    {
        try { return Directory.Exists(folder) ? [.. Directory.EnumerateFiles(folder, "*.gguf", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true })] : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Ollama keeps models as blobs without a name; its manifests say which is which.</summary>
    private static IEnumerable<(string, string)> Ollama(string root)
    {
        var list = new List<(string, string)>(); var manifests = System.IO.Path.Combine(root, "manifests"); if (!Directory.Exists(manifests)) return list;
        foreach (var f in Directory.EnumerateFiles(manifests, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
        {
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllText(f));
                foreach (var l in json.RootElement.GetProperty("layers").EnumerateArray())
                    if (l.GetProperty("mediaType").GetString() == "application/vnd.ollama.image.model") { var blob = System.IO.Path.Combine(root, "blobs", l.GetProperty("digest").GetString()!.Replace(':', '-')); if (File.Exists(blob)) list.Add((blob, System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(f)) + "-" + System.IO.Path.GetFileName(f))); }
            }
            catch (Exception e) when (e is IOException or JsonException or KeyNotFoundException or InvalidOperationException or UnauthorizedAccessException) { }
        }
        return list;
    }

    /// <summary>null for files that cannot write: picture parts, embeddings, unfinished downloads, models without a chat format.</summary>
    public static ModelFile? Read(string path, string name)
    {
        try { var i = new FileInfo(path); return Seen.GetOrAdd((path, i.Length, i.LastWriteTimeUtc), _ => Parse(path, name, i.Length)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static ModelFile? Parse(string path, string name, long bytes)
    {
        if (Regex.IsMatch(name, @"mmproj|embed|rerank|draft|-of-\d{5}$", RegexOptions.IgnoreCase)) return null;
        try
        {
            using var r = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20));
            if (r.ReadUInt32() != 0x46554747 || r.ReadUInt32() is < 2 or > 3) return null; r.ReadUInt64(); var count = r.ReadUInt64(); var text = new Dictionary<string, string>();
            for (ulong k = 0; k < count && k < 5000; k++)
            {
                var key = Str(); var type = r.ReadUInt32();
                if (type == 8) { var v = Str(); if (key.StartsWith("general.", StringComparison.Ordinal) || key == "tokenizer.chat_template") text[key] = v; } else Skip(type);
            }
            var arch = text.GetValueOrDefault("general.architecture", ""); if (text.GetValueOrDefault("general.type", "model") != "model" || !text.ContainsKey("tokenizer.chat_template") || Regex.IsMatch(arch, "bert|clip|t5|whisper|embed|diffusion", RegexOptions.IgnoreCase)) return null;
            var size = Regex.Match(name + " " + text.GetValueOrDefault("general.size_label", ""), @"(?<![\d.])(\d+(?:\.\d+)?)\s*B\b|(?<![\d.])(\d+(?:\.\d+)?)b(?=[-_.])", RegexOptions.IgnoreCase);
            var billions = size.Success ? double.Parse(size.Groups[1].Success ? size.Groups[1].Value : size.Groups[2].Value, CultureInfo.InvariantCulture) : bytes / 6.2e8;
            return new ModelFile(path, name, arch, billions, bytes, Tested.Where(t => name.Contains(t.Name, StringComparison.OrdinalIgnoreCase)).Select(t => t.Score).FirstOrDefault());

            string Str() { var n = r.ReadUInt64(); if (n > 50_000_000) throw new InvalidDataException(); return Encoding.UTF8.GetString(r.ReadBytes((int)n)); }
            void Skip(uint t)
            {
                if (t == 9) { var of = r.ReadUInt32(); var n = r.ReadUInt64(); if (n > 50_000_000) throw new InvalidDataException(); if (of is not (8 or 9)) { r.BaseStream.Seek((long)n * Width(of), SeekOrigin.Current); return; } for (ulong k = 0; k < n; k++) if (of == 8) { var l = r.ReadUInt64(); if (l > 50_000_000) throw new InvalidDataException(); r.BaseStream.Seek((long)l, SeekOrigin.Current); } else Skip(of); }
                else if (t == 8) Str(); else r.BaseStream.Seek(Width(t), SeekOrigin.Current);
            }
            static int Width(uint t) => t switch { 0 or 1 or 7 => 1, 2 or 3 => 2, 4 or 5 or 6 => 4, 10 or 11 or 12 => 8, _ => throw new InvalidDataException() };
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A model that did not start or was too slow: for half an hour only smaller ones get a turn.</summary>
    public void Avoid(string path) => _avoid[path] = Environment.TickCount64;

    /// <summary>Tested models first, the best that fits. A model nobody tested only when there is no other; nothing above 15 billion, which would be slow to answer.</summary>
    public ModelFile? Pick(int freeMiB)
    {
        var now = Environment.TickCount64; var all = Found; var limit = all.Where(m => _avoid.TryGetValue(m.Path, out var t) && now - t < 30 * 60_000).Select(m => m.Needs).DefaultIfEmpty(int.MaxValue).Min(); var open = all.Where(m => m.Needs < limit).ToList(); if (open.Count == 0) return all.MinBy(m => m.Needs);
        return open.Where(m => m.Needs <= freeMiB && m.Billions <= 15).MaxBy(m => (m.Score, m.Billions)) ?? open.OrderBy(m => m.Score == 0).ThenBy(m => m.Needs).FirstOrDefault();
    }

    /// <summary>Free memory of the first graphics card in MiB; 0 if there is none or nobody knows.</summary>
    public static int FreeMemory(string server)
    {
        var free = Regex.Matches(Run(server, "--list-devices"), @"\((\d+) MiB, (\d+) MiB free\)").Select(m => int.Parse(m.Groups[2].Value)).FirstOrDefault();
        // The graphics interface does not count what other programs hold; the driver of NVIDIA cards does.
        if (int.TryParse(Run(System.IO.Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"), "--query-gpu=memory.free --format=csv,noheader,nounits").Split('\n')[0].Trim(), out var real) && real > 0) free = free == 0 ? real : Math.Min(free, real);
        return free;
    }

    private static string Run(string exe, string arguments)
    {
        if (!File.Exists(exe)) return "";
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            var (a, b) = (p.StandardOutput.ReadToEndAsync(), p.StandardError.ReadToEndAsync()); if (!p.WaitForExit(6000)) { p.Kill(); return ""; } return a.Result + b.Result;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or AggregateException) { return ""; }
    }
}
