using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WriteLark.App.Services;
using WriteLark.App.Ui;
using WriteLark.Contracts;

namespace WriteLark.App.Desktop;

/// <summary>
/// What is drawn over other programs: a sheet with the underlines that lets every click through, a round badge and the
/// correction card. None of them ever takes the focus. Methods may be called from any thread; positions are real pixels.
/// </summary>
public sealed class Overlay
{
    private readonly Dispatcher _ui; private readonly bool _trial; private readonly Engine _engine;
    private Sheet? _sheet; private Window? _cardWindow, _badgeWindow, _ghostWindow; private IssueCard? _card; private TextBlock? _badgeText, _ghostText; private Border? _badge; private Keys? _keys;
    public Action<Issue, Fix>? Accepted; public Action<Issue>? Ignored, Learned; public Action? PanelAsked, OffAsked; public Action<bool>? GhostKey;
    /// <summary>(text, context, put back, closed)</summary>
    public Action<string, FieldContext, Func<string, Task<bool>>, Action>? PanelRequested;
    public Rect? CardAt { get; private set; }
    public Issue? CardIssue { get; private set; }
    private HashSet<nint> _own = [];
    public bool Owns(nint w) => _own.Contains(w);

    public Overlay(Dispatcher ui, Engine engine, bool trial) => (_ui, _engine, _trial) = (ui, engine, trial);
    private void On(Action a) => _ui.BeginInvoke(DispatcherPriority.Render, a);

    private Window Make1(UIElement content, bool through)
    {
        var w = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Focusable = false, ResizeMode = ResizeMode.NoResize, Content = content, Left = -9999, Top = -9999, Width = 10, Height = 10, Title = "WriteLark overlay" };
        w.SourceInitialized += (_, _) => { var h = new WindowInteropHelper(w).Handle; _own = [.. _own, h]; Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x08000000 | 0x80 | (through ? 0x20 : 0)); };        // never active, not in Alt+Tab, click-through
        return w;
    }
    /// <summary>In real pixels, whatever the scale of the screen.</summary>
    private static void Move(Window w, Rect r) { if (!w.IsVisible) w.Show(); Native.SetWindowPos(new WindowInteropHelper(w).Handle, -1, (int)r.X, (int)r.Y, Math.Max(1, (int)r.Width), Math.Max(1, (int)r.Height), 0x10 | 0x200); }
    private static double Scale(Window w) => VisualTreeHelper.GetDpi(w).DpiScaleX;

    public void Show(Rect bounds, IReadOnlyList<Watcher.Place> places, int count, CheckResult? r, bool badge) => On(() =>
    {
        _sheet ??= new Sheet(); _sheet.Window ??= Make1(_sheet, true); if (bounds.Width < 4 || bounds.Height < 4) return;
        if (places.Count > 0) { Move(_sheet.Window, bounds); _sheet.Set(bounds, places, Scale(_sheet.Window)); } else _sheet.Window.Hide();
        if (!badge || bounds.Width < 200 || bounds.Height < 60) { _badgeWindow?.Hide(); return; }
        if (_badgeWindow is null)
        {
            _badgeText = new TextBlock { Foreground = Brushes.White, FontSize = 11, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _badge = new Border { CornerRadius = new CornerRadius(12), Child = _badgeText, Opacity = .9, Cursor = Cursors.Hand }; System.Windows.Automation.AutomationProperties.SetName(_badge, "文雀"); _badge.MouseLeftButtonUp += (_, _) => PanelAsked?.Invoke();
            var menu = new ContextMenu(); void Add(string t, Action a) { var i = new MenuItem { Header = t }; i.Click += (_, _) => a(); menu.Items.Add(i); } Add("在这个软件里关闭检查", () => OffAsked?.Invoke()); Add("暂停检查", () => _engine.SetPaused(true)); _badge.ContextMenu = menu; _badgeWindow = Make1(_badge, false);
        }
        _badgeText!.Text = count == 0 ? "✓" : count > 99 ? "99+" : count.ToString(); _badge!.Background = count == 0 ? new SolidColorBrush(Color.FromRgb(0x0A, 0x7F, 0x65)) : new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));
        _badge.ToolTip = (r is null ? "文雀" : $"{(r.Tone.Auto ? "自动：" : "")}{Modes.NameOf(r.Tone.Mode)} · {(r.Tone.Mode == WritingMode.Academic ? "学术浓度" : "正式度")} {r.Tone.Level}") + "\n点一下：检查、改写、接下来写什么\n右键：关闭或暂停";
        if (!_badgeWindow.IsVisible) _badgeWindow.Show(); var k = Scale(_badgeWindow); Move(_badgeWindow, new Rect(bounds.Right - 48 * k, bounds.Bottom - 40 * k, 24 * k, 24 * k));
    });

    public void Clear() => On(() => _sheet?.Window?.Hide());
    public void Hide() { CloseCard(); HideGhost(); On(() => { _sheet?.Window?.Hide(); _badgeWindow?.Hide(); }); }

    public void OpenCard(Issue i, Rect at, string position) => On(() =>
    {
        if (_card is null)
        {
            _card = new IssueCard(); _card.Accepted += (x, f) => Accepted?.Invoke(x, f); _card.Ignored += x => Ignored?.Invoke(x); _card.Learned += x => Learned?.Invoke(x); _cardWindow = Make1(_card, false);
        }
        _card.Show(i, position); if (!_cardWindow!.IsVisible) _cardWindow.Show(); var k = Scale(_cardWindow); _card.Measure(new Size(420, 700)); double w = _card.DesiredSize.Width * k, h = _card.DesiredSize.Height * k;
        var screen = Native.WorkAreaAt((int)at.X, (int)at.Y); var x0 = Math.Max(screen.Left, Math.Min(at.X - 14 * k, screen.Right - w)); var y = at.Bottom + 1; if (y + h > screen.Bottom) y = Math.Max(screen.Top, at.Top - h - 1);
        CardAt = new Rect(x0, y, w, h); CardIssue = i; Move(_cardWindow, CardAt.Value);
    });
    public void CloseCard() { if (CardIssue is null) return; CardIssue = null; CardAt = null; On(() => { if (CardIssue is null) _cardWindow?.Hide(); }); }

    /// <summary>Beside the caret if it fits, else in a small bubble below. False = Tab could not be reserved for it.</summary>
    public bool ShowGhost(string text, Rect at, Rect bounds, string font, double size) => _ui.Invoke(() =>
    {
        _keys ??= new Keys(a => GhostKey?.Invoke(a)); if (!_trial && !_keys.Take()) return false;
        _ghostText ??= new TextBlock { TextWrapping = TextWrapping.Wrap, Padding = new Thickness(0) }; var box = _ghostWindow?.Content as Border ?? new Border { Child = _ghostText }; _ghostWindow ??= Make1(box, true); if (!_ghostWindow.IsVisible) _ghostWindow.Show(); var k = Scale(_ghostWindow);
        _ghostText.Text = text; _ghostText.FontFamily = new FontFamily((font.Length > 0 ? font + ", " : "") + "Segoe UI"); _ghostText.FontSize = size > 5 ? size : Math.Max(10, at.Height / k * .72); _ghostText.TextWrapping = TextWrapping.NoWrap; _ghostText.Measure(new Size(4000, 200));
        double w = _ghostText.DesiredSize.Width * k, h = _ghostText.DesiredSize.Height * k;
        if (at.Right + w < bounds.Right - 8) { box.Background = Brushes.Transparent; box.BorderThickness = new(0); box.Padding = new(0); _ghostText.Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x92, 0x9C)); Move(_ghostWindow, new Rect(at.Right, at.Top + (at.Height - h) / 2, w + 2, h)); }
        else
        {
            box.SetResourceReference(Border.BackgroundProperty, Make.Surface); box.SetResourceReference(Border.BorderBrushProperty, Make.Line); box.BorderThickness = new(1); box.CornerRadius = new(6); box.Padding = new(8, 4, 8, 5); _ghostText.FontSize = 13; _ghostText.TextWrapping = TextWrapping.Wrap; _ghostText.SetResourceReference(TextBlock.ForegroundProperty, Make.Text2); _ghostText.Text = text.Trim() + "   Tab"; box.Measure(new Size(380, 300));
            w = box.DesiredSize.Width * k; h = box.DesiredSize.Height * k; Move(_ghostWindow, new Rect(Math.Max(bounds.Left, Math.Min(at.X, bounds.Right - w - 4)), at.Bottom + 3, w, h));
        }
        return true;
    });
    public void HideGhost() => On(() => { _keys?.Release(); _ghostWindow?.Hide(); });

    public void OpenPanel(string text, FieldContext c, Func<string, Task<bool>> putBack, Action closed) => On(() => PanelRequested?.Invoke(text, c, putBack, closed));

    public FrameworkElement? TrialPart(string name) => name switch { "sheet" => _sheet, "card" => _card, "ghost" => _ghostWindow?.Content as FrameworkElement, _ => _badge };
    public void Dispose() { _keys?.Dispose(); foreach (var w in new[] { _sheet?.Window, _cardWindow, _badgeWindow, _ghostWindow }) w?.Close(); }

    private sealed class Sheet : FrameworkElement
    {
        public Window? Window; private Rect _bounds; private IReadOnlyList<Watcher.Place> _places = []; private double _scale = 1;
        public void Set(Rect bounds, IReadOnlyList<Watcher.Place> places, double scale) { (_bounds, _places, _scale) = (bounds, places, scale); InvalidateVisual(); }
        protected override void OnRender(DrawingContext dc)
        {
            foreach (var p in _places)
            {
                var pen = new Pen(Make.Brush(Make.BrushOf(p.Issue.Kind)), 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                foreach (var r in p.Rects)
                {
                    double x1 = Math.Max(0, (r.Left - _bounds.Left) / _scale), x2 = Math.Min(_bounds.Width, r.Right - _bounds.Left) / _scale, y = (r.Bottom - _bounds.Top) / _scale - 1; if (y < 2 || y > _bounds.Height / _scale || x2 <= x1) continue;
                    var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(new Point(x1, y), false, false); var up = true; for (var x = x1 + 2.5; x < Math.Max(x2, x1 + 5); x += 2.5) { c.LineTo(new Point(x, up ? y - 2.2 : y), true, true); up = !up; } } g.Freeze(); dc.DrawGeometry(null, pen, g);
                }
            }
        }
    }

    /// <summary>Tab and Esc belong to us only while grey text is on the screen; plain hotkeys, no keyboard hook.</summary>
    private sealed class Keys : IDisposable
    {
        private readonly HwndSource _w = new(new HwndSourceParameters("WriteLarkGhost") { ParentWindow = -3, Width = 0, Height = 0, WindowStyle = 0 }); private bool _on;
        public Keys(Action<bool> pressed) => _w.AddHook((nint _, int msg, nint id, nint _, ref bool _) => { if (msg == 0x0312) { Release(); pressed(id == 1); } return 0; });
        public bool Take() { if (_on) return true; if (!RegisterHotKey(_w.Handle, 1, 0, 0x09)) return false; RegisterHotKey(_w.Handle, 2, 0, 0x1B); return _on = true; }
        public void Release() { if (!_on) return; UnregisterHotKey(_w.Handle, 1); UnregisterHotKey(_w.Handle, 2); _on = false; }
        public void Dispose() { Release(); _w.Dispose(); }
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool RegisterHotKey(nint w, int id, uint mods, uint key);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint w, int id);
    }
}
