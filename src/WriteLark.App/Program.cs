using WriteLark.App.Services;
using WriteLark.Contracts;

namespace WriteLark.App;

public static class Program
{
    /// <summary>
    /// WriteLark.exe [--background] [--quit] [--trial folder]. A trial copy has its own data, pipe and name, no hotkey, no autostart
    /// and no registration, so that it can run beside the normal copy.
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        var at = Array.IndexOf(args, "--trial"); var trial = at >= 0 && at + 1 < args.Length ? Path.GetFullPath(args[at + 1]) : null;
        var suffix = trial is null ? "" : "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(trial.ToUpperInvariant())), 0, 4);
        using var instance = new SingleInstance("WriteLark.Instance" + suffix);
        if (!instance.IsFirst) return instance.Send(args.Contains("--quit") ? "quit" : args.Contains("--background") ? "none" : "show") ? 0 : 2;
        if (args.Contains("--quit")) return 0;
        var app = new App(new AppPaths(trial), instance, Brand.PipeName + suffix, trial is not null, args.Contains("--background")); app.InitializeComponent(); return app.Run();
    }
}
