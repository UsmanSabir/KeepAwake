using System.ComponentModel;
using System.Runtime.InteropServices;

namespace KeepAwake;

/// <summary>A system-wide hotkey, delivered to a hidden message-only window.</summary>
internal sealed class GlobalHotkey : NativeWindow, IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const int Id = 1;
    private static readonly IntPtr HWND_MESSAGE = new(-3);

    [Flags]
    private enum Mod : uint { Alt = 1, Control = 2, Shift = 4, NoRepeat = 0x4000 }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, Mod modifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private bool _registered;

    public event Action? Pressed;

    public GlobalHotkey() => CreateHandle(new CreateParams { Parent = HWND_MESSAGE });

    /// <summary>Registers <paramref name="keys"/> (e.g. Ctrl+Alt+K), replacing any previous hotkey.</summary>
    /// <returns>null on success, otherwise a reason it failed.</returns>
    public string? Register(Keys keys)
    {
        Unregister();
        if (keys == Keys.None) return null;

        Mod mods = Mod.NoRepeat;
        if (keys.HasFlag(Keys.Control)) mods |= Mod.Control;
        if (keys.HasFlag(Keys.Alt)) mods |= Mod.Alt;
        if (keys.HasFlag(Keys.Shift)) mods |= Mod.Shift;

        if (RegisterHotKey(Handle, Id, mods, (uint)(keys & Keys.KeyCode)))
        {
            _registered = true;
            return null;
        }
        return new Win32Exception(Marshal.GetLastWin32Error()).Message;
    }

    public void Unregister()
    {
        if (_registered) UnregisterHotKey(Handle, Id);
        _registered = false;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && m.WParam == Id) Pressed?.Invoke();
        else base.WndProc(ref m);
    }

    public void Dispose()
    {
        Unregister();
        DestroyHandle();
    }

    // ---- Text form, e.g. "Ctrl+Alt+K" ----
    private static readonly KeysConverter Converter = new();

    public static string Format(Keys keys) => keys == Keys.None ? "None" : Converter.ConvertToString(keys) ?? "None";

    public static Keys Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Equals("None", StringComparison.OrdinalIgnoreCase)) return Keys.None;
        try { return (Keys)(Converter.ConvertFromString(text) ?? Keys.None); }
        catch { return Keys.None; }
    }
}
