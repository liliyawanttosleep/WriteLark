using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WriteLark.Contracts;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace WriteLark.App.Ui;

/// <summary>Small builders, so that views read as a list of what is in them.</summary>
internal static class Make
{
    public const string Text1 = "TextFillColorPrimaryBrush", Text2 = "TextFillColorSecondaryBrush", Text3 = "TextFillColorTertiaryBrush", CardFill = "CardBackgroundFillColorDefaultBrush", Line = "CardStrokeColorDefaultBrush", Page = "SolidBackgroundFillColorBaseBrush", Surface = "SolidBackgroundFillColorQuarternaryBrush";
    public static T Res<T>(this T e, DependencyProperty p, string key) where T : FrameworkElement { e.SetResourceReference(p, key); return e; }
    public static T At<T>(this T e, int row = 0, int column = 0, int columnSpan = 1) where T : UIElement { Grid.SetRow(e, row); Grid.SetColumn(e, column); Grid.SetColumnSpan(e, columnSpan); return e; }
    public static T Gap<T>(this T e, double left = 0, double top = 0, double right = 0, double bottom = 0) where T : FrameworkElement { e.Margin = new Thickness(left, top, right, bottom); return e; }

    public static TextBlock Label(string text, double size = 14, string brush = Text1, bool bold = false) =>
        new TextBlock { Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }.Res(TextBlock.ForegroundProperty, brush);

    public static Button Act(string text, Action click, SymbolRegular? icon = null, bool primary = false, string? tip = null)
    {
        var b = new Button { Content = text, Appearance = primary ? ControlAppearance.Primary : ControlAppearance.Secondary, ToolTip = tip, Padding = new Thickness(12, 6, 12, 6) };
        if (icon is { } i) b.Icon = new SymbolIcon(i);
        System.Windows.Automation.AutomationProperties.SetName(b, text.Length > 0 ? text : tip ?? "");
        b.Click += (_, _) => click(); return b;
    }

    public static StackPanel Stack(params UIElement[] items) { var s = new StackPanel(); foreach (var i in items) s.Children.Add(i); return s; }
    public static WrapPanel Row(params FrameworkElement[] items) { var s = new WrapPanel(); foreach (var i in items) { i.Margin = new Thickness(0, 0, 8, 8); s.Children.Add(i); } return s; }
    public static Border Card(UIElement child, double pad = 16) => new Border { Child = child, CornerRadius = new CornerRadius(8), Padding = new Thickness(pad), BorderThickness = new Thickness(1) }.Res(Border.BackgroundProperty, CardFill).Res(Border.BorderBrushProperty, Line);

    /// <summary>A setting: title and explanation on the left, its control on the right.</summary>
    public static Border Setting(string title, string note, UIElement control)
    {
        var g = new Grid(); g.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var left = Stack(Label(title)); if (note.Length > 0) left.Children.Add(Label(note, 12, Text2).Gap(top: 2));
        left.Margin = new Thickness(0, 0, 16, 0); left.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(left); g.Children.Add(control.At(0, 1)); if (control is FrameworkElement f) f.VerticalAlignment = VerticalAlignment.Center;
        System.Windows.Automation.AutomationProperties.SetName(control, title);
        return Card(g, 14).Gap(bottom: 6);
    }
    public static ToggleSwitch Switch(bool on, Action<bool> changed) { var t = new ToggleSwitch { IsChecked = on }; t.Click += (_, _) => changed(t.IsChecked == true); return t; }

    public static string BrushOf(IssueKind k) => k switch { IssueKind.Spelling => "SpellBrush", IssueKind.Grammar => "GrammarBrush", _ => "StyleBrush" };
    public static string NameOf(IssueKind k) => k switch { IssueKind.Spelling => "拼写", IssueKind.Grammar => "语法", _ => "风格" };
    public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
}
