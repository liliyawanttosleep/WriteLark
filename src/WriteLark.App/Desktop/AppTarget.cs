using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using WriteLark.Core;

namespace WriteLark.App.Desktop;

/// <summary>Text fields of other programs through UI Automation. Fields that do not tell their text positions are left to the hotkey.</summary>
public sealed class AppTarget : ITarget
{
    private const int MaxLength = 20_000;
    // Browsers have the extension. In the others a check would be wrong (code, commands, tables) or unwelcome (passwords).
    private static readonly HashSet<string> Never = new(["chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "iexplore", "Code", "Cursor", "devenv", "rider64", "idea64", "pycharm64", "webstorm64", "clion64", "goland64", "sublime_text", "notepad++", "WindowsTerminal", "OpenConsole", "conhost", "cmd", "powershell", "pwsh", "mintty", "putty", "EXCEL", "explorer", "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost", "LockApp", "LogonUI", "CredentialUIBroker", "consent", "KeePass", "KeePassXC", "1Password", "Bitwarden", "mstsc", "regedit", "mmc", "Taskmgr", "matlab", "Rgui", "rstudio", "VsDebugConsole"], StringComparer.OrdinalIgnoreCase);
    private readonly AutomationElement _element; private readonly TextPattern _text; private readonly nint _native; private readonly string _class;
    private string _last = ""; private uint _seen;
    public nint Window { get; }
    public string App { get; }
    public string DocId { get; }
    public Rect Bounds { get; private set; }

    private AppTarget(nint window, string app, AutomationElement e, TextPattern t)
    {
        (Window, App, _element, _text) = (window, app, e, t); _native = e.Current.NativeWindowHandle; _class = _native != 0 ? Native.ClassOf(_native) : ""; Bounds = e.Current.BoundingRectangle;
        DocId = "app:" + app + ":" + string.Join('.', e.GetRuntimeId());
    }

    internal static bool Gone(Exception e) => e is ElementNotAvailableException or COMException or InvalidOperationException or ArgumentException or TimeoutException or UnauthorizedAccessException or NullReferenceException;
    public static string NameOf(int pid) { try { using var p = Process.GetProcessById(pid); return p.ProcessName; } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return ""; } }
    public static bool Allowed(string app) => app.Length > 0 && !Never.Contains(app);

    /// <param name="focused">For tests on the invisible desktop, where no element has the system focus.</param>
    public static AppTarget? Open(nint window, string app, AutomationElement? focused = null)
    {
        try
        {
            var e = focused ?? AutomationElement.FocusedElement; if (e is null) return null; var c = e.Current;
            Native.GetWindowThreadProcessId(window, out var pid); if (c.ProcessId != pid && App2(c.ProcessId) != app) return null;
            if (c.IsPassword || !c.IsEnabled || c.ControlType != ControlType.Edit && c.ControlType != ControlType.Document) return null;
            if (c.BoundingRectangle.IsEmpty || c.BoundingRectangle.Width < 160 || c.BoundingRectangle.Height < 16) return null;
            if (!e.TryGetCurrentPattern(TextPattern.Pattern, out var p) || p is not TextPattern t) return null;
            if (e.TryGetCurrentPattern(ValuePattern.Pattern, out var v) && ((ValuePattern)v).Current.IsReadOnly) return null;
            if (t.DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is true) return null;
            return new AppTarget(window, app, e, t);
        }
        catch (Exception e) when (Gone(e)) { return null; }
        static string App2(int pid) => NameOf(pid);
    }

    public string? Peek()
    {
        try
        {
            // Asking is only worth it after a key or a click.
            var input = Native.LastInputTime(); var box = _element.Current.BoundingRectangle; if (!WriteLark.App.App.IsTrial && input == _seen && box == Bounds && _last.Length > 0) return _last; _seen = input; Bounds = box;
            var text = _text.DocumentRange.GetText(MaxLength + 1); var visible = _text.GetVisibleRanges() is { Length: > 0 } r ? r[0].GetBoundingRectangles() is { Length: > 0 } q ? q[0].Y : 0 : 0;
            var caret = 0; if (_text.GetSelection() is { Length: > 0 } s && s[0].GetBoundingRectangles() is { Length: > 0 } b) caret = (int)b[0].X;
            return _last = $"{text.Length},{text.GetHashCode()},{visible:F0},{caret},{Bounds}";
        }
        catch (Exception e) when (Gone(e)) { return null; }
    }
    public void Forget() => _last = "";

    public Snapshot? Read()
    {
        try
        {
            var text = _text.DocumentRange.GetText(MaxLength + 1); if (text.Length > MaxLength) return null;
            // A single line is as often a name or a search as it is a sentence.
            if (Bounds.Height < 60 && text.Count(c => c == ' ') < 3 && !text.Contains('\n')) text = "";
            int caret = -1, selected = 0; if (_text.GetSelection() is { Length: > 0 } s) { var before = _text.DocumentRange.Clone(); before.MoveEndpointByRange(TextPatternRangeEndpoint.End, s[0], TextPatternRangeEndpoint.Start); caret = before.GetText(-1).Length; selected = s[0].GetText(MaxLength).Length; }
            return new Snapshot(text, Math.Min(caret, text.Length), selected);
        }
        catch (Exception e) when (Gone(e)) { return null; }
    }
    public Snapshot? ReadForPanel() => Read() is { Text.Length: > 0 } s ? s.Selected > 1 && s.Caret + s.Selected <= s.Text.Length ? new Snapshot(s.Text.Substring(s.Caret, s.Selected), 0, s.Selected, [s.Caret]) : s : null;

    /// <summary>Programs count line breaks as one or as two; whichever finds the expected text is right.</summary>
    private TextPatternRange? Find(string all, int start, int length)
    {
        var want = all.Substring(start, length); var head = all[..start];
        foreach (var n in new[] { start - Count(head), start }.Distinct())
        {
            var r = _text.DocumentRange.Clone(); if (n > 0 && r.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, n) != n) continue;
            r.MoveEndpointByRange(TextPatternRangeEndpoint.End, r, TextPatternRangeEndpoint.Start);          // not Move(): WPF makes an empty range one character long
            if (length == 0) return r;
            foreach (var m in new[] { length - Count(want), length }.Distinct()) { var e = r.Clone(); e.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, m); if (e.GetText(-1) == want) return e; }
        }
        return null;
        static int Count(string s) { var n = 0; for (var k = s.IndexOf("\r\n", StringComparison.Ordinal); k >= 0; k = s.IndexOf("\r\n", k + 2, StringComparison.Ordinal)) n++; return n; }
    }

    public IReadOnlyList<Rect> Rects(Snapshot s, int start, int length)
    {
        try
        {
            if (length > 0 || start == 0) return Find(s.Text, start, length)?.GetBoundingRectangles().Where(r => r.Width > 0 && r.Height > 2).ToList() ?? [];
            // The caret has no size of its own: right of the character before it.
            return Find(s.Text, start - 1, 1)?.GetBoundingRectangles() is { Length: > 0 } b ? [new Rect(b[^1].Right, b[^1].Top, 1, b[^1].Height)] : [];
        }
        catch (Exception e) when (Gone(e)) { return []; }
    }

    private bool IsNativeEdit => _native != 0 && (_class.Equals("Edit", StringComparison.OrdinalIgnoreCase) || _class.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase) || _class.Contains(".EDIT.", StringComparison.OrdinalIgnoreCase) || _class.Contains(".RichEdit", StringComparison.OrdinalIgnoreCase));

    private bool Put(TextPatternRange r, string old, string text)
    {
        r.Select(); for (var k = 0; k < 20; k++) { if (_text.GetSelection() is { Length: > 0 } s && s[0].GetText(-1) == old) goto selected; Thread.Sleep(15); }
        return false;
    selected:
        if (IsNativeEdit) return Native.SendText(_native, 0x00C2, 1, text, 2, 2000, out _) != 0;       // EM_REPLACESEL, can be undone
        if (Native.GetForegroundWindow() != Window) return false;
        // Enter could send a chat message, so text with line breaks is pasted.
        return text.Length == 0 ? Native.Press(0x2E) : text.IndexOfAny(['\r', '\n']) >= 0 || text.Length > 400 ? Paste.Into(text) : Native.Type(text);
    }

    public bool Apply(Snapshot s, IReadOnlyList<Edit> edits)
    {
        try
        {
            if (edits.Count == 0) return true; var offset = s.Map is { Length: 1 } m ? m[0] : 0; var all = _text.DocumentRange.GetText(MaxLength + 1); if (offset + s.Text.Length > all.Length || all.Substring(offset, s.Text.Length) != s.Text) return false;
            // One replacement from the first change to the last, so that one Ctrl+Z takes back all.
            var sorted = edits.OrderBy(e => e.Start).ToList(); int from = sorted[0].Start, to = sorted.Max(e => e.Start + e.Length); var text = s.Text[from..to]; foreach (var e in Enumerable.Reverse(sorted)) text = text.Remove(e.Start - from, e.Length).Insert(e.Start - from, e.Text);
            var caret = s.Caret >= to ? s.Caret + text.Length - (to - from) : from + text.Length; var r = Find(all, offset + from, to - from); if (r is null || !Put(r, s.Text[from..to], text)) return false; _last = "";
            if (s.Map is null && s.Selected == 0 && IsNativeEdit) { var now = _text.DocumentRange.GetText(MaxLength + 1); if (caret <= now.Length) Find(now, caret, 0)?.Select(); }
            return true;
        }
        catch (Exception e) when (Gone(e)) { return false; }
    }

    public bool Insert(Snapshot s, string text) { _last = ""; return IsNativeEdit ? Native.SendText(_native, 0x00C2, 1, text, 2, 2000, out _) != 0 : Native.GetForegroundWindow() == Window && Native.Type(text); }

    public (string Font, double Size) FontAtCaret()
    {
        try { if (_text.GetSelection() is { Length: > 0 } s) return (s[0].GetAttributeValue(TextPattern.FontNameAttribute) as string ?? "", s[0].GetAttributeValue(TextPattern.FontSizeAttribute) is double d and > 0 and < 200 ? d * 96 / 72 : 0); } catch (Exception e) when (Gone(e)) { }
        return ("", 0);
    }
    public void Dispose() { }
}

/// <summary>Copies from and pastes into the program in front, and puts back what was on the clipboard.</summary>
internal static class Paste
{
    private static T OnUi<T>(Func<T> f) => Application.Current.Dispatcher.CheckAccess() ? f() : Application.Current.Dispatcher.Invoke(f);
    private static IDataObject? Keep()
    {
        var keep = new DataObject(); var any = false;
        try { if (Clipboard.ContainsText()) { keep.SetText(Clipboard.GetText()); any = true; } if (Clipboard.ContainsText(TextDataFormat.Rtf)) keep.SetData(DataFormats.Rtf, Clipboard.GetData(DataFormats.Rtf)!); if (Clipboard.ContainsText(TextDataFormat.Html)) keep.SetData(DataFormats.Html, Clipboard.GetData(DataFormats.Html)!); if (Clipboard.ContainsImage()) { keep.SetImage(Clipboard.GetImage()!); any = true; } if (Clipboard.ContainsFileDropList()) { keep.SetFileDropList(Clipboard.GetFileDropList()); any = true; } }
        catch (Exception e) when (e is ExternalException or ArgumentNullException or OutOfMemoryException) { }
        return any ? Quiet(keep) : null;
    }
    /// <summary>Asks clipboard histories (Windows, ClipStack and others) not to record this.</summary>
    private static DataObject Quiet(DataObject d)
    {
        d.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[4])); d.SetData("CanIncludeInClipboardHistory", new MemoryStream(new byte[4])); d.SetData("CanUploadToCloudClipboard", new MemoryStream(new byte[4])); return d;
    }
    private static bool Put(IDataObject d) { for (var k = 0; k < 6; k++) { try { Clipboard.SetDataObject(d, true); return true; } catch (ExternalException) { Thread.Sleep(25); } } return false; }

    public static bool Into(string text)
    {
        var old = OnUi(Keep); var data = new DataObject(); data.SetText(text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n")); if (!OnUi(() => Put(Quiet(data)))) return false;
        var ok = Native.Ctrl('V'); _ = Task.Delay(700).ContinueWith(_ => { if (old is not null) OnUi(() => Put(old)); else OnUi(() => { try { Clipboard.Clear(); } catch (ExternalException) { } return true; }); }, TaskScheduler.Default); return ok;
    }

    /// <summary>The text selected in the program in front, "" if there is none.</summary>
    public static async Task<string> SelectionAsync()
    {
        var old = Keep(); var number = Native.GetClipboardSequenceNumber(); if (!Native.Ctrl('C')) return ""; var text = "";
        for (var k = 0; k < 30; k++) { await Task.Delay(20); if (Native.GetClipboardSequenceNumber() == number) continue; await Task.Delay(30); try { text = Clipboard.ContainsText() ? Clipboard.GetText() : ""; } catch (ExternalException) { continue; } break; }
        if (Native.GetClipboardSequenceNumber() != number && old is not null) Put(old); return text;
    }
}
