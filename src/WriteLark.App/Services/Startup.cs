using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;
using WriteLark.Contracts;

namespace WriteLark.App.Services;

/// <summary>Starts the program at sign-in through a scheduled task of this user, \{user}\WriteLark. No administrator rights.</summary>
public static class Startup
{
    private static string TaskName => $@"\{Environment.UserName}\{Brand.Name}";
    public static bool IsEnabled => Run("/query", "/tn", TaskName).Code == 0;

    public static void Set(bool on, AppPaths paths)
    {
        if (!on) { if (IsEnabled) Check(Run("/delete", "/tn", TaskName, "/f")); return; }
        var file = Path.Combine(paths.Data, "task.xml");
        File.WriteAllText(file, BuildXml(Environment.ProcessPath!, WindowsIdentity.GetCurrent().Name), Encoding.Unicode);
        try { Check(Run("/create", "/tn", TaskName, "/xml", file, "/f")); } finally { File.Delete(file); }
    }

    internal static string BuildXml(string exe, string user) => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{SecurityElement.Escape(user)}</UserId><Delay>PT5S</Delay></LogonTrigger></Triggers>
          <Principals><Principal id="Author"><UserId>{SecurityElement.Escape(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
          <Settings>
            <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
            <Priority>5</Priority>
          </Settings>
          <Actions Context="Author"><Exec><Command>{SecurityElement.Escape(exe)}</Command><Arguments>--background</Arguments></Exec></Actions>
        </Task>
        """;

    private static void Check((int Code, string Error) r) { if (r.Code != 0) throw new InvalidOperationException(r.Error); }
    private static (int Code, string Error) Run(params string[] args)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        using var p = Process.Start(info)!; _ = p.StandardOutput.ReadToEndAsync(); var error = p.StandardError.ReadToEnd();
        if (!p.WaitForExit(10_000)) { p.Kill(); return (-1, "timeout"); }
        return (p.ExitCode, error.Trim());
    }
}
