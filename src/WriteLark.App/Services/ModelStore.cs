using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using WriteLark.Ai;

namespace WriteLark.App.Services;

/// <summary>Finds the model file, or downloads the recommended one: resumable, from the main site or a mirror, always checked.</summary>
public sealed class ModelStore(AppPaths paths, SettingsStore settings)
{
    public const string FileName = "Qwen3-4B-Q4_K_M.gguf", Title = "Qwen3-4B（2.5 GB，Apache-2.0）";
    public const long Size = 2_497_280_256;
    private const string Sha256 = "7485fe6f11af29433bc51cab58009521f205840f5b4ae3a32fa7f92e8534fdf5";
    private static readonly string[] Sources = ["https://huggingface.co/Qwen/Qwen3-4B-GGUF/resolve/main/" + FileName, "https://hf-mirror.com/Qwen/Qwen3-4B-GGUF/resolve/main/" + FileName];
    private readonly SemaphoreSlim _one = new(1);

    public string Target => Path.Combine(paths.Models, FileName);
    public string? File => settings.Current.ModelPath is { Length: > 0 } own ? own : System.IO.File.Exists(Target) ? Target : null;

    public async Task DownloadAsync(UserAction _, IProgress<(long Done, string Note)> progress, CancellationToken ct)
    {
        await _one.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (System.IO.File.Exists(Target)) return;
            Directory.CreateDirectory(paths.Models);
            var part = Target + ".part"; Exception? last = null;
            if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(part))!).AvailableFreeSpace < Size - (System.IO.File.Exists(part) ? new FileInfo(part).Length : 0) + 200_000_000) throw new CloudException("磁盘空间不够，需要约 2.7 GB");
            using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            foreach (var url in Sources)
            {
                try { await FetchAsync(http, url, part, progress, ct).ConfigureAwait(false); last = null; break; }
                catch (Exception e) when (e is HttpRequestException or IOException or TimeoutException) { last = e; progress.Report((System.IO.File.Exists(part) ? new FileInfo(part).Length : 0, "换用镜像站…")); }
            }
            if (last is not null) throw new CloudException("下载中断，稍后可以接着下", last);
            progress.Report((Size, "正在校验…"));
            string hash; await using (var f = System.IO.File.OpenRead(part)) hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(f, ct).ConfigureAwait(false));
            if (hash != Sha256) { System.IO.File.Delete(part); throw new CloudException("文件校验不通过，已删除，请重新下载"); }
            System.IO.File.Move(part, Target, true);
        }
        finally { _one.Release(); }
    }

    private static async Task FetchAsync(HttpClient http, string url, string part, IProgress<(long, string)> progress, CancellationToken ct)
    {
        await using var file = new FileStream(part, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
        if (file.Length > Size) file.SetLength(0);
        file.Seek(0, SeekOrigin.End); if (file.Length == Size) return;
        using var request = new HttpRequestMessage(HttpMethod.Get, url); if (file.Length > 0) request.Headers.Range = new(file.Length, null);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.StatusCode != HttpStatusCode.PartialContent) file.SetLength(0);
        await using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false); var buffer = new byte[1 << 17]; var shown = 0L;
        while (true)
        {
            // A stalled connection must not hang for ever.
            using var slow = CancellationTokenSource.CreateLinkedTokenSource(ct); slow.CancelAfter(TimeSpan.FromSeconds(40)); int n;
            try { n = await body.ReadAsync(buffer, slow.Token).ConfigureAwait(false); } catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException(); }
            if (n == 0) break;
            await file.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
            if (Environment.TickCount64 - shown > 250) { shown = Environment.TickCount64; progress.Report((file.Length, "")); }
        }
        if (file.Length != Size) throw new IOException("incomplete");
    }
}
