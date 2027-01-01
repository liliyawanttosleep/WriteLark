using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using System.IO;
using Application = System.Windows.Forms.Application;

// DeskRig.exe <folder>: takes commands like a trial copy of WriteLark does (tools/ui.py <folder> <command> ...). Always start it through bg.ps1.
static class Program
{
    delegate bool EnumProc(nint w, nint l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, nint l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(nint w, EnumProc p, nint l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(nint w, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(nint w, out int pid);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint w, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(nint w, uint id, ref Guid iid, [MarshalAs(UnmanagedType.IDispatch)] out object o);
    static string Class(nint w) { var s = new StringBuilder(100); GetClassNameW(w, s, 100); return s.ToString(); }
    static Process? word; static dynamic? app; static nint window; static Form? form; static TextBoxBase? box; static System.Windows.Controls.TextBox? wpf;

    [STAThread]
    static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);      // otherwise it reports unscaled places on a scaled screen
        var request = Path.Combine(args[0], "ui-request.json"); var answer = Path.Combine(args[0], "ui-answer.json"); var timer = new System.Windows.Forms.Timer { Interval = 40 };
        timer.Tick += (_, _) =>
        {
            if (!File.Exists(request)) return; string text; timer.Stop();
            try { var a = JsonSerializer.Deserialize<string[]>(File.ReadAllText(request))!; File.Delete(request); try { text = Run(a); } catch (Exception e) { text = "error: " + e.Message; } File.WriteAllText(answer + ".tmp", text); File.Move(answer + ".tmp", answer, true); if (a[0] == "quit") Application.Exit(); } catch (IOException) { }
            timer.Start();
        };
        timer.Start(); Application.Run(); if (word is { HasExited: false }) word.Kill();
    }

    static string Run(string[] a)
    {
        switch (a[0])
        {
            case "word":
                word = Process.Start(new ProcessStartInfo(@"C:\Program Files\Microsoft Office\Root\Office16\WINWORD.EXE", "/w /q") { UseShellExecute = false })!; object? native = null; var clock = Stopwatch.StartNew();
                while (native is null && clock.Elapsed.TotalSeconds < 40)
                {
                    Thread.Sleep(300); nint pane = 0; EnumWindows((h, _) => { GetWindowThreadProcessId(h, out var pid); if (pid == word.Id && Class(h) == "OpusApp") { window = h; EnumChildWindows(h, (c, _) => { if (Class(c) != "_WwG") return true; pane = c; return false; }, 0); } return true; }, 0);
                    if (pane != 0) { var iid = new Guid("00020400-0000-0000-C000-000000000046"); try { if (AccessibleObjectFromWindow(pane, 0xFFFFFFF0, ref iid, out var o) == 0) { app = ((dynamic)o).Application; native = o; } } catch (COMException) { } }
                }
                if (app is null) return "error: Word did not start"; app.DisplayAlerts = 0; SetWindowPos(window, 0, 40, 40, 1300, 900, 0x14); return $"{window} {word.Id}";
            case "wpf":        // a program without native text boxes; the plain UI Automation way
                wpf = new() { AcceptsReturn = true, TextWrapping = System.Windows.TextWrapping.Wrap, FontSize = 17, VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto }; form = new Form { Text = "Note", Width = 900, Height = 500, StartPosition = FormStartPosition.Manual, Location = new(60, 60) };
                form.Controls.Add(new System.Windows.Forms.Integration.ElementHost { Dock = DockStyle.Fill, Child = wpf }); form.Show(); wpf.Focus(); return $"{form.Handle} {Environment.ProcessId}";
            case "uia":        // what UI Automation says about <start> <length>; asked from another thread, as a real client does
            {
                var h = form!.Handle; int st = int.Parse(a[1]), len = int.Parse(a[2]); var t = Task.Run(() =>
                {
                    var root = System.Windows.Automation.AutomationElement.FromHandle(h); var e = root.FindFirst(System.Windows.Automation.TreeScope.Subtree, new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.IsTextPatternAvailableProperty, true)); var tp = (System.Windows.Automation.TextPattern)e.GetCurrentPattern(System.Windows.Automation.TextPattern.Pattern);
                    var o = new StringBuilder($"{e.Current.ClassName} {e.Current.BoundingRectangle} offscreen {e.Current.IsOffscreen}\n"); var r = tp.DocumentRange.Clone(); r.MoveEndpointByRange(System.Windows.Automation.Text.TextPatternRangeEndpoint.End, r, System.Windows.Automation.Text.TextPatternRangeEndpoint.Start);
                    var m = r.Move(System.Windows.Automation.Text.TextUnit.Character, st); o.Append($"moved {m}\n"); var x = r.MoveEndpointByUnit(System.Windows.Automation.Text.TextPatternRangeEndpoint.End, System.Windows.Automation.Text.TextUnit.Character, len); o.Append($"extended {x} '{r.GetText(-1)}' rects {r.GetBoundingRectangles().Length}\n");
                    var q = tp.DocumentRange.Clone(); var m1 = q.MoveEndpointByUnit(System.Windows.Automation.Text.TextPatternRangeEndpoint.Start, System.Windows.Automation.Text.TextUnit.Character, st); q.MoveEndpointByRange(System.Windows.Automation.Text.TextPatternRangeEndpoint.End, q, System.Windows.Automation.Text.TextPatternRangeEndpoint.Start); var m2 = q.MoveEndpointByUnit(System.Windows.Automation.Text.TextPatternRangeEndpoint.End, System.Windows.Automation.Text.TextUnit.Character, len); o.Append($"by start: {m1} {m2} '{q.GetText(-1)}' rects {string.Join(" | ", q.GetBoundingRectangles())}\n"); o.Append($"document rects {tp.DocumentRange.GetBoundingRectangles().Length}"); return o.ToString();
                });
                while (!t.IsCompleted) { Application.DoEvents(); System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background); Thread.Sleep(5); } return t.Exception?.InnerException?.ToString() ?? t.Result;
            }
            case "at": { var r = wpf!.GetRectFromCharacterIndex(int.Parse(a[1])); var p = wpf.PointToScreen(new(r.X, r.Y)); return $"{p.X:F0},{p.Y:F0}"; }
            case "form":
                box = a[1] == "rich" ? new RichTextBox() : new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical }; box.Dock = DockStyle.Fill; box.Font = new Font("Segoe UI", 12); form = new Form { Text = a.Length > 2 ? a[2] : "Note", Width = 900, Height = 500, StartPosition = FormStartPosition.Manual, Location = new(60, 60) }; form.Controls.Add(box); form.Show(); box.Focus(); return $"{form.Handle} {Environment.ProcessId}";
            case "set": if (wpf is not null) { wpf.Text = a[1].Replace("\n", "\r\n"); wpf.CaretIndex = wpf.Text.Length; } else if (box is not null) box.Text = a[1].Replace("\n", "\r\n"); else app!.ActiveDocument.Content.Text = a[1].Replace('\n', '\r'); return "ok";
            case "type": foreach (var c in a[1]) { if (box is not null) box.SelectedText = c == '\n' ? "\r\n" : c.ToString(); else if (c == '\n') app!.Selection.TypeParagraph(); else app!.Selection.TypeText(c.ToString()); Application.DoEvents(); Thread.Sleep(a.Length > 2 ? int.Parse(a[2]) : 20); } return "ok";
            case "caret": { var n = int.Parse(a[1]); if (box is not null) box.Select(n < 0 ? box.TextLength : n, 0); else if (n < 0) app!.Selection.EndKey(6); else app!.Selection.SetRange(n, n); return "ok"; }
            case "select": if (box is not null) box.Select(int.Parse(a[1]), int.Parse(a[2])); else app!.Selection.SetRange(int.Parse(a[1]), int.Parse(a[1]) + int.Parse(a[2])); return "ok";
            case "get": return wpf is not null ? wpf.Text : box is not null ? box.Text : ((string)app!.ActiveDocument.Content.Text).Replace('\r', '\n');
            case "raw": { dynamic r = app!.ActiveDocument.Content; r.TextRetrievalMode.IncludeFieldCodes = true; r.TextRetrievalMode.IncludeHiddenText = true; return $"{r.Start}-{r.End} " + JsonSerializer.Serialize((string)r.Text) + " fields " + (int)r.Fields.Count + " " + (r.Fields.Count > 0 ? $"code {r.Fields.Item(1).Code.Start}-{r.Fields.Item(1).Code.End} result {r.Fields.Item(1).Result.Start}-{r.Fields.Item(1).Result.End}" : ""); }
            case "undo": if (box is not null) box.Undo(); else app!.ActiveDocument.Undo(1); return "ok";
            case "bold": { dynamic r = app!.ActiveDocument.Range(int.Parse(a[1]), int.Parse(a[2])); if (a.Length > 3) r.Bold = 1; return ((int)r.Bold).ToString(); }
            case "scroll": app!.ActiveWindow.SmallScroll(int.Parse(a[1])); return "ok";
            case "zoom": app!.ActiveWindow.View.Zoom.Percentage = int.Parse(a[1]); return "ok";
            case "track": app!.ActiveDocument.TrackRevisions = a[1] == "on"; return ((int)app.ActiveDocument.Revisions.Count).ToString();
            case "table": { dynamic d = app!.ActiveDocument; dynamic r = d.Content; r.InsertParagraphAfter(); r = d.Content; r.Collapse(0); dynamic t = d.Tables.Add(r, 2, 2); t.Cell(1, 1).Range.Text = "She go home."; t.Cell(2, 2).Range.Text = "It is good."; d.Content.InsertParagraphAfter(); return "ok"; }
            case "link": { dynamic d = app!.ActiveDocument; dynamic r = d.Range(int.Parse(a[1]), int.Parse(a[2])); d.Hyperlinks.Add(r, "https://example.com"); return "ok"; }
            case "where": { dynamic r = app!.ActiveDocument.Content; r.Find.Execute(a[1]); return $"{r.Start} {r.End}"; }
            case "close": app!.ActiveDocument.Close(0); app.Quit(0); app = null; GC.Collect(); GC.WaitForPendingFinalizers(); return word!.WaitForExit(8000) ? "Word ended" : "error: Word still runs";
            case "quit": return "ok";
            default: return "error: unknown";
        }
    }
}
