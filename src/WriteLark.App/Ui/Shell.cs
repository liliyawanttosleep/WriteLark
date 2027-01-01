using System.Windows;
using System.Windows.Controls;
using Hardcodet.Wpf.TaskbarNotification;
using WriteLark.Ai;
using WriteLark.App.Bridge;
using WriteLark.App.Desktop;
using WriteLark.App.Services;
using WriteLark.Contracts;
using Wpf.Ui.Appearance;

namespace WriteLark.App.Ui;

/// <summary>Owns everything that lives as long as the program: engine, tray icon, bridge, windows.</summary>
public sealed class Shell
{
    private readonly App _app; private readonly AppPaths _paths; private readonly bool _trial;
    private readonly BridgeServer _bridge; private readonly SettingsStore _settings;
    private HotkeyListener? _keys; private TaskbarIcon? _tray; private MainWindow? _main; private Window? _tone;
    private Overlay? _overlay; private Watcher? _watcher;
    public Engine Engine { get; }
    internal Watcher Watcher => _watcher!; internal Overlay Overlay => _overlay!;
    public bool Quitting { get; private set; }
    public bool HotkeyTaken { get; private set; }
    public int BrowserCount => _bridge.ClientCount;

    public Shell(App app, AppPaths paths, string pipe, bool trial)
    {
        (_app, _paths, _trial) = (app, paths, trial); _settings = new SettingsStore(paths.Settings); Engine = new Engine(paths, _settings);
        _bridge = new BridgeServer(new Api(Engine, () => _app.Dispatcher.BeginInvoke(ShowMain), () => _app.Dispatcher.InvokeAsync(GrabAsync).Task.Unwrap()), pipe);
        Engine.Refresh += () => _bridge.Push(new { type = "refresh" });
        _settings.Changed += (a, b) => _app.Dispatcher.BeginInvoke(() => { if (a.Theme != b.Theme) ApplyTheme(); if (a.Hotkey != b.Hotkey && _keys is not null) HotkeyTaken = !_keys.Set(b.Hotkey); });
    }

    public void Start(bool background)
    {
        ApplyTheme();
        try { _bridge.Start(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppLog.Error("pipe", e); }
        if (!_trial)
        {
            NativeHostRegistrar.Register(_paths); MakeTray(); _keys = new HotkeyListener(); HotkeyTaken = !_keys.Set(_settings.Current.Hotkey); _keys.Pressed += Quick;
        }
        else _ = new Dev.TrialDriver(_paths.Data, this);
        _overlay = new Overlay(_app.Dispatcher, Engine, _trial) { PanelRequested = (text, c, back, closed) => QuickOn(text, c, back, closed) }; _watcher = new Watcher(Engine, _overlay, _trial);
        _ = Task.Run(async () => { try { await Engine.CheckAsync("Hello there.", new(DocId: "warm"), false, default); } catch (Exception e) { AppLog.Error("warm", e); } });
        if (!background) ShowMain(); else TrimSoon();
    }

    private void ApplyTheme()
    {
        var dark = _settings.Current.Theme == "dark" || _settings.Current.Theme == "system" && ApplicationThemeManager.GetSystemTheme() is SystemTheme.Dark or SystemTheme.Glow or SystemTheme.CapturedMotion;
        if (_settings.Current.Theme == "system" && !dark || _settings.Current.Theme == "light") dark = false;
        ApplicationThemeManager.Apply(dark ? ApplicationTheme.Dark : ApplicationTheme.Light, Wpf.Ui.Controls.WindowBackdropType.None, false);
        _app.Resources["LarkBrush"] = new System.Windows.Media.SolidColorBrush(dark ? System.Windows.Media.Color.FromRgb(0x4C, 0xD6, 0xB2) : System.Windows.Media.Color.FromRgb(0x0A, 0x7F, 0x65));
    }

    private static void TrimSoon() => _ = Task.Delay(8000).ContinueWith(_ => GC.Collect(2, GCCollectionMode.Aggressive, true, true), TaskScheduler.Default);

    public void ShowMain() => Show(false);
    public void Show(bool settings)
    {
        _main ??= new MainWindow(Engine, this); _main.Go(settings); _main.Show(); if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        if (!_trial) _main.Activate(); if (!settings) _main.Writer.Editor.Box.Focus();
    }
    public MainWindow Main => _main ??= new MainWindow(Engine, this);

    private void MakeTray()
    {
        _tray = new TaskbarIcon { IconSource = AppIcon.Image, ToolTipText = "文雀 WriteLark", NoLeftClickDelay = true, MenuActivation = PopupActivationMode.RightClick, ContextMenu = new ContextMenu() };
        _tray.TrayLeftMouseUp += (_, _) => ToggleTone(); _tray.TrayMouseDoubleClick += (_, _) => ShowMain(); _tray.ContextMenu.Opened += (_, _) => FillMenu(); FillMenu();
    }

    private void FillMenu()
    {
        var items = _tray!.ContextMenu!.Items; items.Clear();
        void Add(string text, Action act, bool? on = null) { var i = new MenuItem { Header = text, IsCheckable = on is not null, IsChecked = on == true }; i.Click += (_, _) => act(); items.Add(i); }
        Add("打开写作窗口", ShowMain); Add("场景和正式度…", ToggleTone); items.Add(new Separator());
        Add("暂停检查", () => Engine.SetPaused(!Engine.Paused), Engine.Paused); Add("续写建议", () => _settings.Update(s => s with { Completion = !s.Completion }), _settings.Current.Completion);
        items.Add(new Separator()); if (BrowserCount == 0) Add("安装浏览器扩展…", () => { Show(true); SettingsView.StartBrowserSetup(_paths.Extension); }); Add("设置", () => Show(true)); Add("退出", Quit);
    }

    /// <summary>The slider in the lower right corner, one click away.</summary>
    private void ToggleTone()
    {
        if (_tone is not null) { _tone.Close(); return; }
        var picker = new TonePicker(Engine) { Width = 320, Now = () => Engine.LastTone ?? new Tone(WritingMode.General, 50, true, "写作时按内容判断") };
        var w = _tone = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = System.Windows.Media.Brushes.Transparent, ShowInTaskbar = false, Topmost = true, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, Title = "文雀 · 语气", Content = Make.Card(Make.Stack(picker, Make.Row(Make.Act("写作窗口", ShowMain), Make.Act("设置", () => Show(true))).Gap(top: 12))).Res(Border.BackgroundProperty, Make.Surface).Gap(12, 12, 12, 12) };
        w.Loaded += (_, _) => { var a = SystemParameters.WorkArea; w.Left = a.Right - w.ActualWidth; w.Top = a.Bottom - w.ActualHeight; w.Activate(); }; w.Deactivated += (_, _) => { if (_tone == w) w.Close(); }; w.Closed += (_, _) => _tone = null; w.Show();
    }

    /// <summary>The hotkey: the selected text of whatever program is in front, read directly or through the clipboard.</summary>
    private async void Quick()
    {
        try
        {
            var front = Native.GetForegroundWindow(); Native.GetWindowThreadProcessId(front, out var pid); if (pid == Environment.ProcessId) return;
            if (_watcher is not null && await _watcher.PanelForSelectionAsync()) return;
            if (!await CopyToPanelAsync(front, pid) && (_watcher is null || !await _watcher.PanelAsync())) ShowMain();
        }
        catch (Exception e) { AppLog.Error("hotkey", e); }
    }

    /// <summary>The button in a drawn document. Only with a browser in front, because it presses Ctrl+C there.</summary>
    private async Task<bool> GrabAsync()
    {
        if (_trial) return false; var front = Native.GetForegroundWindow(); Native.GetWindowThreadProcessId(front, out var pid);
        return AppTarget.IsBrowser(AppTarget.NameOf(pid)) && await CopyToPanelAsync(front, pid);
    }

    private async Task<bool> CopyToPanelAsync(nint front, int pid)
    {
        var text = await Paste.SelectionAsync(); if (!Core.TextTools.HasEnglish(text)) return false;
        QuickOn(text, new FieldContext(App: AppTarget.NameOf(pid), Title: Native.TitleOf(front), DocId: "quick:" + front), async t => { if (!Native.IsWindow(front)) return false; Native.SetForegroundWindow(front); await Task.Delay(150); return Native.GetForegroundWindow() == front && Paste.Into(t); });
        return true;
    }

    public void QuickOn(string text, FieldContext context, Func<string, Task<bool>>? putBack, Action? closed = null) { var p = new QuickPanel(Engine, text, context, putBack); p.Closed += (_, _) => closed?.Invoke(); p.Show(); }

    public async void Quit()
    {
        if (Quitting) return; Quitting = true; _tray?.Dispose(); _keys?.Dispose(); _watcher?.Dispose(); _overlay?.Dispose(); foreach (var w in _app.Windows.OfType<Window>().ToList()) w.Close();
        try { await Task.WhenAny(Task.WhenAll(_bridge.DisposeAsync().AsTask(), Engine.DisposeAsync().AsTask()), Task.Delay(4000)); } catch (Exception e) { AppLog.Error("quit", e); }
        _app.Shutdown();
    }
}
