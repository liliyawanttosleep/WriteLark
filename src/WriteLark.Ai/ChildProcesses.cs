using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WriteLark.Ai;

/// <summary>A job object that ends our helper programs with us, also after a crash.</summary>
public static class ChildProcesses
{
    private static readonly nint Job = Create();

    public static void Add(Process process)
    {
        try { AssignProcessToJobObject(Job, process.Handle); } catch (InvalidOperationException) { /* already ended */ }
    }

    private static nint Create()
    {
        var job = CreateJobObjectW(0, null);
        var info = new ExtendedLimits { Basic = { Flags = 0x2000 /* kill on close */ } };
        if (!SetInformationJobObject(job, 9, ref info, Marshal.SizeOf<ExtendedLimits>())) throw new Win32Exception();
        return job;
    }

    [StructLayout(LayoutKind.Sequential)] private struct BasicLimits { public long PerProcess, PerJob; public uint Flags; public nuint Min, Max; public uint Active; public nuint Affinity; public uint Priority, Scheduling; }
    [StructLayout(LayoutKind.Sequential)] private struct ExtendedLimits { public BasicLimits Basic; public ulong A, B, C, D, E, F; public nuint ProcessMemory, JobMemory, PeakProcess, PeakJob; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateJobObjectW(nint security, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetInformationJobObject(nint job, int type, ref ExtendedLimits info, int size);
    [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(nint job, nint process);
}
