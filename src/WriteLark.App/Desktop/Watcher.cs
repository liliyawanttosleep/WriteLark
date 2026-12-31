using System.Collections.Concurrent;
using System.Windows;
using WriteLark.App.Services;
using WriteLark.Contracts;
using WriteLark.Core;

namespace WriteLark.App.Desktop;

/// <summary>
/// Follows the text field in front: reads it, has it checked and tells the overlay what to draw. One thread does all the
/// talking to other programs, so nothing here can hold up the user interface. While nobody types it nearly sleeps.
/// </summary>
public sealed class Watcher : IDisposable
{
    private readonly Engine _engine; private readonly Overlay _ui; private readonly bool _trial;
    private readonly BlockingCollection<Action> _queue = new(); private readonly Thread _thread;
    private ITarget? _target; private nint _front, _focus; private long _resolved, _typed, _checkAt, _completeAt, _moved; private uint _input;
    private Snapshot? _snap; private string _peek = ""; private bool _placed, _busy; private List<Issue> _issues = []; private List<Place> _places = []; private CheckResult? _result;
    private CancellationTokenSource _checking = new(), _completing = new(); private string _ghost = ""; private int _over = -1; private long _overSince, _left; private int _failed;
    private volatile bool _stop;
    public sealed record Place(Issue Issue, IReadOnlyList<Rect> Rects);

    /// <summary>In a trial copy: the window to follow, because the invisible desktop has no foreground window.</summary>
    public nint Trial { get; set; }
    public Func<nint, string, ITarget?>? TrialOpen { get; set; }

    public Watcher(Engine engine, Overlay ui, bool trial)
    {
        (_engine, _ui, _trial) = (engine, ui, trial); ui.Accepted = (i, f) => Post(() => Accept(i, f)); ui.Ignored = i => Post(() => Ignore(i)); ui.Learned = i => Post(() => { _engine.Learn(i.Original); Forget(x => Same(x, i), i.Start); });
        ui.PanelAsked = () => Post(OpenPanel); ui.OffAsked = () => Post(() => { if (_target is { } t) _engine.SetOff("app:" + t.App, true); }); ui.GhostKey = accept => Post(() => GhostKey(accept));
        engine.Refresh += () => { if (!_stop) Post(() => _checkAt = Now); };
        _thread = new Thread(Loop) { IsBackground = true, Name = "watcher", Priority = ThreadPriority.BelowNormal }; _thread.SetApartmentState(ApartmentState.MTA); _thread.Start();
    }

    private static long Now => Environment.TickCount64;
    private void Post(Action a) { try { _queue.Add(a); } catch (InvalidOperationException) { } }
    public Task<T> Ask<T>(Func<T> f) { var t = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously); Post(() => { try { t.SetResult(f()); } catch (Exception e) { t.SetException(e); } }); return t.Task; }

    private void Loop()
    {
        var wait = 200;
        while (!_stop)
        {
            try
            {
                if (_queue.TryTake(out var act, wait)) { act(); while (_queue.TryTake(out act)) act(); }
                if (_stop) break; var clock = System.Diagnostics.Stopwatch.StartNew(); wait = Step(); wait = Math.Max(wait, (int)clock.ElapsedMilliseconds * 5);          // a slow program is asked less often
            }
            catch (Exception e) when (AppTarget.Gone(e) || WordTarget.IsBusy(e) || e is TaskCanceledException) { AppLog.Error("watcher", e); Drop(); wait = 500; }
        }
        Drop();
    }

    private int Step()
    {
        if (_engine.Paused || !_engine.Settings.Current.Live) { Drop(); return 600; }
        Resolve(); if (_target is null) return 250;
        var context = Context(); if (!_engine.Active(context)) { Hide(); _issues = []; _snap = null; _peek = ""; return 600; }
        var input = Native.LastInputTime(); var pending = !_placed || _checkAt > 0 || _completeAt > 0 || _busy;
        if (input == _input && !pending && !_trial && Now - _moved > 1500) return 250; _input = input;
        var peek = _target.Peek(); if (peek is null) { Drop(); return 200; } if (peek.Length == 0) { Hide(); _placed = false; return 300; }
        if (peek != _peek)
        {
            _peek = peek; _moved = Now; var s = _target.Read(); if (s is null) { Hide(); _placed = false; _peek = ""; return Math.Min(1500, _failed++ * 150 + 150); } _failed = 0;
            if (_snap?.Text != s.Text) Changed(s); else { if (_ghost.Length > 0) SetGhost(""); _ui.Clear(); }
            _snap = s; _placed = false; return _ghost.Length > 0 ? 40 : 70;
        }
        if (_checkAt > 0 && Now >= _checkAt) { _checkAt = 0; _ = CheckAsync(_snap!, context); }
        if (_completeAt > 0 && Now >= _completeAt) { _completeAt = 0; _ = CompleteAsync(_snap!, context); }
        if (!_placed || _typed > 0 && Now - _typed > 1250) { if (Now - _typed > 1250) _typed = 0; PlaceAll(); }
        Hover(); return _ghost.Length > 0 ? 40 : 90;
    }

    private void Resolve()
    {
        var front = _trial ? Trial : Native.GetForegroundWindow(); var focus = front == 0 ? 0 : Native.FocusOf(front); if (_trial && focus == 0) focus = Native.Child(front, "_WwG");
        if (_target is not null && front == _front && focus == _focus && (_target is WordTarget || Now - _resolved < 1500)) return;
        if (_target is null && front == _front && focus == _focus && Now - _resolved < 900) return;
        var same = front == _front; (_front, _focus, _resolved) = (front, focus, Now); if (front == 0 || Native.IsIconic(front)) { Drop(); return; }
        Native.GetWindowThreadProcessId(front, out var pid); if (pid == Environment.ProcessId) { if (!_ui.Owns(front)) Drop(); return; }
        var s = _engine.Settings.Current; ITarget? next = null;
        if (Native.ClassOf(focus) == "_WwG") { if (s.InWord) next = WordTarget.Open(front, focus); }
        else if (_trial) next = TrialOpen?.Invoke(front, AppTarget.NameOf(pid));
        else if (s.InApps && AppTarget.NameOf(pid) is var app && AppTarget.Allowed(app)) next = AppTarget.Open(front, app);
        if (next is null) { Drop(); return; }
        if (same && _target?.DocId == next.DocId) { next.Dispose(); return; }
        Drop(); _target = next;
    }

    private FieldContext Context() => new(App: _target!.App, Title: Native.TitleOf(_target.Window), DocId: _target.DocId, Caret: Math.Max(0, _snap?.Caret ?? 0));

    private void Drop()
    {
        if (_target is null && _snap is null) return; _checking.Cancel(); _completing.Cancel(); Hide(); _target?.Dispose(); _target = null; _snap = null; _peek = ""; _issues = []; _result = null; _checkAt = _completeAt = 0;
    }
    private void Hide() { SetGhost(""); _places = []; _over = -1; _ui.Hide(); }

    private void Changed(Snapshot s)
    {
        var first = _snap is null; if (!first) { _issues = Edits.Shift(_issues, _snap!.Text, s.Text); _typed = Now; }
        SetGhost(""); _ui.CloseCard(); _checking.Cancel(); _completing.Cancel(); _checkAt = Now + (first ? 0 : 280); _completeAt = first ? 0 : Now + 330;
    }

    private async Task CheckAsync(Snapshot s, FieldContext c)
    {
        _checking = new(); var ct = _checking.Token; if (!TextTools.HasEnglish(s.Text)) { _issues = []; _result = null; _placed = false; return; }
        _busy = true;
        try
        {
            for (var turn = 0; turn < 400; turn++)
            {
                var deep = turn > 0; if (deep && !_engine.Settings.Current.Deep) break; var r = await Task.Run(() => _engine.CheckAsync(s.Text, c, deep, ct), ct).ConfigureAwait(false);
                var done = await Ask(() =>
                {
                    if (ct.IsCancellationRequested || _snap?.Text != s.Text) return true;
                    _issues = deep && !r.More || !r.DeepAvailable ? [.. r.Issues] : [.. r.Issues, .. _issues.Where(o => o.Source == "model" && o.End <= s.Text.Length && s.Text.Substring(o.Start, o.Length) == o.Original && !r.Issues.Any(o.Overlaps))];
                    _result = r; _placed = false;
                    // The thorough look may know a better first choice for the card that is open.
                    if (_ui.CardIssue is { } shown && _issues.FirstOrDefault(i => i.Start == shown.Start && i.Original == shown.Original) is { Fixes.Count: > 0 } better && (shown.Fixes.Count == 0 || better.Fixes[0] != shown.Fixes[0])) { PlaceAll(); var k = _places.FindIndex(p => p.Issue.Start == better.Start); if (k >= 0) Open(k); }
                    return !r.DeepAvailable || deep && !r.More;
                }).ConfigureAwait(false);
                if (done) break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { AppLog.Error("desktop check", e); }
        finally { _busy = false; }
    }

    private async Task CompleteAsync(Snapshot s, FieldContext c)
    {
        if (s.Caret < 1 || s.Selected > 0 || s.Caret < s.Text.Length && s.Text[s.Caret] is not ('\n' or '\r')) return; _completing = new(); var ct = _completing.Token;
        try
        {
            var more = await Task.Run(() => _engine.CompleteAsync(s.Text[..s.Caret].Replace("\r\n", "\n").Replace('\r', '\n'), c, ct), ct).ConfigureAwait(false); if (more.Length == 0) return;
            await Ask(() => { if (!ct.IsCancellationRequested && ReferenceEquals(_snap, s)) SetGhost(more); return 0; }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { AppLog.Error("desktop completion", e); }
    }

    private void SetGhost(string text)
    {
        if (text == _ghost) return; _ghost = text; if (text.Length == 0) { _ui.HideGhost(); return; }
        if (_target is not { } t || _snap is not { } s || t.Rects(s, s.Caret, 0) is not [var at, ..]) { _ghost = ""; return; }
        var (font, size) = t.FontAtCaret(); if (!_ui.ShowGhost(text, at, t.Bounds, font, size)) _ghost = "";
    }

    private void GhostKey(bool accept)
    {
        var g = _ghost; var s = _snap; var valid = g.Length > 0 && s is not null && _target is not null && (_trial || Native.GetForegroundWindow() == _target.Window) && _target.Peek() == _peek; SetGhost("");
        if (valid && !accept) return;
        if (valid && _target!.Insert(s!, g)) return;
        if (!_trial) Native.Press(accept ? 0x09 : 0x1B);          // too late or another window: the key belongs to the program
    }

    private void PlaceAll()
    {
        _placed = true; if (_target is not { } t || _snap is not { } s) return; var typing = _typed > 0; var places = new List<Place>();
        foreach (var i in _issues.OrderBy(i => i.Start).Take(120))
        {
            if (typing && s.Caret >= i.Start && s.Caret <= i.End || i.End > s.Text.Length) continue;
            if (t.Rects(s, i.Start, Math.Max(1, Math.Min(i.Length, s.Text.Length - i.Start))) is { Count: > 0 } r) places.Add(new(i, r));
        }
        _places = places; _ui.Show(t.Bounds, places, _issues.Count, _result, TextTools.HasEnglish(s.Text) && (t is WordTarget || _issues.Count > 0));
    }

    private void Hover()
    {
        if (_trial || !Native.GetCursorPos(out var p)) return; var at = new Point(p.X, p.Y);
        var k = _places.FindIndex(x => x.Rects.Any(r => at.X >= r.Left - 1 && at.X <= r.Right + 1 && at.Y >= r.Top && at.Y <= r.Bottom + 4));
        if (_ui.CardAt is { } card) { card.Inflate(8, 12); if (k < 0 && !card.Contains(at)) { if (_left == 0) _left = Now; else if (Now - _left > 350) { _left = 0; _ui.CloseCard(); } } else _left = 0; if (card.Contains(at)) return; }
        if (k < 0 || Native.GetAsyncKeyState(1) < 0) { _over = -1; return; }
        if (_over != k) { _over = k; _overSince = Now; return; }
        if (Now - _overSince > 110 && _ui.CardIssue?.Start != _places[k].Issue.Start) Open(k);
    }
    private void Open(int k) { var i = _places[k].Issue; var at = _issues.OrderBy(x => x.Start).ToList().FindIndex(x => x.Start == i.Start); _ui.OpenCard(i, _places[k].Rects[0], _issues.Count > 1 ? $"{at + 1} / {_issues.Count}" : ""); }

    private void Accept(Issue i, Fix f)
    {
        if (_target is not { } t || t.Read() is not { } s) return; var start = i.Start;
        if (start + i.Length > s.Text.Length || s.Text.Substring(start, i.Length) != i.Original) { start = s.Text.IndexOf(i.Original, Math.Max(0, Math.Min(start - 40, s.Text.Length)), StringComparison.Ordinal); if (start < 0 || Math.Abs(start - i.Start) > 80) { _ui.CloseCard(); return; } }
        if (!t.Apply(s, [new Edit(start, i.Length, i.Original, f.Text)])) { _ui.CloseCard(); _placed = false; return; }
        _issues.RemoveAll(x => x.Start == i.Start); if (t.Peek() is not { Length: > 0 } p || t.Read() is not { } now) return; _snap ??= s; _issues = Edits.Shift(_issues, s.Text, now.Text); (_peek, _snap) = (p, now); _typed = 0; _checkAt = Now + 200; Next(start);
    }
    private void Next(int from) { PlaceAll(); var k = _places.FindIndex(x => x.Issue.Start >= from); if (k >= 0) Open(k); else _ui.CloseCard(); }
    private static bool Same(Issue a, Issue b) => a.Original.Equals(b.Original, StringComparison.OrdinalIgnoreCase) && (b.Kind == IssueKind.Spelling || a.Rule == b.Rule);
    private void Ignore(Issue i) { if (_target is { } t) _engine.Checker.Skips.Ignore(t.DocId, i.Original, i.Rule, i.Kind == IssueKind.Spelling); Forget(x => Same(x, i), i.Start); }
    private void Forget(Predicate<Issue> gone, int from) { _issues.RemoveAll(gone); Next(from); }

    /// <summary>The panel keeps the field for as long as it is open, so that the text can go back to its place.</summary>
    private void OpenPanel()
    {
        if (_target is not { } t || t.ReadForPanel() is not { } s || !TextTools.HasEnglish(s.Text)) return; var c = Context(); Hide(); (_target, _snap, _peek, _issues) = (null, null, "", []); _resolved = Now;
        _ui.OpenPanel(s.Text, c, async text =>
        {
            var line = s.Text.Contains("\r\n") ? "\r\n" : s.Text.Contains('\r') ? "\r" : "\n"; text = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", line); if (text == s.Text) return true;
            if (!_trial) { Native.SetForegroundWindow(t.Window); await Task.Delay(120); }
            return await Ask(() => t.Apply(s, Edits.Diff(s.Text, text)));
        }, () => Post(t.Dispose));
    }

    /// <summary>True if there was selected text in a field that can be read directly.</summary>
    public async Task<bool> PanelForSelectionAsync() => await Ask(() => { if (_target is null || _target.Read() is not { Selected: > 1 }) return false; OpenPanel(); return true; }).ConfigureAwait(true);

    /// <summary>The panel for the field in use, if there is one with English text.</summary>
    public Task<bool> PanelAsync() => Ask(() => { if (_target?.ReadForPanel() is not { } s || !TextTools.HasEnglish(s.Text)) return false; OpenPanel(); return true; });

    public Task<object> TrialState() => Ask<object>(() => new { target = _target?.GetType().Name, app = _target?.App, text = _snap?.Text, caret = _snap?.Caret, issues = _issues.OrderBy(i => i.Start), places = _places.Select(p => new { p.Issue.Original, rects = p.Rects.Select(r => $"{r.X:F0},{r.Y:F0} {r.Width:F0}x{r.Height:F0}") }), ghost = _ghost, tone = _result?.Tone, bounds = _target?.Bounds.ToString(), card = _ui.CardIssue?.Original, busy = _busy, model = _engine.Local.State.ToString(), slow = _engine.Local.TooSlowForTyping, recent = _engine.Local.Recent });
    public void TrialOpenCard(int k) => Post(() => { if (k < _places.Count) Open(k); });
    public void TrialGhost(bool accept) => Post(() => GhostKey(accept));
    public void TrialPanel() => Post(OpenPanel);

    public void Dispose() { _stop = true; Post(() => { }); _thread.Join(1500); }
}
