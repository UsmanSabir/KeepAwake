using System.Runtime.InteropServices;

namespace KeepAwake;

/// <summary>
/// "Screen off" without actually powering the display down. On a lot of machines (Modern Standby,
/// domain policies) a real display-off locks the session straight away, so instead we cover every
/// monitor with a black window and, where the monitor supports DDC/CI, turn its backlight down.
/// </summary>
internal sealed class ScreenBlanker : IDisposable
{
    private readonly List<Form> _overlays = new();
    private readonly Settings _settings;
    private Task _ddc = Task.CompletedTask; // DDC calls run one after another, in order


    public bool IsBlanked { get; private set; }

    public ScreenBlanker(Settings settings)
    {
        _settings = settings;
        // We may have been killed while blanked last time.
        if (_settings.SavedBrightness is { Count: > 0 })
            RestoreBrightness();
    }

    public void Blank()
    {
        if (IsBlanked) return;
        IsBlanked = true;

        foreach (var screen in Screen.AllScreens)
        {
            var f = new Overlay { Bounds = screen.Bounds };
            f.Show();
            f.Bounds = screen.Bounds; // again, in case a DPI change rescaled it while showing
            _overlays.Add(f);
        }

        if (_settings.DimMonitorsWhenBlank)
        {
            var saved = Ddc.GetBrightness();
            if (saved.Count > 0)
            {
                _settings.SavedBrightness = saved;
                _settings.Save();
                var zeros = saved.Select(v => v < 0 ? -1 : 0).ToList();
                QueueDdc(() => Ddc.SetBrightness(zeros));
            }
        }
    }

    public void Unblank(bool wait = false)
    {
        if (!IsBlanked) return;
        IsBlanked = false;

        RestoreBrightness();
        if (wait) _ddc.Wait(TimeSpan.FromSeconds(5));
        foreach (var f in _overlays) { f.Close(); f.Dispose(); }
        _overlays.Clear();
    }

    private void RestoreBrightness()
    {
        var saved = _settings.SavedBrightness;
        if (saved is not { Count: > 0 }) return;
        _settings.SavedBrightness = null;
        _settings.Save();
        QueueDdc(() => Ddc.SetBrightness(saved));
    }

    private void QueueDdc(Action action) =>
        _ddc = _ddc.ContinueWith(_ => { try { action(); } catch { } }, TaskScheduler.Default);

    public void Dispose()
    {
        Unblank(wait: true);
        _ddc.Wait(TimeSpan.FromSeconds(5));
    }

    private sealed class Overlay : Form
    {
        public Overlay()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black;
            ShowInTaskbar = false;
            TopMost = true;
            Cursor = BlankCursor.Value;
        }

        // Don't steal focus from whatever the user was doing.
        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOPMOST = 0x8;
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
                return cp;
            }
        }

        private static readonly Lazy<Cursor> BlankCursor = new(() =>
        {
            using var bmp = new Bitmap(16, 16);
            return new Cursor(bmp.GetHicon());
        });
    }

    /// <summary>Monitor brightness over DDC/CI (dxva2). Slow-ish (tens of ms per monitor), so call off the UI thread.</summary>
    private static class Ddc
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PHYSICAL_MONITOR
        {
            public IntPtr hPhysicalMonitor;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription;
        }

        private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr rect, IntPtr data);

        [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
        [DllImport("dxva2.dll")] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint count);
        [DllImport("dxva2.dll")] private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint count, [Out] PHYSICAL_MONITOR[] monitors);
        [DllImport("dxva2.dll")] private static extern bool DestroyPhysicalMonitors(uint count, PHYSICAL_MONITOR[] monitors);
        [DllImport("dxva2.dll")] private static extern bool GetMonitorBrightness(IntPtr h, out uint min, out uint current, out uint max);
        [DllImport("dxva2.dll")] private static extern bool SetMonitorBrightness(IntPtr h, uint value);

        /// <summary>Brightness per physical monitor in enumeration order; -1 where DDC/CI isn't supported.</summary>
        public static List<int> GetBrightness()
        {
            var result = new List<int>();
            ForEachMonitor(h => result.Add(GetMonitorBrightness(h, out _, out var cur, out _) ? (int)cur : -1));
            return result.Any(v => v >= 0) ? result : new List<int>();
        }

        public static void SetBrightness(List<int> values)
        {
            int i = 0;
            ForEachMonitor(h =>
            {
                if (i < values.Count && values[i] >= 0) SetMonitorBrightness(h, (uint)values[i]);
                i++;
            });
        }

        private static void ForEachMonitor(Action<IntPtr> action)
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hMon, _, _, _) =>
            {
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out uint n) || n == 0) return true;
                var monitors = new PHYSICAL_MONITOR[n];
                if (GetPhysicalMonitorsFromHMONITOR(hMon, n, monitors))
                {
                    try { foreach (var m in monitors) action(m.hPhysicalMonitor); }
                    catch { /* a monitor going away mid-call shouldn't take the app down */ }
                    finally { DestroyPhysicalMonitors(n, monitors); }
                }
                return true;
            }, IntPtr.Zero);
        }
    }
}
