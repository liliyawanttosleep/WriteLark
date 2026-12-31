using System.Windows;
using WriteLark.App.Services;
using WriteLark.App.Ui;

namespace WriteLark.App;

public partial class App : Application
{
    private readonly AppPaths _paths; private readonly SingleInstance _instance; private readonly string _pipe; private readonly bool _trial, _background;
    private Shell? _shell;
    internal static bool IsTrial { get; private set; }
    public App(AppPaths paths, SingleInstance instance, string pipe, bool trial, bool background) => (_paths, _instance, _pipe, _trial, _background) = (paths, instance, pipe, trial, background);

    protected override void OnStartup(StartupEventArgs e)
    {
        IsTrial = _trial; base.OnStartup(e); AppLog.File = _paths.Log;
        // One failed click must not take down a program that others depend on.
        DispatcherUnhandledException += (_, x) => { AppLog.Error("ui", x.Exception); x.Handled = _shell is not null; };
        TaskScheduler.UnobservedTaskException += (_, x) => { AppLog.Error("task", x.Exception.GetBaseException()); x.SetObserved(); };
        var missing = new[] { _paths.Harper, _paths.Dictionary, _paths.ExtraWords }.Where(f => !File.Exists(f)).ToList();
        if (missing.Count > 0) { if (!_trial) MessageBox.Show("程序文件不完整，请把压缩包完整解压后再运行。\n缺少：" + string.Join("、", missing.Select(Path.GetFileName)), "文雀 WriteLark"); AppLog.Note("missing files"); Shutdown(3); return; }
        _shell = new Shell(this, _paths, _pipe, _trial);
        _instance.Listen(m => Dispatcher.BeginInvoke(() => { if (m == "show") _shell.ShowMain(); else if (m == "quit") _shell.Quit(); }));
        _shell.Start(_background);
    }
}
