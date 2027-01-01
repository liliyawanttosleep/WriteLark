using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using WriteLark.Ai;
using WriteLark.App.Services;
using WriteLark.Contracts;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using PasswordBox = Wpf.Ui.Controls.PasswordBox;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;

namespace WriteLark.App.Ui;

public sealed class SettingsView : ScrollViewer
{
    private readonly Engine _engine;
    private readonly Shell _shell;
    private readonly StackPanel _page = new() { MaxWidth = 820, HorizontalAlignment = HorizontalAlignment.Stretch };
    private CancellationTokenSource? _download;
    private string _progress = ""; private double _part;

    public SettingsView(Engine engine, Shell shell)
    {
        (_engine, _shell) = (engine, shell); Content = _page; VerticalScrollBarVisibility = ScrollBarVisibility.Auto; Padding = new Thickness(0, 0, 14, 0); Focusable = false;
        Loaded += (_, _) => { Fill(); _engine.Local.StateChanged -= Later; _engine.Local.StateChanged += Later; }; Unloaded += (_, _) => _engine.Local.StateChanged -= Later;
    }
    private void Later() => Dispatcher.BeginInvoke(() => { if (!IsKeyboardFocusWithin) Fill(); });
    private void Set(Func<AppSettings, AppSettings> f) => _engine.Settings.Update(f);
    private static TextBlock Head(string t) => Make.Label(t, 16, Make.Text1, true).Gap(top: 18, bottom: 8);

    private void Fill()
    {
        var s = _engine.Settings.Current; var at = VerticalOffset; _page.Children.Clear();
        _page.Children.Add(Head("检查").Gap(bottom: 8));
        _page.Children.Add(Make.Setting("边写边检查", "关掉后只在点按钮或按快捷键时检查", Make.Switch(s.Live, v => Set(x => x with { Live = v }))));
        _page.Children.Add(Make.Setting("用本地模型深入检查", "能发现时态、冠词、混用词等需要理解句意的错误；只在本机运行", Make.Switch(s.Deep, v => Set(x => x with { Deep = v }))));
        _page.Children.Add(Make.Setting("续写建议", "停顿时在光标后显示灰色文字，Tab 接受，Esc 取消；只在本机运行", Make.Switch(s.Completion, v => Set(x => x with { Completion = v }))));
        _page.Children.Add(Make.Setting("在 Word 里检查", "不改动 Word 设置，也不安装加载项", Make.Switch(s.InWord, v => Set(x => x with { InWord = v }))));
        _page.Children.Add(Make.Setting("在其他桌面软件里检查", "读不到文字的软件可以选中后按快捷键", Make.Switch(s.InApps, v => Set(x => x with { InApps = v }))));

        _page.Children.Add(Head("用哪个模型改写"));
        var from = new ComboBox { Width = 250 }; System.Windows.Automation.AutomationProperties.SetAutomationId(from, "Source"); foreach (var (v, n) in new[] { (AiSource.Auto, "自动选择（推荐）"), (AiSource.Local, "只用本地模型"), (AiSource.Api, "只用 API") }) from.Items.Add(new ComboBoxItem { Content = n, Tag = v, IsSelected = v == s.UsedSource });
        from.SelectionChanged += (_, _) => { Set(x => x with { Source = (AiSource)((ComboBoxItem)from.SelectedItem).Tag }); Dispatcher.BeginInvoke(Fill); };
        var down = _engine.Assistant.Down; _page.Children.Add(Make.Setting("改写、建议和接下来写什么", (s.UsedSource, s.ApiUrl.Length > 0 && s.ApiModel.Length > 0) switch
        {
            (AiSource.Auto, true) => $"现在用 API（{s.ApiModel}），连不上时自动换成本地模型" + (down.Length > 0 ? "。刚才" + down + "，暂时用本地模型" : ""), (AiSource.Auto, false) => "没有填 API，现在用本地模型；填好 API 后会自动优先用它",
            (AiSource.Api, false) => "还没有填 API，请在下面填写", (AiSource.Api, true) => $"只用 API（{s.ApiModel}），连不上时会提示", _ => "文字不会离开这台电脑"
        } + "。打字时的检查和续写始终只用本地模型。", from));
        _page.Children.Add(Head("本地模型")); _page.Children.Add(ModelCard());
        _page.Children.Add(Head("API（可选）")); _page.Children.Add(ApiCard(s));

        _page.Children.Add(Head("浏览器")); _page.Children.Add(BrowserCard());
        _page.Children.Add(Head("程序"));
        var start = Make.Switch(false, v => { try { Startup.Set(v, _engine.Paths); } catch (Exception e) { AppLog.Error("startup", e); Fill(); } }); _ = Task.Run(() => Startup.IsEnabled).ContinueWith(t => { if (t.IsCompletedSuccessfully) start.IsChecked = t.Result; }, TaskScheduler.FromCurrentSynchronizationContext());
        _page.Children.Add(Make.Setting("开机自动启动", "登录后静静待在右下角", start));
        var key = new TextBox { Text = s.Hotkey, Width = 170, IsReadOnly = true, ClearButtonEnabled = false }; var keyNote = "选中文字后按下，就能在任何软件里检查和改写" + (_shell.HotkeyTaken ? "。这个组合已被别的程序占用，请换一个" : "");
        key.PreviewKeyDown += (_, e) =>
        {
            var k = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key; if (k == System.Windows.Input.Key.Tab) return; e.Handled = true;
            if (k is System.Windows.Input.Key.Back or System.Windows.Input.Key.Delete) { Set(x => x with { Hotkey = "" }); key.Text = ""; return; }
            var h = new Hotkey(System.Windows.Input.Keyboard.Modifiers, k); if (h.IsValid) { key.Text = h.ToString(); Set(x => x with { Hotkey = key.Text }); Dispatcher.BeginInvoke(Fill); }
        };
        _page.Children.Add(Make.Setting("快捷键", keyNote, key));
        var theme = new ComboBox { Width = 170 }; foreach (var (id, name) in new[] { ("system", "跟随系统"), ("light", "浅色"), ("dark", "深色") }) theme.Items.Add(new ComboBoxItem { Content = name, Tag = id, IsSelected = s.Theme == id }); theme.SelectionChanged += (_, _) => Set(x => x with { Theme = (string)((ComboBoxItem)theme.SelectedItem).Tag });
        _page.Children.Add(Make.Setting("外观", "", theme));

        _page.Children.Add(Head("词典与例外"));
        var word = new TextBox { PlaceholderText = "输入单词，回车加入", Width = 220 }; word.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { _engine.Learn(word.Text); Fill(); } };
        _page.Children.Add(Make.Setting("我的词典", $"{s.Words.Count} 个词，不再提示拼写", word)); if (s.Words.Count > 0) _page.Children.Add(Chips(s.Words, w => Set(x => x with { Words = x.Words.Where(o => o != w).ToList() })));
        if (s.OffAt.Count > 0) { _page.Children.Add(Make.Label("以下网站和软件已关闭检查", 13, Make.Text2).Gap(top: 8, bottom: 4)); _page.Children.Add(Chips(s.OffAt, w => _engine.SetOff(w, false))); }
        if (s.Locks.Count > 0) { _page.Children.Add(Make.Label("以下网站和软件固定了语气", 13, Make.Text2).Gap(top: 8, bottom: 4)); _page.Children.Add(Chips(s.Locks.Keys.ToList(), w => _engine.SetTone(w, null, null))); }
        _page.Children.Add(Make.Label($"文雀 WriteLark {typeof(SettingsView).Assembly.GetName().Version!.ToString(3)} · 设置和词典都在程序文件夹的 data 里，可以整体拷走。", 12, Make.Text3).Gap(top: 18, bottom: 16));
        ScrollToVerticalOffset(at);
    }

    private WrapPanel Chips(IReadOnlyList<string> items, Action<string> remove)
    {
        var p = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var i in items.Take(200)) { var b = Make.Act(i.Replace("app:", "") + "  ×", () => { remove(i); Fill(); }, tip: "移除"); b.Padding = new Thickness(8, 3, 8, 3); b.Margin = new Thickness(0, 0, 6, 6); p.Children.Add(b); }
        return p;
    }

    private FrameworkElement ModelCard()
    {
        var file = _engine.Models.File; var has = file is not null && File.Exists(file); var pick = Make.Act("选择已有的 GGUF 文件", () => { var d = new Microsoft.Win32.OpenFileDialog { Filter = "GGUF 模型|*.gguf" }; if (d.ShowDialog() == true) { Set(x => x with { ModelPath = d.FileName }); Fill(); } });
        var folder = Make.Setting("模型文件夹", _engine.Models.Folder + "　放进去的 GGUF 模型会自动出现；LM Studio 和 Ollama 已有的也会找到", Make.Row(Make.Act("打开", () => { Directory.CreateDirectory(_engine.Models.Folder); Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_engine.Models.Folder}\"")); }), Make.Act("更换", () => { var d = new Microsoft.Win32.OpenFolderDialog { Title = "选择存放模型的文件夹" }; if (d.ShowDialog() == true) { Set(x => x with { ModelFolder = d.FolderName }); _engine.Models.Library.Refresh(); Fill(); } }), Make.Act("重新搜寻", () => { _engine.Models.Library.Refresh(); Fill(); })));
        if (_download is not null)
        {
            var bar = new ProgressBar { Maximum = 1, Value = _part }; var say = Make.Label(_progress, 12, Make.Text2);
            _tick = () => { bar.Value = _part; say.Text = _progress; }; return Make.Card(Make.Stack(Make.Label("正在下载 " + ModelStore.Title), bar.Gap(top: 8, bottom: 6), say, Make.Act("暂停下载", () => _download?.Cancel()).Gap(top: 8)));
        }
        if (!has) return Make.Stack(Make.Card(Make.Stack(Make.Label("没有找到本地模型"), Make.Label("推荐 " + ModelStore.Title + "。需要约 4 GB 显存；没有独立显卡也能用，但较慢。安装前仍可使用基础拼写和语法检查。", 12, Make.Text2).Gap(top: 2, bottom: 10), Make.Row(Make.Act("下载推荐模型", Download, SymbolRegular.ArrowDownload24, true), pick), Make.Label(_progress, 12, "SpellBrush"))).Gap(bottom: 6), folder);
        var state = _engine.Local.State switch { LocalState.Ready => "已就绪", LocalState.Loading => "加载中…", LocalState.Failed => "没有启动成功：显存可能不够", _ => "待命，写英文时自动加载" };
        var idle = new ComboBox { Width = 120 }; foreach (var m in new[] { 5, 10, 30, 120 }) idle.Items.Add(new ComboBoxItem { Content = m < 60 ? $"{m} 分钟" : "2 小时", Tag = m, IsSelected = m == _engine.Settings.Current.ModelIdleMinutes }); idle.SelectionChanged += (_, _) => Set(x => x with { ModelIdleMinutes = (int)((ComboBoxItem)idle.SelectedItem).Tag });
        var found = _engine.Models.Library.Found; var own = _engine.Settings.Current.ModelPath; var which = new ComboBox { MinWidth = 330 }; System.Windows.Automation.AutomationProperties.SetAutomationId(which, "Model"); which.Items.Add(new ComboBoxItem { Content = "自动选择（按显存挑最合适的）", Tag = "", IsSelected = own.Length == 0 });
        foreach (var m in found) which.Items.Add(new ComboBoxItem { Content = $"{m.Name}　{m.Bytes / 1e9:F1} GB" + (m.Score > 0 ? "　已实测" : ""), Tag = m.Path, ToolTip = m.Path, IsSelected = m.Path.Equals(own, StringComparison.OrdinalIgnoreCase) }); if (which.SelectedIndex < 0) which.Items.Add(new ComboBoxItem { Content = Path.GetFileName(own), Tag = own, IsSelected = true });
        which.SelectionChanged += (_, _) => { Set(x => x with { ModelPath = (string)((ComboBoxItem)which.SelectedItem).Tag }); Dispatcher.BeginInvoke(Fill); };
        var loaded = _engine.Local.State == LocalState.Ready && _engine.Local.Loaded.Length > 0 ? _engine.Local.Loaded + "　" : "";
        return Make.Stack(Make.Card(Make.Stack(Make.Label(loaded + state), Make.Label($"找到 {found.Count} 个本地模型。显存不够或太慢时，会自动换小一些的。", 12, Make.Text2).Gap(top: 2, bottom: 10), Make.Row(which, pick))).Gap(bottom: 6), folder, Make.Setting("空闲多久后释放显存", "下次写英文时会重新加载，约 5 到 30 秒", idle));
    }
    private Action? _tick;

    private async void Download()
    {
        var click = UserAction.FromClick("download"); _download = new(); _progress = "正在连接…"; _part = 0; Fill(); var clock = Stopwatch.StartNew(); long first = -1;
        var progress = new Progress<(long Done, string Note)>(p =>
        {
            if (first < 0) { first = p.Done; clock.Restart(); } var speed = (p.Done - first) / Math.Max(.5, clock.Elapsed.TotalSeconds); _part = (double)p.Done / ModelStore.Size;
            _progress = p.Note.Length > 0 ? p.Note : $"{p.Done / 1e9:F2} / {ModelStore.Size / 1e9:F2} GB　{speed / 1e6:F1} MB/s" + (speed > 1e5 ? $"　约剩 {Math.Ceiling((ModelStore.Size - p.Done) / speed / 60)} 分钟" : ""); _tick?.Invoke();
        });
        try { await Task.Run(() => _engine.Models.DownloadAsync(click, progress, _download.Token)); _progress = ""; _engine.Local.Wake(); }
        catch (OperationCanceledException) { _progress = "已暂停，再点下载会接着下。"; }
        catch (Exception e) { AppLog.Error("download", e); _progress = e is CloudException ? e.Message : "下载没有成功"; }
        finally { _download = null; _tick = null; Fill(); }
    }

    private FrameworkElement ApiCard(AppSettings s)
    {
        var providers = new ComboBox { MinWidth = 220 }; providers.Items.Add(new ComboBoxItem { Content = "自定义地址" }); foreach (var p in Providers.All) providers.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p, IsSelected = p.BaseUrl == s.ApiUrl }); if (providers.SelectedIndex < 0) providers.SelectedIndex = 0;
        var url = new TextBox { Text = s.ApiUrl, PlaceholderText = "https://…/v1" }; var key = new PasswordBox { PlaceholderText = s.ApiKey.Length > 0 ? "已保存，要换才填" : "粘贴 API 密钥" };
        var model = new ComboBox { IsEditable = true, Text = s.ApiModel, MinWidth = 260 }; var say = Make.Label("", 12.5, Make.Text2); var kind = new ComboBox { MinWidth = 180 };
        foreach (var (k, n) in new (ApiKind?, string)[] { (null, "自动识别"), (ApiKind.OpenAiCompatible, "OpenAI 兼容"), (ApiKind.Anthropic, "Claude"), (ApiKind.Gemini, "Gemini") }) kind.Items.Add(new ComboBoxItem { Content = n, Tag = k, IsSelected = k == s.ApiType });
        foreach (var (e, n) in new (FrameworkElement, string)[] { (providers, "服务商"), (url, "接口地址"), (key, "API 密钥"), (model, "模型"), (kind, "接口类型") }) System.Windows.Automation.AutomationProperties.SetName(e, n);
        string NameOf(ApiKind k) => k switch { ApiKind.Anthropic => "Claude", ApiKind.Gemini => "Gemini", _ => "OpenAI 兼容" };
        CloudConfig Now() { var typed = key.Password.Trim(); return new(url.Text.Trim(), typed.Length > 0 ? typed : SettingsStore.Unprotect(_engine.Settings.Current.ApiKey), model.Text.Trim(), (kind.SelectedItem as ComboBoxItem)?.Tag as ApiKind? ?? Providers.KindOf(url.Text)); }
        providers.SelectionChanged += (_, _) => { if ((providers.SelectedItem as ComboBoxItem)?.Tag is Provider p) { if (url.Text != p.BaseUrl) { model.Items.Clear(); model.Text = p.SuggestedModel; } url.Text = p.BaseUrl; kind.SelectedIndex = 0; say.Text = "接口类型：" + NameOf(p.Kind); } };
        url.LostFocus += (_, _) => { if (url.Text.Length > 0) say.Text = "接口类型：" + NameOf(Now().Kind); };
        key.PasswordChanged += (_, _) => { if (url.Text.Length == 0 && Providers.GuessFromKey(key.Password) is { } g) { providers.SelectedItem = providers.Items.OfType<ComboBoxItem>().First(i => ReferenceEquals(i.Tag, g)); say.Text = $"看起来是 {g.Name} 的密钥，不对就在上面改"; } };
        var test = Make.Act("读取模型并测试", () => { }); test.Click += async (_, _) =>
        {
            test.IsEnabled = false; say.Text = "正在连接…";
            try { var c = Now(); var list = await Task.Run(() => _engine.Cloud.ModelsAsync(c, UserAction.FromClick("models"), new CancellationTokenSource(30_000).Token)); var chosen = model.Text; model.Items.Clear(); foreach (var m in list) model.Items.Add(m); model.Text = chosen.Length > 0 ? chosen : list.FirstOrDefault() ?? ""; say.Text = $"连接成功，{list.Count} 个模型，接口类型：{NameOf(c.Kind)}"; }
            catch (Exception e) { say.Text = e is CloudException ? e.Message + "。也可以直接填模型名" : "没有连上"; }
            test.IsEnabled = true;
        };
        var save = Make.Act("保存并启用", () =>
        {
            var c = Now(); if (!Providers.IsSafe(c.BaseUrl)) { say.Text = "接口地址要以 https:// 开头（本机地址除外）"; return; } if (c.Model.Length == 0) { say.Text = "还没有选模型"; return; }
            Set(x => x with { CloudOn = true, Source = x.UsedSource == AiSource.Local ? AiSource.Auto : x.UsedSource, ApiUrl = c.BaseUrl, ApiModel = c.Model, ApiType = (kind.SelectedItem as ComboBoxItem)?.Tag as ApiKind?, ApiKey = key.Password.Length > 0 ? SettingsStore.Protect(key.Password.Trim()) : x.ApiKey }); Fill();
        }, primary: true);
        var g = new Grid(); g.ColumnDefinitions.Add(new() { Width = new GridLength(90) }); g.ColumnDefinitions.Add(new()); var row = 0;
        foreach (var (n, e) in new (string, FrameworkElement)[] { ("服务商", providers), ("接口地址", url), ("密钥", key), ("模型", model), ("接口类型", kind) }) { g.RowDefinitions.Add(new() { Height = GridLength.Auto }); g.Children.Add(Make.Label(n, 13).At(row)); e.Margin = new Thickness(0, 0, 0, 8); g.Children.Add(e.At(row++, 1)); }
        return Make.Stack(Make.Label("只有你点按钮时才发送文字。", 12, Make.Text2).Gap(bottom: 6),
            Make.Setting("允许把页面上下文一起发送", "用 API 想“接下来写什么”时，附上正在回复的内容", Make.Switch(s.CloudSeesPage, v => Set(x => x with { CloudSeesPage = v }))),
            Make.Card(Make.Stack(g, Make.Row(test, save), say, Make.Label("密钥用 Windows 加密后保存在本机，换电脑需要重新填写。", 12, Make.Text3).Gap(top: 4))));
    }

    private FrameworkElement BrowserCard()
    {
        var n = _shell.BrowserCount; var steps = Make.Label("点“开始安装”后，扩展页的地址已经复制好，并会打开一个文件夹，里面选中的就是扩展：\n1. 在 Chrome 或 Edge 的地址栏按 Ctrl+V，再按回车\n2. 打开页面上的“开发者模式”\n3. 把选中的 extension 文件夹拖进那个页面\n装好后刷新一次网页。以后扩展会随程序自动更新。", 13, Make.Text2);
        return Make.Card(Make.Stack(Make.Label(n > 0 ? $"已连接 {n} 个浏览器" : "还没有浏览器连接"), steps.Gap(top: 6, bottom: 10), Make.Row(Make.Act("开始安装", () => StartBrowserSetup(_engine.Paths.Extension), primary: true), Make.Act("复制文件夹路径", () => Clipper.Set(_engine.Paths.Extension)))));
    }

    /// <summary>Chrome takes no extension from a program, so the user drops the folder there; everything else is prepared.</summary>
    public static void StartBrowserSetup(string folder)
    {
        Clipper.Set("chrome://extensions"); Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{folder}\""));
    }
}
