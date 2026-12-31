using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace WriteLark.App.Services;

/// <summary>Text form such as "Ctrl+Alt+G". Needs Ctrl, Alt or Win, so that normal typing is never taken.</summary>
public readonly record struct Hotkey(ModifierKeys Modifiers, Key Key)
{
    public bool IsValid => Key is not (Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.ImeProcessed or Key.System) && (Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0;
    public override string ToString() { var mods = Modifiers; return string.Join('+', new[] { (ModifierKeys.Windows, "Win"), (ModifierKeys.Control, "Ctrl"), (ModifierKeys.Alt, "Alt"), (ModifierKeys.Shift, "Shift") }.Where(m => (mods & m.Item1) != 0).Select(m => m.Item2).Append(Key is >= Key.D0 and <= Key.D9 ? ((int)Key - (int)Key.D0).ToString() : Key.ToString())); }
    public static bool TryParse(string text, out Hotkey h)
    {
        var m = ModifierKeys.None; var key = Key.None;
        foreach (var p in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            switch (p.ToLowerInvariant()) { case "ctrl": m |= ModifierKeys.Control; break; case "alt": m |= ModifierKeys.Alt; break; case "shift": m |= ModifierKeys.Shift; break; case "win": m |= ModifierKeys.Windows; break; default: _ = Enum.TryParse(p.Length == 1 && char.IsAsciiDigit(p[0]) ? "D" + p : p, true, out key); break; }
        h = new(m, key); return h.IsValid;
    }
}

public sealed class HotkeyListener : IDisposable
{
    private readonly HwndSource _window = new(new HwndSourceParameters("WriteLarkKeys") { ParentWindow = -3, Width = 0, Height = 0, WindowStyle = 0 });
    private bool _set;
    public event Action? Pressed;
    public HotkeyListener() => _window.AddHook((nint _, int msg, nint _, nint _, ref bool _) => { if (msg == 0x0312) Pressed?.Invoke(); return 0; });
    /// <summary>False when another program already owns the combination; theirs is never taken over.</summary>
    public bool Set(string text)
    {
        if (_set) UnregisterHotKey(_window.Handle, 1); _set = false;
        if (text.Length == 0) return true;
        return Hotkey.TryParse(text, out var h) && (_set = RegisterHotKey(_window.Handle, 1, (uint)h.Modifiers | 0x4000, (uint)KeyInterop.VirtualKeyFromKey(h.Key)));
    }
    public void Dispose() { Set(""); _window.Dispose(); }
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint w, int id, uint mods, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint w, int id);
}
