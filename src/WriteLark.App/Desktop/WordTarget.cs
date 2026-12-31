using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using WriteLark.App.Services;
using WriteLark.Core;

namespace WriteLark.App.Desktop;

/// <summary>
/// Word through its own object model, without an add-in; also the message editor of classic Outlook, which is Word. Reads the
/// visible paragraphs. Every correction is one step in Word's undo list, keeps the format and obeys "Track Changes".
/// </summary>
public sealed class WordTarget : ITarget
{
    private const int MaxLength = 30_000;
    private dynamic _app, _window, _document; private readonly nint _pane;
    private int _probe = -1;
    public nint Window { get; }
    public string App => "WINWORD";
    public string DocId { get; }
    private WordTarget(nint window, nint pane, object native) { (Window, _pane) = (window, pane); _window = native; _app = _window.Application; _document = _window.Document; DocId = "word:" + (string)_document.FullName; }

    public static WordTarget? Open(nint window, nint pane)
    {
        try { return Native.ObjectModel(pane) is { } o ? new WordTarget(window, pane, o) : null; }
        catch (Exception e) when (IsBusy(e)) { return null; }
    }

    /// <summary>Word refuses calls while a dialog is open or a command runs; that is normal.</summary>
    internal static bool IsBusy(Exception e) => e is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or TargetInvocationException or InvalidOperationException or UnauthorizedAccessException;

    public Rect Bounds => Native.GetWindowRect(_pane, out var r) ? new Rect(r.Left, r.Top, Math.Max(0, r.Right - r.Left), Math.Max(0, r.Bottom - r.Top)) : Rect.Empty;

    public string? Peek()
    {
        if (!Native.IsWindow(_pane)) return null;
        try
        {
            dynamic s = _window.Selection; int start = s.Start, end = s.End, length = _document.Content.End; int text = ((string)(s.Paragraphs.First.Range.Text ?? "")).GetHashCode();
            if (_probe < 0 || _probe >= length - 1) _probe = Math.Max(0, Math.Min(start, length - 1)); var y = Point(_probe, _probe + 1); if (y.IsEmpty) { _probe = VisibleStart() ?? start; y = Point(_probe, _probe + 1); }
            return $"{start},{end},{length},{text},{y.X:F0},{y.Y:F0},{y.Height:F0},{Bounds}";
        }
        catch (Exception e) when (IsBusy(e)) { _probe = -1; return ""; }
    }

    private int? VisibleStart() { var b = Bounds; try { return (int)_window.RangeFromPoint((int)(b.X + b.Width / 2), (int)b.Y + 6).Start; } catch (Exception e) when (IsBusy(e)) { return null; } }
    private int? VisibleEnd() { var b = Bounds; try { return (int)_window.RangeFromPoint((int)(b.X + b.Width / 2), (int)b.Bottom - 6).End; } catch (Exception e) when (IsBusy(e)) { return null; } }

    public Snapshot? Read()
    {
        try
        {
            dynamic s = _window.Selection; int caret = s.Start, end = s.End, story = s.StoryType;
            dynamic here = s.Range; int a = here.Paragraphs.First.Range.Start, b = here.Paragraphs.Last.Range.End;
            if (story == 1 && VisibleStart() is { } va && VisibleEnd() is { } vb && vb >= va && vb - va < MaxLength)
            {
                // RangeFromPoint can miss lines beside an empty margin: go on while the neighbours are in sight.
                dynamic p1 = _document.Range(va, va).Paragraphs.First, p2 = _document.Range(vb, vb).Paragraphs.Last; var box = Bounds;
                for (var k = 0; k < 12; k++) { dynamic q = p1.Previous(1); if (q is null) break; int e = q.Range.End; var at = Point(e - 1, e); if (at.IsEmpty || at.Bottom < box.Top + 2) break; p1 = q; }
                for (var k = 0; k < 12; k++) { dynamic q = p2.Next(1); if (q is null) break; int b0 = q.Range.Start; var at = Point(b0, b0 + 1); if (at.IsEmpty || at.Top > box.Bottom - 2) break; p2 = q; }
                int pa = p1.Range.Start, pb = p2.Range.End; if (pb - pa < MaxLength) { _probe = Math.Max(va, pa); if (caret >= pa && caret <= pb) (a, b) = (pa, pb); else if (pa < b && pb > a) (a, b) = (Math.Min(a, pa), Math.Max(b, pb)); else (a, b) = (pa, pb); }
            }
            if (b - a > MaxLength) return null;
            dynamic r = here.Duplicate; r.SetRange(a, b); return Build(r, a, caret, end);
        }
        catch (Exception e) when (IsBusy(e)) { return null; }
    }

    public Snapshot? ReadForPanel()
    {
        try
        {
            dynamic s = _window.Selection; int a = s.Start, b = s.End; if (b - a > 1) { dynamic part = s.Range; return b - a > 150_000 ? null : Build(part, a, a, b); }
            dynamic all = _document.Content; int n = all.End; if (s.StoryType == 1 && n < MaxLength) return Build(all, 0, a, a); return Read();
        }
        catch (Exception e) when (IsBusy(e)) { return null; }
    }

    /// <summary>Text may have been added before it while the panel was open. The nearest equal text counts.</summary>
    public Snapshot? Again(Snapshot s)
    {
        if (s.Map is not { Length: > 0 } m || s.Text.Length == 0) return s;
        try
        {
            dynamic all = _document.Content; int n = all.End; if ((int)_window.Selection.StoryType != 1 || n > 400_000 || Build(all, 0, 0, 0) is not Snapshot { Map: { } map } whole) return null;
            int best = -1; for (var at = whole.Text.IndexOf(s.Text, StringComparison.Ordinal); at >= 0; at = whole.Text.IndexOf(s.Text, at + 1, StringComparison.Ordinal)) if (best < 0 || Math.Abs(map[at] - m[0]) < Math.Abs(map[best] - m[0])) best = at;
            return best < 0 ? null : new Snapshot(s.Text, 0, 0, map[best..(best + s.Text.Length)]);
        }
        catch (Exception e) when (IsBusy(e)) { return null; }
    }

    /// <summary>Clean text and, for each character, its position in the document. Field codes, deleted text and marks are left out.</summary>
    private static Snapshot? Build(dynamic r, int start, int caret, int end)
    {
        r.TextRetrievalMode.IncludeFieldCodes = false; r.TextRetrievalMode.IncludeHiddenText = true; string raw = r.Text ?? ""; int length = (int)r.End - (int)r.Start;
        var gone = new List<(int A, int B)>(); int changes = r.Revisions.Count; if (changes > 300) return null;
        for (var k = 1; k <= changes; k++) { dynamic v = r.Revisions.Item(k); if ((int)v.Type == 2) gone.Add(((int)v.Range.Start, (int)v.Range.End)); }
        // Links, citations and page numbers: the text shows the result, but the positions also count the hidden code before it.
        var codes = new List<(int A, int B)>(); int fields = r.Fields.Count; if (fields > 150) return null;
        for (var k = 1; k <= fields; k++) { dynamic f = r.Fields.Item(k); int a = (int)f.Code.Start - 1, b = (int)f.Code.End + 1; try { int ra = f.Result.Start, rb = f.Result.End; if (rb > ra || ra >= b) { codes.Add((a, ra)); codes.Add((rb, rb + 1)); continue; } } catch (Exception e) when (IsBusy(e)) { } codes.Add((a, b)); }
        Clean(raw, start, codes, gone, out var text, out var map, out var used); if (used == length) return Make(text, map);
        // Something here counts differently (an equation, a content control): leave out only the paragraphs that contain it.
        var sb = new StringBuilder(); var all = new List<int>(); int paragraphs = r.Paragraphs.Count; if (paragraphs > 80) return null;
        for (var k = 1; k <= paragraphs; k++)
        {
            dynamic p = r.Paragraphs.Item(k).Range; p.TextRetrievalMode.IncludeFieldCodes = false; p.TextRetrievalMode.IncludeHiddenText = true; int ps = p.Start;
            Clean((string)(p.Text ?? ""), ps, codes, gone, out var t, out var m, out var u); if (u == (int)p.End - ps) { sb.Append(t); all.AddRange(m); } else { sb.Append('\n'); all.Add(ps); }
        }
        return Make(sb.ToString(), all);

        Snapshot Make(string t, List<int> m) { var at = m.FindIndex(x => x >= caret); if (at < 0) at = caret >= start ? t.Length : -1; var to = m.FindIndex(x => x >= end); if (to < 0) to = t.Length; return new(t, at, Math.Max(0, to - at), [.. m]); }
    }

    /// <param name="codes">Positions that have no character in raw.</param>
    /// <param name="gone">Positions of deleted text that raw still shows.</param>
    internal static void Clean(string raw, int start, List<(int A, int B)> codes, List<(int A, int B)> gone, out string text, out List<int> map, out int used)
    {
        var sb = new StringBuilder(); map = []; var at = start;
        void Skip() { while (codes.FindIndex(c => at >= c.A && at < c.B) is >= 0 and var k) at = codes[k].B; }
        for (var k = 0; k < raw.Length; k++)
        {
            Skip(); var c = raw[k]; var here = at++; if (c is '\u0013' or '\u0014' or '\u0015') continue;
            if (c == '\r' && k + 1 < raw.Length && raw[k + 1] == '\a') k++;            // the end of a table cell: two characters, one position
            if (gone.Any(g => here >= g.A && here < g.B)) continue;
            var o = c switch { '\r' or '\v' or '\f' or '\u000e' or '\a' => '\n', '\u001e' => '-', '\u00a0' => ' ', '\u0001' => '\ufffc', _ => c };
            if (o < ' ' && o is not ('\n' or '\t')) continue;
            sb.Append(o); map.Add(here);
        }
        Skip(); text = sb.ToString(); used = at - start;
    }

    private Rect Point(int start, int end)
    {
        object[] a = [0, 0, 0, 0, (object)Range(start, end)]; var mods = new ParameterModifier(5); for (var k = 0; k < 4; k++) mods[k] = true;
        try { ((object)_window).GetType().InvokeMember("GetPoint", BindingFlags.InvokeMethod, null, (object)_window, a, [mods], null, null); }
        catch (TargetInvocationException) { return Rect.Empty; } catch (COMException) { return Rect.Empty; }
        return new Rect((int)a[0], (int)a[1], Math.Max(0, (int)a[2]), Math.Max(0, (int)a[3]));
    }
    /// <summary>In the part of the document (main text, footnote, header) where the user is.</summary>
    private dynamic Range(int start, int end) { dynamic r = _window.Selection.Range; if ((int)r.StoryType == 1) return _document.Range(start, end); r.SetRange(start, end); return r; }

    public IReadOnlyList<Rect> Rects(Snapshot s, int start, int length)
    {
        try
        {
            if (s.Map is not { Length: > 0 } m) return [];
            if (length == 0) { var last = start >= m.Length; var c = Point(last ? m[^1] + 1 : m[start], last ? m[^1] + 1 : m[start]); return c.IsEmpty || c.Height < 2 ? [] : [c]; }
            if (start + length > m.Length) return []; var whole = Point(m[start], m[start + length - 1] + 1); if (whole.IsEmpty || whole.Height < 2) return [];
            var first = Point(m[start], m[start] + 1); if (first.IsEmpty || whole.Height < first.Height * 1.6) return [whole];
            // More than one line: word by word.
            var lines = new List<Rect>(); var k = start;
            while (k < start + length) { var stop = s.Text.IndexOf(' ', k, start + length - k); stop = stop < 0 ? start + length : stop + 1; var r = Point(m[k], m[stop - 1] + 1); if (!r.IsEmpty) { if (lines.Count > 0 && Math.Abs(lines[^1].Top - r.Top) < r.Height / 2) lines[^1] = Rect.Union(lines[^1], r); else lines.Add(r); } k = stop; }
            return lines;
        }
        catch (Exception e) when (IsBusy(e)) { return []; }
    }

    public bool Apply(Snapshot s, IReadOnlyList<Edit> edits)
    {
        var open = false; var done = 0;
        try
        {
            _app.UndoRecord.StartCustomRecord("文雀修改"); open = true;
            foreach (var e in edits.OrderByDescending(e => e.Start))
            {
                if (s.Map is not { } m || e.Start + e.Length > m.Length || s.Text.Substring(e.Start, e.Length) != e.Old) continue;
                var a = e.Start < m.Length ? m[e.Start] : m.Length > 0 ? m[^1] + 1 : 0; var b = e.Length == 0 ? a : m[e.Start + e.Length - 1] + 1;
                dynamic r = Range(a, b); if (e.Length > 0 && b - a == e.Length) { Clean((string)(r.Text ?? ""), a, [], [], out var now, out _, out _); if (now != e.Old) continue; }   // changed meanwhile
                var text = e.Text.Replace("\r\n", "\r").Replace('\n', '\r');
                // Never replace a paragraph mark by itself: it carries the paragraph's format.
                var keepEnd = e.Old.EndsWith('\n') && text.EndsWith('\r'); if (keepEnd) { r.SetRange(a, b - 1); text = text[..^1]; }
                if (e.Length == 0) r.InsertAfter(text); else if (text.Length == 0) r.Delete(); else r.Text = text; done++;
            }
        }
        catch (Exception x) when (IsBusy(x)) { AppLog.Error("word edit", x); }
        finally { if (open) try { _app.UndoRecord.EndCustomRecord(); } catch (Exception x) when (IsBusy(x)) { } }
        return done == edits.Count;
    }

    public bool Insert(Snapshot s, string text)
    {
        try { dynamic sel = _window.Selection; if ((int)sel.Start != (int)sel.End) return false; _app.UndoRecord.StartCustomRecord("文雀续写"); try { dynamic r = sel.Range; r.InsertAfter(text); int end = r.End; sel.SetRange(end, end); } finally { _app.UndoRecord.EndCustomRecord(); } return true; }
        catch (Exception e) when (IsBusy(e)) { return false; }
    }

    public (string Font, double Size) FontAtCaret()
    {
        try { dynamic f = _window.Selection.Font; double size = f.Size, zoom = _window.View.Zoom.Percentage; return ((string)f.Name, size > 200 ? 0 : size * zoom / 100 * 96 / 72); } catch (Exception e) when (IsBusy(e)) { return ("", 0); }
    }

    /// <summary>Lets go of Word at once, so that it can close.</summary>
    public void Dispose()
    {
        foreach (var o in new object[] { _document, _window, _app }) try { Marshal.ReleaseComObject(o); } catch (Exception e) when (e is ArgumentException or InvalidComObjectException) { }
        _document = _window = _app = null!; GC.Collect(); GC.WaitForPendingFinalizers();
    }
}
