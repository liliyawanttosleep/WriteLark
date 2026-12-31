using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WriteLark.App.Ui;
using WriteLark.Contracts;

namespace WriteLark.App.Dev;

/// <summary>
/// Operates a trial copy on the invisible test desktop, where Windows draws nothing and delivers no input. tools/ui.py writes a
/// JSON request into the data folder and reads the answer. Goes through the same controls as a person. Only trial copies have it.
/// </summary>
internal sealed class TrialDriver
{
    private readonly string _request, _answer; private readonly Shell _shell; private bool _busy;

    public TrialDriver(string data, Shell shell)
    {
        (_request, _answer, _shell) = (Path.Combine(data, "ui-request.json"), Path.Combine(data, "ui-answer.json"), shell);
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) }; t.Tick += (_, _) => Poll(); t.Start();
    }

    private async void Poll()
    {
        if (_busy || !File.Exists(_request)) return; _busy = true; string answer;
        try
        {
            var a = JsonSerializer.Deserialize<string[]>(File.ReadAllText(_request))!; File.Delete(_request);
            try { answer = await RunAsync(a); } catch (Exception e) { answer = "error: " + e.Message; }
            File.WriteAllText(_answer + ".tmp", answer); File.Move(_answer + ".tmp", _answer, true);
        }
        catch (IOException) { }
        finally { _busy = false; }
    }

    private EditorBox Editor => Windows().Select(w => Find<EditorBox>(w).FirstOrDefault(e => e.IsVisible)).FirstOrDefault(e => e is not null) ?? throw new InvalidOperationException("no editor visible");
    private static IEnumerable<Window> Windows() => Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible).Reverse();
    private static IEnumerable<FrameworkElement> Roots() => PresentationSource.CurrentSources.OfType<HwndSource>().Select(s => s.RootVisual).OfType<FrameworkElement>().Where(r => r.IsVisible).Reverse();
    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var k = 0; k < VisualTreeHelper.GetChildrenCount(root); k++) { var c = VisualTreeHelper.GetChild(root, k); if (c is T t) yield return t; foreach (var x in Find<T>(c)) yield return x; }
    }

    private async Task<string> RunAsync(string[] a)
    {
        switch (a[0])
        {
            case "type":
                {
                    var box = Editor.Box; box.Focus(); var pause = a.Length > 2 ? int.Parse(a[2]) : 5; var worst = 0L;
                    foreach (var c in a[1])
                    {
                        var clock = System.Diagnostics.Stopwatch.StartNew();
                        if (c == '\n') EditingCommands.EnterParagraphBreak.Execute(null, box); else box.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, box, c.ToString())) { RoutedEvent = TextCompositionManager.TextInputEvent });
                        await box.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render); worst = Math.Max(worst, clock.ElapsedMilliseconds); await Task.Delay(pause);
                    }
                    return $"typed {a[1].Length} characters, slowest key {worst} ms";
                }
            case "set": Editor.Text = a[1]; return "ok";
            case "caret": Editor.Box.Focus(); Editor.Box.CaretIndex = int.Parse(a[1]); return "ok";
            case "select": { var at = Editor.Text.IndexOf(a[1], StringComparison.Ordinal); if (at < 0) return "error: text not found"; Editor.Box.Focus(); Editor.Box.Select(at, a[1].Length); return "ok"; }
            case "key": Press(a[1]); return "ok";
            case "open": { var i = Editor.Issues.FirstOrDefault(x => x.Original.Trim() == a[1]) ?? Editor.Issues.OrderBy(x => x.Start).ElementAt(int.Parse(a[1])); Editor.Open(i); return "ok"; }
            case "click": return Click(a[1], a.Length > 2 ? int.Parse(a[2]) : 0);
            case "slide": { var s = Roots().SelectMany(Find<Slider>).First(x => x.IsVisible); s.Value = double.Parse(a[1]); return "ok"; }
            case "choose": { foreach (var c in Roots().SelectMany(Find<ComboBox>).Where(x => x.IsVisible)) if (c.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Content == a[1]) is { } item) { c.SelectedItem = item; return "ok"; } return "error: no such choice"; }
            case "enter": { var t = Roots().SelectMany(Find<TextBox>).First(x => x.IsVisible && AutomationProperties.GetName(x) == a[1] || x is Wpf.Ui.Controls.TextBox p && p.PlaceholderText == a[1]); t.Text = a[2]; t.Focus(); return "ok"; }
            case "settings": _shell.Show(true); return "ok";
            case "quick": _shell.QuickOn(a[1], new FieldContext(App: a.Length > 2 ? a[2] : ""), null); return "ok";
            case "shot": Save(a[1], a.Length > 2 ? a[2] : ""); return "saved " + a[1];
            case "text": return string.Join('\n', Roots().SelectMany(Texts));
            case "state":
                var e = Editor;
                return JsonSerializer.Serialize(new { e.Text, issues = e.Issues.OrderBy(i => i.Start), shown = e.Issues.Count(e.Visible), e.Ghost, tone = _shell.Engine.ToneFor(e.Text, e.Context with { DocId = e.DocId }), skipped = e.Result?.Skipped, tips = e.Result?.Tips, model = _shell.Engine.Local.State, caret = e.Box.CaretIndex, focused = e.Box.IsKeyboardFocused, clients = _shell.BrowserCount }, WlJson.Options);
            // Another program on the same invisible desktop: watch <window handle> [process id of the element]; live; live-card 0; live-ghost yes; live-panel; live-shot file sheet|card|ghost
            case "watch": _shell.Watcher.TrialOpen = (w, app) => Desktop.AppTarget.Open(w, app, FirstText(w)); _shell.Watcher.Trial = nint.Parse(a[1]); return "ok";
            case "live": return JsonSerializer.Serialize(await _shell.Watcher.TrialState(), WlJson.Options);
            case "live-card": _shell.Watcher.TrialOpenCard(int.Parse(a[1])); await Task.Delay(150); return "ok";
            case "live-ghost": _shell.Watcher.TrialGhost(a[1] == "yes"); return "ok";
            case "live-panel": _shell.Watcher.TrialPanel(); return "ok";
            case "live-shot": { var part = _shell.Overlay.TrialPart(a[2]); if (part is not { ActualWidth: > 0 }) return "error: not shown"; var b = new RenderTargetBitmap((int)part.ActualWidth, (int)part.ActualHeight, 96, 96, PixelFormats.Pbgra32); b.Render(part); var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(b)); using var f = File.Create(a[1]); enc.Save(f); return "saved"; }
            case "quit": _shell.Quit(); return "ok";
            default: return "error: unknown command";
        }
    }

    private static AutomationElement? FirstText(nint w) { var root = AutomationElement.FromHandle(w); return root.FindFirst(TreeScope.Subtree, new AndCondition(new PropertyCondition(AutomationElement.IsTextPatternAvailableProperty, true), new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)))); }
    private static IEnumerable<string> Texts(DependencyObject root) => Find<FrameworkElement>(root).Where(x => x.IsVisible).Select(x => x switch
    {
        TextBlock { Text.Length: > 0 } t => t.Text, TextBlock t => string.Concat(t.Inlines.SelectMany(Runs)), _ => ""
    }).Where(t => t.Trim().Length > 0);
    private static IEnumerable<string> Runs(Inline i) => i switch { Run r => [r.Text], Span s => s.Inlines.SelectMany(Runs), _ => [] };

    private static string Click(string name, int nth)
    {
        var hits = Roots().SelectMany(Find<System.Windows.Controls.Control>).Where(c => c.IsVisible && c is System.Windows.Controls.Primitives.ButtonBase && (AutomationProperties.GetName(c) == name || AutomationProperties.GetAutomationId(c) == name || c is ContentControl { Content: string s } && s == name)).ToList();
        if (hits.Count <= nth) return "error: no visible button " + name + ". There are: " + string.Join(" | ", Roots().SelectMany(Find<System.Windows.Controls.Primitives.ButtonBase>).Where(c => c.IsVisible).Select(c => AutomationProperties.GetName(c) is { Length: > 0 } n ? n : c.Content as string).Where(n => !string.IsNullOrEmpty(n)).Distinct());
        if (!hits[nth].IsEnabled) return "error: disabled";
        var peer = UIElementAutomationPeer.CreatePeerForElement(hits[nth]);
        if (peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider v) v.Invoke(); else if (peer.GetPattern(PatternInterface.Toggle) is IToggleProvider g) g.Toggle(); else if (peer.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider s2) s2.Select();
        return "clicked " + name;
    }

    /// <summary>The front window (or the one with this title) and the menus and cards over it.</summary>
    private static void Save(string path, string title)
    {
        var window = Windows().FirstOrDefault(w => w.Title.Contains(title, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException("no window"); window.UpdateLayout();
        var root = (FrameworkElement)VisualTreeHelper.GetChild(window, 0); var origin = root.PointToScreen(new Point()); var dpi = VisualTreeHelper.GetDpi(window).DpiScaleX; var area = new Rect(0, 0, root.ActualWidth, root.ActualHeight); var parts = new List<(Visual V, Rect At)> { (root, area) };
        foreach (var p in PresentationSource.CurrentSources.OfType<HwndSource>().Select(s => s.RootVisual).OfType<FrameworkElement>().Where(x => x.IsVisible && x.GetType().Name == "PopupRoot")) { var at = (p.PointToScreen(new Point()) - origin) / dpi; parts.Add((p, new Rect(at.X, at.Y, p.ActualWidth, p.ActualHeight))); }
        var all = parts.Aggregate(Rect.Empty, (r, x) => Rect.Union(r, x.At)); var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) { dc.PushTransform(new TranslateTransform(-all.X, -all.Y)); dc.DrawRectangle((Brush)Application.Current.Resources[Make.Page] ?? Brushes.White, null, area); foreach (var (v, at) in parts) dc.DrawRectangle(new VisualBrush(v) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, at); }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(all.Width), (int)Math.Ceiling(all.Height), 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var stream = File.Create(path); encoder.Save(stream);
    }

    private void Press(string keys)
    {
        var focused = Keyboard.FocusedElement as Visual ?? Editor.Box; if (Keyboard.FocusedElement is null) Editor.Box.Focus();
        var source = PresentationSource.FromVisual(focused)!; var names = keys.Split('+'); var key = (Key)new KeyConverter().ConvertFromInvariantString(names[^1])!;
        var before = new byte[256]; GetKeyboardState(before); var state = (byte[])before.Clone();
        foreach (var n in names[..^1]) foreach (var c in n.ToLowerInvariant() switch { "ctrl" => new[] { 0x11, 0xA2 }, "shift" => [0x10, 0xA0], _ => [0x12, 0xA4] }) state[c] = 0x80;
        SetKeyboardState(state);
        try { foreach (var r in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.PreviewKeyUpEvent }) InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = r }); }
        finally { SetKeyboardState(before); }
    }
    [DllImport("user32.dll")] private static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll")] private static extern bool SetKeyboardState(byte[] state);
}
