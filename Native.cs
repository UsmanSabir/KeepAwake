using System.Runtime.InteropServices;

namespace KeepAwake;

internal static class Native
{
    [Flags]
    public enum ExecutionState : uint
    {
        SystemRequired  = 0x00000001,
        DisplayRequired = 0x00000002,
        AwayModeRequired = 0x00000040,
        Continuous      = 0x80000000,
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern ExecutionState SetThreadExecutionState(ExecutionState flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    // INPUT is a union of MOUSEINPUT / KEYBDINPUT / HARDWAREINPUT; MOUSEINPUT is the largest.
    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public MOUSEINPUT mi;
    }

    private const uint INPUT_MOUSE = 0;
    private const uint MOUSEEVENTF_MOVE = 0x0001;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    /// <summary>Tick count (ms since boot, wraps) of the last keyboard / mouse input, ours included.</summary>
    public static uint LastInputTick()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info) ? info.dwTime : (uint)Environment.TickCount;
    }

    /// <summary>How long the user has been idle (no keyboard / mouse input).</summary>
    public static TimeSpan IdleTime() =>
        TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - LastInputTick()));

    /// <summary>
    /// Sends a relative mouse move of 0,0. The cursor does not move, but Windows counts it
    /// as user input, which resets the idle timer that drives screen saver / inactivity lock.
    /// </summary>
    public static bool NudgeInput()
    {
        var inputs = new[] { new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_MOVE } } };
        return SendInput(1, inputs, Marshal.SizeOf<INPUT>()) == 1;
    }
}
