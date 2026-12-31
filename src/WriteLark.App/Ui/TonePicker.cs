using System.Windows;
using System.Windows.Controls;
using WriteLark.App.Services;
using WriteLark.Contracts;

namespace WriteLark.App.Ui;

/// <summary>Scene and formality. "Automatic" until the user touches one of them; then the choice stays until they go back.</summary>
public sealed class TonePicker : StackPanel
{
    private readonly Engine _engine;
    private readonly ComboBox _mode = new() { MinWidth = 210 };
    private readonly Slider _level = new() { Minimum = 0, Maximum = 100, SmallChange = 1, LargeChange = 10, IsSnapToTickEnabled = true, TickFrequency = 1, MinWidth = 260 };
    private readonly TextBlock _name = Make.Label("正式度", 14, Make.Text1, true), _value = Make.Label("", 13, Make.Text2), _note = Make.Label("", 12, Make.Text2);
    private readonly StackPanel _academic = new();
    private readonly ComboBox _section = new() { MinWidth = 150 }, _citation = new() { MinWidth = 150 };
    private readonly System.Windows.Threading.DispatcherTimer _save;
    private bool _loading;
    /// <summary>What the automatic choice gives at the moment.</summary>
    public Func<Tone>? Now { get; set; }
    private static readonly (string Id, string Name)[] Sections = [("", "自动判断"), ("abstract", "摘要"), ("introduction", "引言"), ("methods", "方法"), ("results", "结果"), ("discussion", "讨论")], Citations = [("", "通用"), ("APA", "APA"), ("MLA", "MLA"), ("IEEE", "IEEE")];

    public TonePicker(Engine engine)
    {
        _engine = engine;
        _mode.Items.Add(new ComboBoxItem { Content = "自动（按场景判断）" }); foreach (var m in Modes.All) _mode.Items.Add(new ComboBoxItem { Content = m.Value.Name, Tag = m.Key });
        foreach (var s in Sections) _section.Items.Add(new ComboBoxItem { Content = s.Name, Tag = s.Id }); foreach (var c in Citations) _citation.Items.Add(new ComboBoxItem { Content = c.Name, Tag = c.Id });
        System.Windows.Automation.AutomationProperties.SetName(_mode, "写作场景"); System.Windows.Automation.AutomationProperties.SetName(_level, "正式度"); System.Windows.Automation.AutomationProperties.SetName(_section, "论文部分"); System.Windows.Automation.AutomationProperties.SetName(_citation, "引用格式");
        _save = new() { Interval = TimeSpan.FromMilliseconds(120) }; _save.Tick += (_, _) => { _save.Stop(); _engine.SetTone(null, _engine.Settings.Current.Mode, (int)_level.Value); };
        _mode.SelectionChanged += (_, _) => { if (!_loading) _engine.SetTone(null, (_mode.SelectedItem as ComboBoxItem)?.Tag as WritingMode?, null); };
        _level.ValueChanged += (_, _) => { Say(); if (!_loading) { _save.Stop(); _save.Start(); } };
        _section.SelectionChanged += (_, _) => { if (!_loading) _engine.Settings.Update(s => s with { Section = (string)((ComboBoxItem)_section.SelectedItem).Tag }); };
        _citation.SelectionChanged += (_, _) => { if (!_loading) _engine.Settings.Update(s => s with { Citation = (string)((ComboBoxItem)_citation.SelectedItem).Tag }); };
        var top = new DockPanel(); DockPanel.SetDock(_value, Dock.Right); _value.HorizontalAlignment = HorizontalAlignment.Right; top.Children.Add(_name); top.Children.Add(_value);
        var ends = new DockPanel(); var right = Make.Label("正式", 12, Make.Text3); DockPanel.SetDock(right, Dock.Right); right.HorizontalAlignment = HorizontalAlignment.Right; ends.Children.Add(Make.Label("随意", 12, Make.Text3)); ends.Children.Add(right);
        _academic.Children.Add(Make.Row(Make.Stack(Make.Label("论文部分", 12, Make.Text2).Gap(bottom: 4), _section), Make.Stack(Make.Label("引用格式", 12, Make.Text2).Gap(bottom: 4), _citation)).Gap(top: 8));
        Children.Add(Make.Label("写作场景", 14, Make.Text1, true).Gap(bottom: 6)); Children.Add(_mode); Children.Add(top.Gap(top: 14)); Children.Add(_level.Gap(top: 4)); Children.Add(ends); Children.Add(_academic);
        var auto = Make.Act("恢复自动", () => _engine.SetTone(null, null, null)); Children.Add(_note.Gap(top: 8, bottom: 8)); Children.Add(auto);
        Loaded += (_, _) => { _engine.Settings.Changed -= OnSettings; _engine.Settings.Changed += OnSettings; Fill(); }; Unloaded += (_, _) => _engine.Settings.Changed -= OnSettings;
    }
    private void OnSettings(AppSettings a, AppSettings b) => Dispatcher.BeginInvoke(Fill);

    public void Fill()
    {
        var s = _engine.Settings.Current; var now = Now?.Invoke() ?? new Tone(WritingMode.General, 50); _loading = true;
        try
        {
            _mode.SelectedIndex = s.Mode is { } m ? Modes.All.Keys.ToList().IndexOf(m) + 1 : 0;
            if (!_save.IsEnabled) _level.Value = s.Level ?? (s.Mode is { } x ? Modes.DefaultLevel(x) : now.Level);
            var academic = (s.Mode ?? now.Mode) == WritingMode.Academic; _academic.Visibility = academic ? Visibility.Visible : Visibility.Collapsed; _name.Text = academic ? "学术浓度" : "正式度";
            _section.SelectedIndex = Math.Max(0, Array.FindIndex(Sections, a => a.Id == s.Section)); _citation.SelectedIndex = Math.Max(0, Array.FindIndex(Citations, a => a.Id == s.Citation));
            _note.Text = s.Mode is null && s.Level is null ? $"现在是自动：{Modes.NameOf(now.Mode)} · {now.Level}（{now.Reason}）" : (s.Mode is null ? $"正式度已固定为 {s.Level}，场景仍自动判断。" : "已按你的选择固定，") + "在所有软件里都生效。";
            Say();
        }
        finally { _loading = false; }
    }

    private void Say()
    {
        var v = (int)_level.Value; var academic = _academic.Visibility == Visibility.Visible;
        _value.Text = v + " · " + (academic ? v switch { < 50 => "易读，略带学术", < 80 => "清楚的期刊文风", _ => "紧凑严谨" } : v switch { < 20 => "很随意", < 40 => "轻松", < 60 => "自然", < 78 => "正式", _ => "非常正式" });
    }
}
