using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WriteLark.Contracts;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;

namespace WriteLark.App.Ui;

/// <summary>The correction card: one click on the right word replaces it. The same card is used in the editor, in Word and in other programs.</summary>
public sealed class IssueCard : Border
{
    public event Action<Issue, Fix>? Accepted;
    public event Action<Issue>? Ignored, Learned;
    public Issue? Current { get; private set; }

    public IssueCard()
    {
        CornerRadius = new CornerRadius(10); BorderThickness = new Thickness(1); Padding = new Thickness(12, 10, 12, 8); MaxWidth = 380; MinWidth = 240; Margin = new Thickness(8); SnapsToDevicePixels = true;
        Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Opacity = .22, Direction = 270 };
        this.Res(BackgroundProperty, Make.Surface).Res(BorderBrushProperty, "ControlStrokeColorDefaultBrush");
    }

    public void Show(Issue issue, string position = "")
    {
        Current = issue;
        var head = new DockPanel(); head.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center }.Res(BackgroundProperty, Make.BrushOf(issue.Kind)));
        var count = Make.Label(position, 12, Make.Text3); DockPanel.SetDock(count, Dock.Right); count.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(Make.Label(Make.NameOf(issue.Kind), 12, Make.Text2)); head.Children.Add(count);
        var body = Make.Stack(head);
        foreach (var (fix, k) in issue.Fixes.Take(3).Select((f, k) => (f, k)))
        {
            var line = new WrapPanel();
            var old = Make.Label(issue.Original.Trim(), k == 0 ? 15 : 13, Make.Text3); old.TextDecorations = TextDecorations.Strikethrough;
            if (k == 0 && issue.Original.Trim().Length is > 0 and < 40) { line.Children.Add(old); line.Children.Add(Make.Label("  →  ", 14, Make.Text3)); }
            line.Children.Add(Make.Label(fix.Text.Trim().Length == 0 ? "删除" : fix.Text.Trim(), k == 0 ? 17 : 14, "LarkBrush", true));
            var content = Make.Stack(line); content.HorizontalAlignment = HorizontalAlignment.Left;
            if (fix.Gloss.Length > 0) content.Children.Add(Make.Label(fix.Gloss, 12.5, Make.Text2).Gap(top: 2));
            var button = new Wpf.Ui.Controls.Button { Content = content, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 6, 10, 7), Margin = new Thickness(0, 6, 0, 0), Focusable = false, Appearance = k == 0 ? ControlAppearance.Secondary : ControlAppearance.Transparent };
            System.Windows.Automation.AutomationProperties.SetName(button, fix.Text.Trim().Length == 0 ? "删除" : "改为 " + fix.Text.Trim());
            button.Click += (_, _) => Accepted?.Invoke(issue, fix); body.Children.Add(button);
        }
        if (issue.Why.Length > 0 && !(issue.Kind == IssueKind.Spelling && issue.Why == "拼写错误")) body.Children.Add(Make.Label(issue.Why, 12.5, Make.Text1).Gap(2, 8, 2, 0));
        var foot = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-8, 6, 0, 0) };
        foot.Children.Add(Small("忽略", () => Ignored?.Invoke(issue), "本文档内不再提示，重新打开后恢复；要永久不提示，请用“加入词典”"));
        if (issue.Kind == IssueKind.Spelling) foot.Children.Add(Small("加入词典", () => Learned?.Invoke(issue), "以后都不再提示这个词"));
        body.Children.Add(foot); Child = body;
    }

    private static Wpf.Ui.Controls.Button Small(string text, Action act, string tip)
    {
        var b = new Wpf.Ui.Controls.Button { Content = text, FontSize = 12, Padding = new Thickness(8, 3, 8, 4), Appearance = ControlAppearance.Transparent, ToolTip = tip, Focusable = false, Cursor = Cursors.Hand };
        System.Windows.Automation.AutomationProperties.SetName(b, text); b.Click += (_, _) => act(); return b;
    }
}
