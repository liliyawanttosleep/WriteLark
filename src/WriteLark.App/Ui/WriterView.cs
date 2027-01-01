using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using WriteLark.Ai;
using WriteLark.App.Services;
using WriteLark.Contracts;
using WriteLark.Core;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace WriteLark.App.Ui;

/// <summary>Editor on the left; mistakes, rewriting and advice on the right. Used in the main window and in the quick panel.</summary>
public sealed class WriterView : Grid
{
    private readonly Engine _engine;
    private readonly Button _scene; private readonly Popup _tone; private readonly TonePicker _picker;
    private readonly StackPanel _side = new(); private readonly TextBlock _status = Make.Label("", 12, Make.Text2);
    private readonly WrapPanel _acts; private readonly Button _save;
    private CancellationTokenSource? _work;
    private bool _showingResult;
    public EditorBox Editor { get; }

    public WriterView(Engine engine)
    {
        _engine = engine; Editor = new EditorBox(engine);
        RowDefinitions.Add(new() { Height = GridLength.Auto }); RowDefinitions.Add(new()); RowDefinitions.Add(new() { Height = GridLength.Auto });
        ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star), MinWidth = 260 }); ColumnDefinitions.Add(new() { Width = new GridLength(340) });
        _scene = Make.Act("", () => { _picker!.Fill(); _tone!.IsOpen = !_tone.IsOpen; }, SymbolRegular.Options24, tip: "写作场景和正式度"); System.Windows.Automation.AutomationProperties.SetAutomationId(_scene, "Scene");
        _picker = new TonePicker(engine) { Width = 330, Now = () => SceneNow() };
        _tone = new Popup { Child = Make.Card(_picker).Res(Border.BackgroundProperty, Make.Surface), PlacementTarget = _scene, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, VerticalOffset = 4 };
        _save = Make.Act("保存", SaveFile, SymbolRegular.Save24); _save.Visibility = Visibility.Collapsed;
        _acts = Make.Row(_scene,
            Make.Act("打开文件", OpenFile, SymbolRegular.FolderOpen24, tip: "txt、md、tex 直接在这里改；Word 文档会在 Word 里打开，边写边检查"), _save,
            Make.Act("一键修正", () => FixAll(), SymbolRegular.Checkmark24, true, "把列出的拼写和语法问题一次改好，Ctrl+Z 可整体撤销"),
            Make.Act("润色", () => Rewrite("improve"), SymbolRegular.Sparkle24, tip: "改正并优化表达"), Make.Act("更正式", () => Rewrite("formal")), Make.Act("更自然", () => Rewrite("natural")), Make.Act("更简洁", () => Rewrite("concise")), Make.Act("更礼貌", () => Rewrite("polite")), Make.Act("学术化", () => Rewrite("academic")),
            Make.Act("整理格式", Tidy, SymbolRegular.TextAlignLeft24, tip: "统一空格、标点、引号、列表符号和空行，不改任何单词，不用模型"), Make.Act("整体建议", Review, SymbolRegular.DocumentSearch24, tip: "主旨、衔接、句子顺序、重复之处，并给出调整后的版本"), Make.Act("接下来写什么", Next, SymbolRegular.Lightbulb24));
        Children.Add(_acts.At(0, 0, 2).Gap(bottom: 4)); Children.Add(_tone);
        Children.Add(Make.Card(Editor, 0).At(1));
        Children.Add(new ScrollViewer { Content = _side, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(12, 0, 0, 0), Focusable = false }.At(1, 1));
        Children.Add(_status.At(2, 0, 2).Gap(2, 8, 0, 0));
        Editor.Checked += OnText; Editor.Checked += ShowIssues; _engine.Local.StateChanged += Later; _engine.Settings.Changed += OnSettings;
        Unloaded += (_, _) => { _engine.Local.StateChanged -= Later; _engine.Settings.Changed -= OnSettings; }; Loaded += (_, _) => { _engine.Local.StateChanged -= Later; _engine.Local.StateChanged += Later; _engine.Settings.Changed -= OnSettings; _engine.Settings.Changed += OnSettings; ShowIssues(); };
    }

    private void OnSettings(AppSettings a, AppSettings b) => Later();
    private void Later() => Dispatcher.BeginInvoke(ShowIssues);
    private Tone SceneNow() => _engine.ToneFor(Editor.Text, Editor.Context with { DocId = Editor.DocId });

    private void ShowIssues()
    {
        var tone = SceneNow(); _scene.Content = $"{(tone.Auto ? "自动：" : "")}{Modes.NameOf(tone.Mode)} · {(tone.Mode == WritingMode.Academic ? "学术浓度" : "正式度")} {tone.Level}"; _scene.ToolTip = tone.Reason;
        var words = System.Text.RegularExpressions.Regex.Count(Editor.Text, @"[A-Za-z][A-Za-z'’-]*");
        _status.Text = $"{words} 词  ·  " + (_engine.Paused ? "已暂停" : !_engine.Settings.Current.Deep ? "只用快速检查" : _engine.Local.State switch
        {
            LocalState.Ready => _engine.Local.TooSlowForTyping ? "本地模型较慢，打字时只用快速检查" : "本地模型已就绪", LocalState.Loading => "本地模型加载中，先用快速检查", LocalState.NotInstalled => "没有安装本地模型，只用快速检查（可在设置里下载）", LocalState.Failed => "本地模型没有启动成功，只用快速检查", _ => "本地模型待命"
        }) + (_engine.Assistant.UsesCloud ? $"  ·  改写用 {_engine.Assistant.EngineName}（点击时才发送文字）" : "");
        if (_showingResult) return;
        _side.Children.Clear(); if (Environment.TickCount64 < _said.Until) _side.Children.Add(Make.Card(Make.Label(_said.Text, 14, "SpellBrush"), 12).Gap(bottom: 10)); var list = Editor.Issues.OrderBy(i => i.Start).ToList();
        if (Editor.Text.Trim().Length == 0) { _side.Children.Add(Make.Label("在左边写或粘贴英文，停顿一下就会检查。", 14, Make.Text2)); _side.Children.Add(Make.Label("红线是拼写，蓝线是语法，紫线是风格。灰色文字是续写建议，按 Tab 接受。", 13, Make.Text3).Gap(top: 8)); }
        else
        {
            _side.Children.Add(Make.Label(list.Count == 0 ? !_engine.Active(Editor.Context) && Editor.Result is null ? "边写边检查已关闭，点“一键修正”会检查一次" : "暂时没有发现问题" : $"{list.Count} 处建议", 15, Make.Text1, true).Gap(bottom: 8));
            foreach (var i in list.Take(60)) _side.Children.Add(Item(i));
            if (list.Count > 60) _side.Children.Add(Make.Label($"还有 {list.Count - 60} 处，改完前面的会继续列出", 12, Make.Text3));
            if (Editor.Result is { Tips.Count: > 0 } r) { _side.Children.Add(Make.Label("这类文字还可以注意", 14, Make.Text1, true).Gap(top: 12, bottom: 4)); foreach (var t in r.Tips) _side.Children.Add(Make.Label("· " + t, 13, Make.Text2).Gap(bottom: 4)); }
            if (Editor.Result is { Skipped.Count: > 0 } s) { var words2 = string.Join("、", s.Skipped.Take(8).Select(x => x.Split('|')[^1])); _side.Children.Add(Make.Label("已跳过：" + words2, 12, Make.Text3).Gap(top: 12)); _side.Children.Add(Make.Act("重新提示这些", () => { _engine.Checker.Skips.Restore(Editor.DocId); _ = Editor.CheckAsync(); }).Gap(top: 4)); }
        }
    }

    private FrameworkElement Item(Issue i)
    {
        var line = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14 }.Res(TextBlock.ForegroundProperty, Make.Text1);
        line.Inlines.Add(new Run("● ") { Foreground = Make.Brush(Make.BrushOf(i.Kind)), FontSize = 9 });
        if (i.Original.Trim().Length > 0) line.Inlines.Add(new Run(Short(i.Original)) { TextDecorations = TextDecorations.Strikethrough, Foreground = Make.Brush(Make.Text3) });
        if (i.Fixes.Count > 0) { line.Inlines.Add(new Run("  →  ") { Foreground = Make.Brush(Make.Text3) }); line.Inlines.Add(new Run(i.Fixes[0].Text.Trim().Length == 0 ? "删除" : Short(i.Fixes[0].Text)) { FontWeight = FontWeights.SemiBold, Foreground = Make.Brush("LarkBrush") }); }
        var left = Make.Stack(line, Make.Label(string.Join("　", new[] { i.Fixes.FirstOrDefault()?.Gloss ?? "", i.Why == "拼写错误" && i.Fixes is [{ Gloss.Length: > 0 }, ..] ? "" : i.Why }.Where(x => x.Length > 0)), 12, Make.Text2).Gap(top: 2));
        var g = new DockPanel(); if (i.Fixes.Count > 0) { var b = Make.Act("改", () => { Editor.Apply([(i, i.Fixes[0])]); Editor.Box.Focus(); }, tip: "改为 " + i.Fixes[0].Text); System.Windows.Automation.AutomationProperties.SetName(b, "改为 " + i.Fixes[0].Text); DockPanel.SetDock(b, Dock.Right); g.Children.Add(b); }
        g.Children.Add(left.Gap(right: 8)); var card = Make.Card(g, 10).Gap(bottom: 6); card.Cursor = Cursors.Hand; card.MouseLeftButtonUp += (_, _) => { Editor.Box.Focus(); Editor.Open(i); }; return card;
        static string Short(string s) { s = s.Trim(); return s.Length > 60 ? s[..60] + "…" : s; }
    }

    /// <summary>Clicked before the check is through: wait for it, then correct.</summary>
    private async void FixAll()
    {
        var off = !_engine.Active(Editor.Context);
        if ((Editor.Pending || off) && Editor.Text.Trim().Length > 0)
        {
            var text = Editor.Text; Back(); _side.Children.Insert(0, Make.Label("正在检查，马上就改…", 14, Make.Text1, true).Gap(bottom: 8)); var check = Editor.CheckAsync(true);
            for (var n = 0; n < 150 && Editor.Pending; n++) await Task.Delay(100);
            if (Editor.Text != text) return;
        }
        var items = Editor.Issues.Where(i => i.Kind != IssueKind.Style && !i.Unsure && i.Fixes.Count > 0).Select(i => (i, i.Fixes[0])).ToList(); if (items.Count == 0) { if (Editor.Issues.Count > 0) Say("没有必须改的错误。剩下的是风格或不确定的建议，请逐条选择。"); return; }
        Editor.Apply(items); Editor.Box.Focus();
    }

    private (int Start, string Text) Part() => Editor.Box.SelectionLength > 0 && TextTools.HasEnglish(Editor.Box.SelectedText) ? (Editor.Box.SelectionStart, Editor.Box.SelectedText) : (0, Editor.Text);

    private async void Work(string title, Func<CancellationToken, Task> act)
    {
        if (Editor.Text.Trim().Length == 0) return;
        _work?.Cancel(); var stop = _work = new(); _showingResult = true; _side.Children.Clear();
        _side.Children.Add(Make.Label(title, 15, Make.Text1, true)); _side.Children.Add(new ProgressBar { IsIndeterminate = true, Margin = new Thickness(0, 10, 0, 10) }); _side.Children.Add(Make.Act("取消", () => { stop.Cancel(); Back(); }));
        try { await act(stop.Token); }
        catch (OperationCanceledException) { }
        catch (Exception e) { if (e is not CloudException) AppLog.Error("work", e); if (!stop.IsCancellationRequested) { _side.Children.Clear(); _side.Children.Add(Make.Label(e is CloudException ? e.Message : "处理时出错了，请再试一次", 14)); _side.Children.Add(Make.Act("返回", Back).Gap(top: 10)); } }
    }
    /// <summary>The text that the result on show belongs to. When it is gone, so is the result.</summary>
    private (int Start, string Text)? _shown;
    private void OnText() { if (_shown is { } s && (s.Start + s.Text.Length > Editor.Text.Length || string.CompareOrdinal(Editor.Text, s.Start, s.Text, 0, s.Text.Length) != 0)) Back(); }
    /// <summary>A previewed rewrite that was not applied yet: "put back" means it too.</summary>
    public void TakePreview() { if (_take is { } take) take(); }
    private Action? _takeNow; private Action? _take { get => _takeNow; set { _takeNow = value; Previewing?.Invoke(value is not null); } }
    public event Action<bool>? Previewing;
    public void Say(string text) { _said = (text, Environment.TickCount64 + 8000); Back(); }
    private (string Text, long Until) _said = ("", 0);
    private void Back() { _shown = null; _take = null; _showingResult = false; ShowIssues(); }

    private void Rewrite(string goal)
    {
        var click = UserAction.FromClick(goal); var (start, text) = Part(); var tone = SceneNow();
        Work("正在改写…", async ct => { var r = await Task.Run(() => _engine.Assistant.RewriteAsync(click, text, goal, tone, null, ct, Editor.DocId), ct); if (!ct.IsCancellationRequested) ShowDiff(start, text, r, null); });
    }

    private void Tidy()
    {
        var (start, text) = Part(); if (text.Trim().Length == 0) return; var better = Formatter.Tidy(text); _work?.Cancel(); _showingResult = true;
        ShowDiff(start, text, new RewriteResult(better, better == text ? [] : Edits.Diff(text, better), [], "只动格式，不改单词"), null);
    }

    private TextFile? _file;
    private void OpenFile()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Title = "打开要检查的文件", Filter = "文字和文档|*.txt;*.md;*.markdown;*.tex;*.docx;*.doc;*.rtf|所有文件|*.*" }; if (d.ShowDialog() == true) Open(d.FileName);
    }
    /// <summary>Text files open here. A Word document keeps its layout only in Word, where the checks work as well.</summary>
    public void Open(string path)
    {
        if (System.IO.Path.GetExtension(path).ToLowerInvariant() is ".docx" or ".doc" or ".rtf")
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); Say("已交给 Word 打开。在 Word 里会直接划线检查，选中文字后按快捷键可以改写。"); } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Say("没有能打开这个文档的程序"); }
            return;
        }
        if (_file is { } old && Editor.Text != old.Shown && System.Windows.MessageBox.Show($"{System.IO.Path.GetFileName(old.Path)} 有没保存的修改。仍然打开另一个文件？", "文雀", System.Windows.MessageBoxButton.OKCancel) != System.Windows.MessageBoxResult.OK) return;
        var (file, problem) = TextFile.Read(path); if (file is null) { Say(problem); return; }
        _file = file; Editor.ReplaceAll(0, Editor.Text.Length, file.Text); file.Shown = Editor.Text; _save.Visibility = Visibility.Visible; _save.ToolTip = "保存到 " + path; Say("已打开 " + System.IO.Path.GetFileName(path) + "。改好后点“保存”写回原文件。");
    }
    private void SaveFile()
    {
        if (_file is null) return; var problem = _file.Write(Editor.Text); if (problem.Length == 0) _file.Shown = Editor.Text; Say(problem.Length > 0 ? problem : "已保存 " + System.IO.Path.GetFileName(_file.Path));
    }

    private void Review()
    {
        var click = UserAction.FromClick("review"); var (start, text) = Part(); var tone = SceneNow();
        Work("正在通读…", async ct => { var r = await Task.Run(() => _engine.Assistant.ReviewAsync(click, text, tone, ct, true, Editor.DocId), ct); if (!ct.IsCancellationRequested) ShowDiff(start, text, r.Better, r.Notes); });
    }

    private void Next()
    {
        var click = UserAction.FromClick("next"); var text = Editor.Text[..(Editor.Box.CaretIndex > 0 ? Editor.Box.CaretIndex : Editor.Text.Length)]; var tone = SceneNow();
        Work("正在想…", async ct =>
        {
            var ideas = await Task.Run(() => _engine.Assistant.NextAsync(click, text, "", tone, ct), ct); if (ct.IsCancellationRequested) return;
            _side.Children.Clear(); _side.Children.Add(Make.Label("接下来可以写", 15, Make.Text1, true).Gap(bottom: 8));
            foreach (var i in ideas) _side.Children.Add(Make.Card(Make.Stack(Make.Label(i.Text), Make.Label(i.Zh, 12, Make.Text2).Gap(top: 3), Make.Act("插入", () => { Editor.InsertSentence(i.Text); Back(); }).Gap(top: 8)), 10).Gap(bottom: 6));
            if (ideas.Count == 0) _side.Children.Add(Make.Label("没有想到合适的句子，多写几句再试。", 14, Make.Text2));
            _side.Children.Add(Make.Act("返回", Back).Gap(top: 6));
        });
    }

    /// <summary>Every change can be clicked away before anything is replaced.</summary>
    private void ShowDiff(int start, string text, RewriteResult? r, string? notes)
    {
        _side.Children.Clear(); _shown = (start, text); _take = null;
        if (notes is { Length: > 0 }) _side.Children.Add(Make.Card(Make.Label(notes, 13), 12).Gap(bottom: 10));
        if (r is not null && r.Changes.Count > 0)
        {
            var on = r.Changes.Select(_ => true).ToArray(); var body = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 23 }.Res(TextBlock.ForegroundProperty, Make.Text1);
            var clean = false;
            // Long parts without a change are folded, so that the changes are close together.
            static string Fold(string s, bool head, bool tail) => s.Length < 260 ? s : (head ? s[..90] : "") + " ⋯ " + (tail ? s[^90..] : "");
            void Draw()
            {
                body.Inlines.Clear(); var pos = 0;
                if (clean) { body.Inlines.Add(new Run(Edits.Apply(text, r.Changes.Where((_, k) => on[k])))); return; }
                foreach (var (c, k) in r.Changes.Select((c, k) => (c, k)))
                {
                    if (c.Start > pos) body.Inlines.Add(new Run(Fold(text[pos..c.Start], pos > 0, true)));
                    var span = new System.Windows.Documents.Span { Cursor = Cursors.Hand, ToolTip = on[k] ? "点一下保留原文" : "点一下采用修改" };
                    if (c.Old.Length > 0) span.Inlines.Add(new Run(c.Old) { Foreground = Make.Brush(on[k] ? Make.Text3 : Make.Text1), TextDecorations = on[k] ? TextDecorations.Strikethrough : null });
                    if (c.Text.Length > 0) span.Inlines.Add(new Run((on[k] && c.Old.Length > 0 && !char.IsWhiteSpace(c.Old[^1]) ? " " : "") + c.Text) { Foreground = Make.Brush(on[k] ? "LarkBrush" : Make.Text3), FontWeight = on[k] ? FontWeights.SemiBold : FontWeights.Normal, TextDecorations = on[k] ? null : TextDecorations.Strikethrough });
                    span.MouseLeftButtonUp += (_, _) => { on[k] = !on[k]; Draw(); }; body.Inlines.Add(span); pos = c.Start + c.Length;
                }
                if (pos < text.Length) body.Inlines.Add(new Run(Fold(text[pos..], true, false)));
            }
            Draw();
            _side.Children.Add(Make.Label($"{r.Changes.Count} 处修改 · {r.Engine}", 14, Make.Text1, true).Gap(bottom: 4)); _side.Children.Add(Make.Label("点某处可以保留原文" + (r.Engine.StartsWith("本地模型", StringComparison.Ordinal) ? "。本地模型偶尔会改变意思，应用前请核对事实、日期和条件。" : ""), 12, Make.Text3).Gap(bottom: 8));
            if (r.Lost.Count > 0) _side.Children.Add(Make.Card(Make.Label("请核对：" + string.Join("；", r.Lost.Take(6)), 13, "SpellBrush"), 10).Gap(bottom: 8));
            _side.Children.Add(Make.Row(Make.Act("应用", _take = () =>
            {
                if (start + text.Length > Editor.Text.Length || Editor.Text.Substring(start, text.Length) != text) { _side.Children.Insert(0, Make.Label("原文已经变了，请重新改写。", 13, "SpellBrush").Gap(bottom: 8)); return; }
                Editor.ReplaceAll(start, text.Length, Edits.Apply(text, r.Changes.Where((_, k) => on[k]))); Back();
            }, SymbolRegular.Checkmark24, true), Make.Act("复制结果", () => Clipper.Set(Edits.Apply(text, r.Changes.Where((_, k) => on[k])))), Make.Act("放弃", Back)));
            Wpf.Ui.Controls.Button view = null!; view = Make.Act("只看改后的文字", () => { clean = !clean; view.Content = clean ? "显示修改之处" : "只看改后的文字"; Draw(); }); _side.Children.Add(view.Gap(bottom: 4));
            _side.Children.Add(Make.Card(body, 12));
        }
        else { _side.Children.Add(Make.Label(r is null && notes is not null ? "" : Editor.Issues.Count > 0 ? $"整体不用重写，还有 {Editor.Issues.Count} 处提示可以逐条处理，点“返回”查看。" : "这段文字已经符合要求，没有需要改的地方。", 14)); _side.Children.Add(Make.Act("返回", Back).Gap(top: 8)); }
    }
}

internal static class Clipper
{
    public static bool Set(string text) { for (var k = 0; k < 5; k++) { try { Clipboard.SetDataObject(text, true); return true; } catch (System.Runtime.InteropServices.ExternalException) { Thread.Sleep(30); } } return false; }
}
