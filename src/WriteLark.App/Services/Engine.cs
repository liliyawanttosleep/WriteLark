using System.Collections.Concurrent;
using WriteLark.Ai;
using WriteLark.Contracts;
using WriteLark.Core;

namespace WriteLark.App.Services;

/// <summary>What the editor, the browser, Word and other programs all use: one set of rules, one dictionary, one model.</summary>
public sealed class Engine : IAsyncDisposable
{
    private readonly HarperClient _harper;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _running = new();
    public SettingsStore Settings { get; }
    public AppPaths Paths { get; }
    public WordBook Book { get; }
    public Checker Checker { get; }
    public LocalModel Local { get; }
    public Assistant Assistant { get; }
    public Cloud Cloud { get; } = new();
    public ModelStore Models { get; }
    /// <summary>Until the program ends or the user resumes; not saved, so that nobody wonders next week why nothing happens.</summary>
    public bool Paused { get; private set; }
    /// <summary>What was decided for the text checked last; shown next to the slider.</summary>
    public Tone? LastTone { get; private set; }
    /// <summary>Tone, words or a pause changed: open texts should be checked again.</summary>
    public event Action? Refresh;

    public Engine(AppPaths paths, SettingsStore settings)
    {
        (Paths, Settings) = (paths, settings);
        _harper = new HarperClient(paths.Harper, ChildProcesses.Add);
        Book = new WordBook(paths.Dictionary);
        Models = new ModelStore(paths, settings);
        Local = new LocalModel(paths.Llama, () => Models.File) { Shared = App.IsTrial && Environment.GetEnvironmentVariable("WRITELARK_TRIAL_MODEL") is { Length: > 0 } at && at.StartsWith("http://127.0.0.1:", StringComparison.Ordinal) ? at : null, Enabled = settings.Current.Deep || settings.Current.Completion, IdleMinutes = settings.Current.ModelIdleMinutes, Choose = Models.Choose, Unfit = Models.Library.Avoid };
        Checker = new Checker(_harper, Book, new SkipTracker(), Local, File.ReadAllText(paths.ExtraWords).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) { Personal = Words(settings.Current) };
        Assistant = new Assistant(Local, Cloud, settings.Cloud) { MayFallBack = () => settings.Current.UsedSource == AiSource.Auto, Corrector = CorrectAsync, Kept = (doc, word) => Checker!.Skips.IsKept(doc, word) };
        settings.Changed += (a, b) =>
        {
            Local.Enabled = b.Deep || b.Completion; Local.IdleMinutes = b.ModelIdleMinutes;
            if (!ReferenceEquals(a.Words, b.Words)) Checker.Personal = Words(b);
            if ((a.ModelPath, a.ModelFolder) != (b.ModelPath, b.ModelFolder)) _ = Local.StopAsync();
            if ((a.Source, a.ApiUrl, a.ApiKey, a.ApiModel) != (b.Source, b.ApiUrl, b.ApiKey, b.ApiModel)) Assistant!.TryServiceAgain();
            if ((a.Mode, a.Level, a.Citation, a.Section, a.Live, a.Deep) != (b.Mode, b.Level, b.Citation, b.Section, b.Live, b.Deep) || !ReferenceEquals(a.Words, b.Words) || !ReferenceEquals(a.Locks, b.Locks) || !ReferenceEquals(a.OffAt, b.OffAt)) Refresh?.Invoke();
        };
        Local.StateChanged += () => { if (Local.State == LocalState.Ready) Refresh?.Invoke(); else if (Local.State == LocalState.Failed) AppLog.Note("model did not start: " + Local.Failure); };
    }

    private static HashSet<string> Words(AppSettings s) => new(s.Words, StringComparer.OrdinalIgnoreCase);
    public void SetPaused(bool on) { if (Paused == on) return; Paused = on; Refresh?.Invoke(); }

    /// <summary>The name under which a site or program is remembered: "mail.google.com", "app:WINWORD".</summary>
    public static string PlaceOf(FieldContext c) => c.Host.Length > 0 ? c.Host.Split('/')[0].ToLowerInvariant() : c.App.Length > 0 ? "app:" + c.App : "";
    public bool IsOffAt(FieldContext c) => Settings.Current.OffAt.Contains(PlaceOf(c), StringComparer.OrdinalIgnoreCase);
    public bool Active(FieldContext c) => !Paused && Settings.Current.Live && !IsOffAt(c);

    /// <summary>The user's choice for this place, else their choice for everything, else the guess.</summary>
    public Tone ToneFor(string text, FieldContext c)
    {
        var s = Settings.Current; var guess = SceneDetector.Detect(text, c); var place = PlaceOf(c);
        var here = place.Length > 0 && s.Locks.TryGetValue(place, out var l) ? l : null;
        var mode = here?.Mode ?? s.Mode; var level = here?.Level ?? s.Level;
        var tone = mode is null && level is null ? guess
            : new Tone(mode ?? guess.Mode, level ?? (mode is null || mode == guess.Mode ? guess.Level : Modes.DefaultLevel(mode.Value)), false, here is not null ? "你为这里固定的" : "你选择的", guess.Section);
        return tone.Mode == WritingMode.Academic ? tone with { Citation = s.Citation, Section = s.Section.Length > 0 ? s.Section : tone.Section } : tone;
    }

    /// <summary>What "correct everything" would make of a text, without the words that the user wants to keep in this document.</summary>
    private async Task<string> CorrectAsync(string text, string doc, CancellationToken ct)
    {
        CheckResult r; var turns = 0; var own = new FieldContext(DocId: "rewrite" + text.GetHashCode()); var tone = new Tone(WritingMode.General, 50);
        do r = await Checker.CheckAsync(text, own, tone, true, ct).ConfigureAwait(false); while (r.More && ++turns < 200);
        return Edits.Apply(text, r.Issues.Where(i => i.Kind != IssueKind.Style && !i.Unsure && i.Fixes.Count > 0 && !Checker.Skips.IsSkipped(doc, i)).Select(i => new Edit(i.Start, i.Length, i.Original, i.Fixes[0].Text)));
    }

    /// <summary>A newer check of the same field ends the older one, so that fast typing never queues up work.</summary>
    public async Task<CheckResult> CheckAsync(string text, FieldContext c, bool deep, CancellationToken ct)
    {
        var tone = ToneFor(text, c); if (c.DocId != "warm") LastTone = tone; var wantDeep = deep && Settings.Current.Deep;
        if (Settings.Current.Deep || Settings.Current.Completion) Local.Wake();
        var key = c.DocId + "\n" + c.Scope; using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _running.AddOrUpdate(key, stop, (_, old) => { try { old.Cancel(); } catch (ObjectDisposedException) { } return stop; });
        try { return await Checker.CheckAsync(text, c, tone, wantDeep, stop.Token).ConfigureAwait(false); }
        finally { _running.TryRemove(new KeyValuePair<string, CancellationTokenSource>(key, stop)); }
    }

    /// <summary>The model is still being loaded: ask again in a moment.</summary>
    public bool CompletionLater => Settings.Current.Completion && Local.Installed && Local.State is (LocalState.Off or LocalState.Loading);

    public async Task<string> CompleteAsync(string before, FieldContext c, CancellationToken ct)
    {
        if (!Settings.Current.Completion || !Active(c)) return "";
        Local.Wake(); for (var n = 0; n < 40 && CompletionLater; n++) await Task.Delay(200, ct).ConfigureAwait(false);       // loading after a start or a long pause
        return await Assistant.CompleteAsync(before, c.Nearby, ToneFor(before, c), ct).ConfigureAwait(false);
    }

    public void Learn(string word) { word = word.Trim(); if (word.Length is > 0 and < 60) Settings.Update(s => s.Words.Contains(word, StringComparer.OrdinalIgnoreCase) ? s : s with { Words = [.. s.Words, word] }); }

    public void SetTone(string? place, WritingMode? mode, int? level) => Settings.Update(s =>
    {
        if (level is { } l) level = Math.Clamp(l, 0, 100);
        if (string.IsNullOrEmpty(place)) return s with { Mode = mode, Level = level };
        var locks = new Dictionary<string, ToneLock>(s.Locks); if (mode is null && level is null) locks.Remove(place); else locks[place] = new(mode, level);
        return s with { Locks = locks };
    });

    public void SetOff(string place, bool off) { if (place.Length > 0) Settings.Update(s => s with { OffAt = off ? [.. s.OffAt.Where(p => !p.Equals(place, StringComparison.OrdinalIgnoreCase)), place] : s.OffAt.Where(p => !p.Equals(place, StringComparison.OrdinalIgnoreCase)).ToList() }); }

    public async ValueTask DisposeAsync() { await Local.DisposeAsync().ConfigureAwait(false); await _harper.DisposeAsync().ConfigureAwait(false); Book.Dispose(); }
}
