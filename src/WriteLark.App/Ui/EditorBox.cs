using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WriteLark.App.Services;
using WriteLark.Contracts;
using WriteLark.Core;

namespace WriteLark.App.Ui;

/// <summary>A plain text box with underlines, the correction card and grey completion text.</summary>
public sealed class EditorBox : Grid
{
    private readonly Engine _engine;
    private readonly Layer _layer;
    private readonly IssueCard _card = new();
    private readonly Popup _popup;
    private readonly DispatcherTimer _checkSoon, _completeSoon, _hover, _leave;
    private CancellationTokenSource _checking = new(), _completing = new();
    private string _before = "", _ghost = "";
    private bool _composing, _applying;
    private long _typed;
    private Issue? _hovered;
    public TextBox Box { get; }
    public string DocId { get; set; } = "editor:" + Guid.NewGuid().ToString("N");
    public FieldContext Context { get; set; } = new(App: "");
    public CheckResult? Result { get; private set; }
    public IReadOnlyList<Issue> Issues { get; private set; } = [];
    public event Action? Checked;
    public string Text { get => Box.Text; set => Box.Text = value; }
    public string Ghost => _ghost;

    public EditorBox(Engine engine)
    {
        _engine = engine;
        Box = new TextBox { AcceptsReturn = true, AcceptsTab = false, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontSize = 16, FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"), Padding = new Thickness(14, 12, 14, 12), BorderThickness = new Thickness(0), Background = Brushes.Transparent, VerticalContentAlignment = VerticalAlignment.Top, UndoLimit = 500, Style = null, FocusVisualStyle = null };
        Box.SpellCheck.IsEnabled = false; Box.Res(Control.ForegroundProperty, Make.Text1); Box.SetResourceReference(TextBoxBase.CaretBrushProperty, Make.Text1); Box.SetValue(TextBlock.LineHeightProperty, 26d);
        System.Windows.Automation.AutomationProperties.SetName(Box, "写作区"); System.Windows.Automation.AutomationProperties.SetAutomationId(Box, "Editor");
        _layer = new Layer(this) { IsHitTestVisible = false, ClipToBounds = true };
        _popup = new Popup { Child = _card, PlacementTarget = Box, Placement = PlacementMode.RelativePoint, AllowsTransparency = true, StaysOpen = true, PopupAnimation = PopupAnimation.Fade };
        Children.Add(Box); Children.Add(_layer); Children.Add(_popup);
        _checkSoon = Timer(350, () => _ = CheckAsync()); _completeSoon = Timer(420, () => _ = CompleteAsync());
        _hover = Timer(140, () => { if (_hovered is { } i) Open(i); }); _leave = Timer(280, () => { if (!_card.IsMouseOver) Close(); });
        Box.TextChanged += (_, e) => OnChanged(e);
        Box.SelectionChanged += (_, _) => { if (!_applying && _ghost.Length > 0 && Box.CaretIndex != _ghostAt) SetGhost(""); _layer.InvalidateVisual(); };
        Box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => { Close(); _layer.InvalidateVisual(); }));
        Box.SizeChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, _layer.InvalidateVisual);
        Box.PreviewKeyDown += OnKey; Box.MouseMove += OnMove; Box.MouseLeave += (_, _) => { _hover.Stop(); _leave.Start(); }; _card.MouseLeave += (_, _) => _leave.Start(); _card.MouseEnter += (_, _) => _leave.Stop();
        Box.PreviewMouseLeftButtonUp += (_, e) => { if (Box.SelectionLength == 0 && At(e.GetPosition(Box)) is { } i) Open(i); };
        Box.LostKeyboardFocus += (_, _) => SetGhost("");
        TextCompositionManager.AddPreviewTextInputStartHandler(Box, (_, e) => _composing = e.TextComposition.CompositionText.Length > 0 || InputMethod.Current.ImeState == InputMethodState.On);
        TextCompositionManager.AddTextInputHandler(Box, (_, _) => _composing = false); Box.PreviewTextInput += (_, _) => _composing = false;
        _card.Accepted += (i, f) => { Apply([(i, f)]); OpenNext(i.Start); };
        _card.Ignored += i => { _engine.Checker.Skips.Ignore(DocId, i.Original, i.Rule, i.Kind == IssueKind.Spelling); Forget(x => x.Original.Equals(i.Original, StringComparison.OrdinalIgnoreCase) && (i.Kind == IssueKind.Spelling || x.Rule == i.Rule)); OpenNext(i.Start); };
        _card.Learned += i => { _engine.Learn(i.Original); Forget(x => x.Original.Equals(i.Original, StringComparison.OrdinalIgnoreCase)); OpenNext(i.Start); };
        _engine.Refresh += Again; Unloaded += (_, _) => { _engine.Refresh -= Again; Close(); }; Loaded += (_, _) => { _engine.Refresh -= Again; _engine.Refresh += Again; };
    }

    private int _ghostAt;
    private void Again() => Dispatcher.BeginInvoke(() => { _checkSoon.Stop(); _checkSoon.Start(); });
    private static DispatcherTimer Timer(int ms, Action act) { var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (_, _) => { t.Stop(); act(); }; return t; }

    private void OnChanged(TextChangedEventArgs e)
    {
        var text = Box.Text; _typed = Environment.TickCount64; Pending = true;
        // Keep the underlines at their words until the new result is there.
        int a = 0, max = Math.Min(_before.Length, text.Length); while (a < max && _before[a] == text[a]) a++;
        int b = 0; while (b < max - a && _before[^(b + 1)] == text[^(b + 1)]) b++;
        var end = _before.Length - b; var shift = text.Length - _before.Length;
        Issues = Edits.Shift(Issues, _before, text);
        var added = shift > 0 && end == a ? text.Substring(a, shift) : "";
        if (_ghost.Length > 0 && added.Length > 0 && a == _ghostAt && _ghost.StartsWith(added, StringComparison.Ordinal)) { _ghostAt += added.Length; _ghost = _ghost[added.Length..]; } else SetGhost("");
        _before = text; if (!_applying) Close();
        _checkSoon.Stop(); _checkSoon.Start(); _completeSoon.Stop(); if (_ghost.Length == 0) _completeSoon.Start(); _layer.InvalidateVisual();
    }

    /// <summary>The text changed and its check has not finished.</summary>
    public bool Pending { get; private set; }

    /// <param name="asked">By a click: also when checking while typing is switched off.</param>
    public async Task CheckAsync(bool asked = false)
    {
        if (_composing) { _checkSoon.Start(); return; }
        _checking.Cancel(); _checking = new(); var ct = _checking.Token; var text = Box.Text;
        if (!asked && !_engine.Active(Context)) { Pending = false; Issues = []; Result = null; _layer.InvalidateVisual(); Checked?.Invoke(); return; }
        try
        {
            for (var turn = 0; turn < 400; turn++)
            {
                var deep = turn > 0 && _engine.Settings.Current.Deep;
                var context = Context with { DocId = DocId, Caret = Box.CaretIndex }; var r = await Task.Run(() => _engine.CheckAsync(text, context, deep, ct), ct);
                if (ct.IsCancellationRequested || Box.Text != text) return;
                // The quick look must not make known findings of the thorough one flicker.
                Issues = !r.More && (deep || !r.DeepAvailable) ? r.Issues : Edits.Keep(r.Issues, Issues, text);
                Result = r; _layer.InvalidateVisual(); Checked?.Invoke();
                if (!r.More && (deep || !r.DeepAvailable || !_engine.Settings.Current.Deep)) break;
            }
            Pending = false; Checked?.Invoke();
            // Words still being typed were left out: draw them once the user pauses.
            await Task.Delay(1300, ct); _layer.InvalidateVisual();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Pending = false; AppLog.Error("editor check", e); }
    }

    /// <summary>Not under a word that is just being typed.</summary>
    public bool Visible(Issue i) => !(Box.IsKeyboardFocused && Environment.TickCount64 - _typed < 1200 && Box.CaretIndex >= i.Start && Box.CaretIndex <= i.End);

    private async Task CompleteAsync()
    {
        _completing.Cancel(); _completing = new(); var ct = _completing.Token; var at = Box.CaretIndex; var text = Box.Text;
        if (_composing || Box.SelectionLength > 0 || !Box.IsKeyboardFocused || at < text.Length && text[at] is not ('\r' or '\n')) return;
        try
        {
            var context = Context with { DocId = DocId }; var more = await Task.Run(() => _engine.CompleteAsync(text[..at].Replace("\r\n", "\n"), context, ct), ct);
            if (!ct.IsCancellationRequested && Box.Text == text && Box.CaretIndex == at && more.Length > 0) { _ghostAt = at; SetGhost(more); }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { AppLog.Error("editor complete", e); }
    }

    private void SetGhost(string text) { if (_ghost == text) return; _ghost = text; _layer.InvalidateVisual(); }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None && _ghost.Length > 0) { var g = _ghost; SetGhost(""); Insert(g); e.Handled = true; }
        else if (key == Key.Escape && (_ghost.Length > 0 || _popup.IsOpen)) { SetGhost(""); Close(); e.Handled = true; }
        else if (key == Key.OemPeriod && Keyboard.Modifiers == ModifierKeys.Control) { OpenNext(Box.CaretIndex, true); e.Handled = true; }
        else if (key == Key.Enter && _popup.IsOpen && _byKey && _card.Current is { Fixes.Count: > 0 } i) { Apply([(i, i.Fixes[0])]); OpenNext(i.Start, true); e.Handled = true; }
        else if (key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift)) { if (_popup.IsOpen) Close(); }
    }
    private bool _byKey;

    /// <summary>A whole sentence: never inside a word or a sentence, and with spaces around it.</summary>
    public void InsertSentence(string s)
    {
        var t = Box.Text; var at = Box.CaretIndex; if (at > 0 && at < t.Length && !"\r\n".Contains(t[at]) && !Regex.IsMatch(t[..at], @"(?:^|[.!?\n]\s*)$")) { var m = Regex.Match(t[at..], @"[.!?]+(?=\s|$)|(?=[\r\n])|$"); at += m.Index + m.Length; }
        Box.Select(at, 0); Insert((at > 0 && !char.IsWhiteSpace(t[at - 1]) ? " " : "") + s + (at < t.Length && !char.IsWhiteSpace(t[at]) ? " " : ""));
    }
    public void Insert(string text) { Box.SelectedText = text; Box.CaretIndex = Box.SelectionStart + Box.SelectionLength; Box.Focus(); }

    /// <summary>Replaces places in one step that a single Ctrl+Z takes back.</summary>
    public void Apply(IReadOnlyList<(Issue Issue, Fix Fix)> items)
    {
        // A second click on the same button must find nothing to do: only hints that are still there count, and a used one is gone at once.
        items = items.Where(x => Issues.Any(i => i.Start == x.Issue.Start && i.Original == x.Issue.Original)).ToList(); if (items.Count == 0) return;
        Issues = Issues.Where(i => !items.Any(x => x.Issue.Start == i.Start && x.Issue.Original == i.Original)).ToList();
        // The writer goes on where they were, not at the corrected word.
        var caret = Box.CaretIndex; _applying = true; Box.BeginChange();
        try
        {
            foreach (var (i, f) in items.OrderByDescending(x => x.Issue.Start))
            {
                if (i.End > Box.Text.Length || Box.Text.Substring(i.Start, i.Length) != i.Original) continue;
                Box.Select(i.Start, i.Length); Box.SelectedText = f.Text; if (caret >= i.End) caret += f.Text.Length - i.Length; else if (caret > i.Start) caret = i.Start + f.Text.Length;
            }
            Box.Select(Math.Clamp(caret, 0, Box.Text.Length), 0);
        }
        finally { Box.EndChange(); _applying = false; }
        Checked?.Invoke();
    }

    public void ReplaceAll(int start, int length, string text)
    {
        _applying = true; Box.BeginChange(); try { Box.Select(start, length); Box.SelectedText = text; Box.Select(start + text.Length, 0); } finally { Box.EndChange(); _applying = false; }
        Box.Focus();
    }

    private void Forget(Func<Issue, bool> gone) { Issues = Issues.Where(i => !gone(i)).ToList(); _layer.InvalidateVisual(); Checked?.Invoke(); }

    public void OpenNext(int from, bool byKey = false)
    {
        var next = Issues.Where(i => i.Start >= from).MinBy(i => i.Start) ?? Issues.MinBy(i => i.Start);
        if (next is null) { Close(); return; }
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { Open(next, byKey); });
    }

    public void Open(Issue i, bool byKey = false)
    {
        if (i.End > Box.Text.Length) return;
        var r = Box.GetRectFromCharacterIndex(i.Start);
        if (!r.IsEmpty && (r.Y < 0 || r.Bottom > Box.ActualHeight)) { Box.ScrollToVerticalOffset(Math.Max(0, Box.VerticalOffset + r.Y - Box.ActualHeight / 3)); Box.UpdateLayout(); r = Box.GetRectFromCharacterIndex(i.Start); }
        if (r.IsEmpty) return;
        var all = Issues.OrderBy(x => x.Start).ToList(); var at = all.FindIndex(x => x.Start == i.Start);
        _card.Show(i, all.Count > 1 && at >= 0 ? $"{at + 1} / {all.Count}" : ""); _byKey = byKey;
        _popup.HorizontalOffset = r.X - 8; _popup.VerticalOffset = r.Bottom - 2; _popup.IsOpen = true; _leave.Stop();
    }

    public void Close() { _popup.IsOpen = false; _byKey = false; _hover.Stop(); }

    private Issue? At(Point p)
    {
        var k = Box.GetCharacterIndexFromPoint(p, false); if (k < 0) return null;
        return Issues.FirstOrDefault(i => k >= i.Start && k < Math.Max(i.End, i.Start + 1));
    }
    private void OnMove(object s, MouseEventArgs e)
    {
        var i = e.LeftButton == MouseButtonState.Pressed ? null : At(e.GetPosition(Box));
        if (i is null) { _hover.Stop(); _hovered = null; if (_popup.IsOpen && !_byKey && !_leave.IsEnabled) _leave.Start(); return; }
        _leave.Stop(); if (_popup.IsOpen && _card.Current?.Start == i.Start) return;
        if (_hovered?.Start != i.Start || !_hover.IsEnabled) { _hovered = i; _hover.Stop(); _hover.Start(); }
    }

    private sealed class Layer(EditorBox owner) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            // Between a change of the text and its layout the line numbers are the old ones: draw again when the layout is done.
            try { Draw(dc); } catch (ArgumentOutOfRangeException) { if (_again) return; _again = true; Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { InvalidateVisual(); Dispatcher.BeginInvoke(DispatcherPriority.Background, () => _again = false); }); }
        }
        private bool _again;

        private void Draw(DrawingContext dc)
        {
            var box = owner.Box; if (!box.IsLoaded || ActualHeight < 1) return; var text = box.Text;
            int first = box.GetFirstVisibleLineIndex(), last = box.GetLastVisibleLineIndex(); if (first < 0 || last < 0) return;
            // WPF counts line breaks differently in its line numbers and in its characters: line numbers only say roughly what is visible, places come from the characters.
            var slack = 2 * last + 200; var from = box.GetCharacterIndexFromLineIndex(first) - slack; var to = box.GetCharacterIndexFromLineIndex(last) + box.GetLineLength(last) + slack;
            foreach (var i in owner.Issues)
            {
                if (i.End < from || i.Start > to || i.End > text.Length || !owner.Visible(i)) continue;
                var pen = new Pen(Make.Brush(Make.BrushOf(i.Kind)), 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                var end = Math.Max(i.End, i.Start + 1);
                for (var k = i.Start; k < end;)
                {   // one piece per line
                    var l = box.GetRectFromCharacterIndex(k); if (l.IsEmpty) break;
                    if (l.Bottom < 0 || l.Y > ActualHeight) { if (l.Y > ActualHeight) break; }
                    int stop = k + 1, high = end;       // the last character on the same line
                    while (stop < high) { var mid = (stop + high + 1) / 2; if (Math.Abs(box.GetRectFromCharacterIndex(mid - 1).Y - l.Y) < 1) stop = mid; else high = mid - 1; }
                    var x2 = box.GetRectFromCharacterIndex(stop - 1, true).X;
                    if (l.Bottom >= 0) Wave(dc, pen, l.X, Math.Max(x2, l.X + 5), l.Bottom - 3);
                    k = stop;
                }
            }
            if (owner._ghost.Length > 0 && owner._ghostAt <= text.Length)
            {
                var r = box.GetRectFromCharacterIndex(owner._ghostAt); if (r.IsEmpty) return;
                var f = new FormattedText(owner._ghost, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(box.FontFamily, box.FontStyle, box.FontWeight, box.FontStretch), box.FontSize, Make.Brush(Make.Text3), VisualTreeHelper.GetDpi(this).PixelsPerDip) { LineHeight = 26 };
                var room = box.ActualWidth - r.X - 24; if (f.Width <= room) dc.DrawText(f, new Point(r.X, r.Y));
                else
                {   // the rest goes to the next line
                    var words = owner._ghost.Split(' '); var head = ""; var n = 0; while (n < words.Length) { var t = head + (n > 0 ? " " : "") + words[n]; f = new FormattedText(t, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(box.FontFamily, box.FontStyle, box.FontWeight, box.FontStretch), box.FontSize, Make.Brush(Make.Text3), 1); if (f.Width > room) break; head = t; n++; }
                    foreach (var (part, x, y) in new[] { (head, r.X, r.Y), (string.Join(' ', words[n..]), box.Padding.Left + 3, r.Y + r.Height) })
                        dc.DrawText(new FormattedText(part, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(box.FontFamily, box.FontStyle, box.FontWeight, box.FontStretch), box.FontSize, Make.Brush(Make.Text3), 1), new Point(x, y));
                }
            }
        }
        private static void Wave(DrawingContext dc, Pen pen, double x1, double x2, double y)
        {
            var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(new Point(x1, y), false, false); var up = true; for (var x = x1 + 2.5; x < x2; x += 2.5) { c.LineTo(new Point(x, up ? y - 2.2 : y), true, true); up = !up; } }
            g.Freeze(); dc.DrawGeometry(null, pen, g);
        }
    }
}
