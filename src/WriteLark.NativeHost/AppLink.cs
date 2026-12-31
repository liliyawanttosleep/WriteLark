using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using WriteLark.Contracts;

namespace WriteLark.NativeHost;

/// <summary>Finds the running app through its pipe, or starts the exe that sits beside this one.</summary>
internal static class AppLink
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(12);

    /// <summary>WRITELARK_PIPE redirects tests to a private pipe.</summary>
    private static string PipeName => Environment.GetEnvironmentVariable("WRITELARK_PIPE") is { Length: > 0 } name ? name : Brand.PipeName;

    public static async Task<Stream?> ConnectAsync(bool wake, CancellationToken ct)
    {
        if (await TryConnectAsync(300, ct).ConfigureAwait(false) is { } running) return running;
        if (!wake || !StartApp()) return null;

        var deadline = DateTime.UtcNow + StartTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await TryConnectAsync(500, ct).ConfigureAwait(false) is { } started) return started;
            await Task.Delay(100, ct).ConfigureAwait(false);
        }
        return null;
    }

    private static async Task<Stream?> TryConnectAsync(int timeoutMs, CancellationToken ct)
    {
        // CurrentUserOnly also verifies that the pipe belongs to this user, not to an impostor.
        var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(timeoutMs, ct).ConfigureAwait(false);
            return pipe;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            return null;
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static bool StartApp()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, Brand.Name + ".exe");
        return File.Exists(exe) && StartDetached(exe, "--background");
    }

    /// <summary>
    /// Process.Start would hand our stdio pipes to the app (the browser would then never see us exit) and keep it in the
    /// browser's job object (it would die with the browser). CreateProcess avoids both. The arguments are constants.
    /// </summary>
    private static bool StartDetached(string exe, string arguments)
    {
        const uint breakawayFromJob = 0x01000000, newProcessGroup = 0x00000200;
        const int useStdHandles = 0x100; // with null handles: otherwise Windows may still duplicate ours into the child
        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Flags = useStdHandles };
        foreach (var flags in new[] { newProcessGroup | breakawayFromJob, newProcessGroup }) // a job may forbid breaking away
        {
            var commandLine = new StringBuilder($"\"{exe}\" {arguments}");
            if (!CreateProcessW(exe, commandLine, 0, 0, false, flags, 0, Path.GetDirectoryName(exe), ref startup, out var process)) continue;
            CloseHandle(process.Thread);
            CloseHandle(process.Process);
            return true;
        }
        Console.Error.WriteLine("Cannot start the app: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
        return false;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string? Reserved, Desktop, Title;
        public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public short ShowWindow, Reserved2Size;
        public nint Reserved2, StdInput, StdOutput, StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessW(string application, StringBuilder commandLine, nint processAttributes, nint threadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint flags, nint environment, string? directory, ref StartupInfo startup, out ProcessInformation process);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}
