using System.Windows;
using System.Windows.Controls;
using WriteLark.App.Services;
using WriteLark.Contracts;
using Wpf.Ui.Controls;

namespace WriteLark.App.Ui;

public sealed class MainWindow : FluentWindow
{
    private readonly ContentControl _content = new() { Focusable = false };
    private readonly RadioButton _write, _set;
    private readonly SettingsView _settings;
    public WriterView Writer { get; }

    public MainWindow(Engine engine, Shell shell)
    {
        Title = "文雀 WriteLark"; Width = 1120; Height = 740; MinWidth = 760; MinHeight = 460; WindowStartupLocation = WindowStartupLocation.CenterScreen; ExtendsContentIntoTitleBar = true; WindowBackdropType = WindowBackdropType.None; this.Res(BackgroundProperty, Make.Page);
        if (AppIcon.Image is { } icon) Icon = icon;
        Writer = new WriterView(engine); _settings = new SettingsView(engine, shell);
        RadioButton Tab(string text, UIElement view)
        {
            var r = new RadioButton { GroupName = "tabs", Margin = new Thickness(0, 0, 22, 0), Cursor = System.Windows.Input.Cursors.Hand, Content = text, Template = TabTemplate }; r.Checked += (_, _) => _content.Content = view;
            System.Windows.Automation.AutomationProperties.SetName(r, text); return r;
        }
        _write = Tab("写作", Writer); _set = Tab("设置", _settings);
        var g = new Grid(); g.RowDefinitions.Add(new() { Height = GridLength.Auto }); g.RowDefinitions.Add(new() { Height = GridLength.Auto }); g.RowDefinitions.Add(new());
        g.Children.Add(new TitleBar { Title = Title, ShowMaximize = true }.At(0));
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 4, 20, 10) }; tabs.Children.Add(_write); tabs.Children.Add(_set); g.Children.Add(tabs.At(1)); _content.Margin = new Thickness(20, 0, 20, 14); g.Children.Add(_content.At(2)); Content = g;
        _write.IsChecked = true;
        Closing += (_, e) => { if (!shell.Quitting) { e.Cancel = true; Hide(); } };
    }
    private static readonly ControlTemplate TabTemplate = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
        <ControlTemplate TargetType="RadioButton" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <StackPanel Background="Transparent"><TextBlock x:Name="t" Text="{TemplateBinding Content}" FontSize="16" Foreground="{DynamicResource TextFillColorSecondaryBrush}" Margin="0,2,0,4"/><Border x:Name="b" Height="3" CornerRadius="1.5" Background="Transparent"/></StackPanel>
          <ControlTemplate.Triggers><Trigger Property="IsChecked" Value="True"><Setter TargetName="t" Property="Foreground" Value="{DynamicResource TextFillColorPrimaryBrush}"/><Setter TargetName="t" Property="FontWeight" Value="SemiBold"/><Setter TargetName="b" Property="Background" Value="{DynamicResource LarkBrush}"/></Trigger>
          <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="b" Property="Background" Value="{DynamicResource TextFillColorTertiaryBrush}"/></Trigger></ControlTemplate.Triggers>
        </ControlTemplate>
        """);
    public void Go(bool settings) { (settings ? _set : _write).IsChecked = true; }
}

/// <summary>Small window over another program: check or rewrite the selected text and put it back.</summary>
public sealed class QuickPanel : FluentWindow
{
    public QuickPanel(Engine engine, string text, FieldContext context, Func<string, Task<bool>>? putBack)
    {
        Title = "文雀 · 处理选中的文字"; Width = 860; Height = 520; MinWidth = 640; MinHeight = 360; ExtendsContentIntoTitleBar = true; WindowBackdropType = WindowBackdropType.None; this.Res(BackgroundProperty, Make.Page); ShowInTaskbar = true; if (AppIcon.Image is { } icon) Icon = icon;
        var writer = new WriterView(engine); writer.Editor.Context = context; writer.Editor.Text = text;
        var g = new Grid(); g.RowDefinitions.Add(new() { Height = GridLength.Auto }); g.RowDefinitions.Add(new()); g.RowDefinitions.Add(new() { Height = GridLength.Auto });
        g.Children.Add(new TitleBar { Title = Title, ShowMaximize = false, ShowMinimize = false }); writer.Margin = new Thickness(16, 6, 16, 4); g.Children.Add(writer.At(1));
        var foot = Make.Row(Make.Act("放回原处", async () => { writer.TakePreview(); var t = writer.Editor.Text; Hide(); if (putBack is null || !await putBack(t)) { Clipper.Set(t); AppLog.Note("put back failed"); Show(); writer.Say("没有放回：原文已经变了或不能修改。结果已复制，可以自己粘贴（Ctrl+V）。"); return; } Close(); }, SymbolRegular.ArrowReply24, true, "用现在的文字替换刚才选中的部分"), Make.Act("复制", () => { Clipper.Set(writer.Editor.Text); Close(); }), Make.Act("关闭", Close));
        // A rewrite that is only previewed: the button says that it is taken too.
        writer.Previewing += on => ((Wpf.Ui.Controls.Button)foot.Children[0]).Content = on ? "应用改写并放回" : "放回原处";
        if (putBack is null) ((Wpf.Ui.Controls.Button)foot.Children[0]).IsEnabled = false; foot.Margin = new Thickness(16, 4, 16, 6); g.Children.Add(foot.At(2)); Content = g;
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape && !e.Handled && writer.Editor.Ghost.Length == 0) Close(); };
        Loaded += (_, _) => { Activate(); writer.Editor.Box.Focus(); if (!engine.Active(context)) _ = writer.Editor.CheckAsync(true); };
    }
}

internal static class AppIcon
{
    public static System.Windows.Media.ImageSource? Image { get; } = Load();
    private static System.Windows.Media.ImageSource? Load() { try { return System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/app.ico"), System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad); } catch (IOException) { return null; } }
}
