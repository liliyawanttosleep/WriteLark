using System.Runtime.InteropServices;
using System.Text;

namespace WriteLark.App.Desktop;

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct GuiInfo { public int Size, Flags; public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret; public Rect CaretRect; }
    [StructLayout(LayoutKind.Sequential)] private struct LastInput { public int Size; public uint Time; }
    [StructLayout(LayoutKind.Sequential)] private struct Key { public ushort Vk, Scan; public uint Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Explicit, Size = 40)] private struct Input { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public Key Key; }

    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(nint w);
    [DllImport("user32.dll")] public static extern bool IsWindow(nint w);
    [DllImport("user32.dll")] public static extern bool IsIconic(nint w);
    [DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(nint w, out int pid);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(nint w, out Rect r);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] public static extern int GetClipboardSequenceNumber();
    [DllImport("user32.dll")] public static extern bool SetWindowPos(nint w, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern nint GetWindowLong(nint w, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern nint SetWindowLong(nint w, int i, nint v);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode)] public static extern nint SendText(nint w, uint msg, nint wp, string lp, uint flags, uint ms, out nint result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint w, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint w, StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(int thread, ref GuiInfo i);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint w, uint which);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput i);
    [DllImport("user32.dll")] private static extern uint SendInput(uint n, Input[] i, int size);
    [DllImport("oleacc.dll")] private static extern int AccessibleObjectFromWindow(nint w, uint id, ref Guid iid, [MarshalAs(UnmanagedType.IDispatch)] out object? o);
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect All, Work; public uint Flags; }
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(Point p, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(nint m, ref MonitorInfo i);
    public static Rect WorkAreaAt(int x, int y) { var i = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() }; return GetMonitorInfoW(MonitorFromPoint(new() { X = x, Y = y }, 2), ref i) ? i.Work : new Rect { Right = 1920, Bottom = 1080 }; }
    private delegate bool EnumProc(nint w, nint l);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint w, EnumProc p, nint l);

    public static string ClassOf(nint w) { var s = new StringBuilder(128); _ = GetClassNameW(w, s, 128); return s.ToString(); }
    public static string TitleOf(nint w) { var s = new StringBuilder(300); _ = GetWindowTextW(w, s, 300); return s.ToString(); }
    /// <summary>The control with the focus, only if it is inside this window: with several Word windows the system may name one in another window.</summary>
    public static nint FocusOf(nint w) { var i = new GuiInfo { Size = Marshal.SizeOf<GuiInfo>() }; return GetGUIThreadInfo(GetWindowThreadProcessId(w, out _), ref i) && GetAncestor(i.Focus, 2) == GetAncestor(w, 2) ? i.Focus : 0; }
    public static uint LastInputTime() { var i = new LastInput { Size = Marshal.SizeOf<LastInput>() }; return GetLastInputInfo(ref i) ? i.Time : 0; }
    public static nint Child(nint w, string cls) { nint hit = 0; EnumChildWindows(w, (c, _) => { if (ClassOf(c) != cls) return true; hit = c; return false; }, 0); return hit; }

    /// <summary>The object model behind an Office document window.</summary>
    public static object? ObjectModel(nint w) { var iid = new Guid("00020400-0000-0000-C000-000000000046"); return AccessibleObjectFromWindow(w, 0xFFFFFFF0, ref iid, out var o) == 0 ? o : null; }

    private static Input Vk(int vk, bool up) => new() { Type = 1, Key = new() { Vk = (ushort)vk, Flags = up ? 2u : 0 } };
    /// <summary>A trial copy never presses keys: they could end up in what the user is doing.</summary>
    private static bool Send(List<Input> list) => !WriteLark.App.App.IsTrial && SendInput((uint)list.Count, [.. list], Marshal.SizeOf<Input>()) == list.Count;
    /// <summary>Types text without depending on the keyboard layout or an input method.</summary>
    public static bool Type(string text)
    {
        var list = new List<Input>(); foreach (var c in text) foreach (var up in new[] { 0u, 2u }) list.Add(new() { Type = 1, Key = new() { Scan = c, Flags = 4 | up } });
        return list.Count == 0 || Send(list);
    }
    public static bool Press(int vk) => Send([Vk(vk, false), Vk(vk, true)]);
    /// <summary>Ctrl + key, after lifting whatever the user still holds from the hotkey.</summary>
    public static bool Ctrl(char key)
    {
        var list = new List<Input>(); foreach (var m in new[] { 0x12, 0x10, 0x5B, 0x5C, 0x11 }) if (GetAsyncKeyState(m) < 0) list.Add(Vk(m, true));
        list.AddRange([Vk(0x11, false), Vk(key, false), Vk(key, true), Vk(0x11, true)]); return Send(list);
    }
}
