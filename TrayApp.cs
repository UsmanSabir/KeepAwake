using Microsoft.Win32;

namespace KeepAwake;

internal sealed class TrayApp : ApplicationContext
{
    // Nudge only when the user has been idle this long, so we never interfere with real input.
    private static readonly TimeSpan NudgeWhenIdleFor = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(15);
    private static readonly int[] BlankAfterChoices = { 1, 2, 5, 10, 15, 30 };

    private readonly Settings _settings = Settings.Load();
    private readonly NotifyIcon _tray;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly Dictionary<AwakeMode, Icon> _icons;

    private readonly ToolStripMenuItem _status = new() { Enabled = false };
    private readonly ToolStripMenuItem _miUnlocked = new("Keep awake && unlocked");
    private readonly ToolStripMenuItem _miAwake = new("Keep awake only (may still lock)");
    private readonly ToolStripMenuItem _miOff = new("Off");
    private readonly ToolStripMenuItem _miScreenOn = new("Keep screen on");
    private readonly ToolStripMenuItem _miBlankAfter = new("Blank screen after");
    private readonly ToolStripMenuItem _miBlankNow = new("Blank screen now");
    private readonly ToolStripMenuItem _miDuration = new("Activate for");
    private readonly ToolStripMenuItem _miStartup = new("Start with Windows");
    private readonly ToolStripMenuItem _miActivateOnStart = new("Activate when app starts");
    private readonly ToolStripMenuItem _miHotkey = new();
    private readonly GlobalHotkey _hotkey = new();
    private readonly ScreenBlanker _blanker;
    private readonly System.Windows.Forms.Timer _inputTimer;

    private AwakeMode _mode = AwakeMode.Off;
    private DateTime? _expiresAt;
    private TimeSpan? _durationChoice;
    private bool _sessionLocked;
    private bool _hotkeyDialogOpen;

    // GetLastInputInfo also sees our own nudges, so real input is tracked separately.
    private uint _lastNudgeTick;
    private uint _lastSeenInputTick;
    private uint _lastRealInputTick;
    private uint _blankedAtTick;

    private static readonly (string Label, TimeSpan? Span)[] Durations =
    {
        ("Indefinitely", null),
        ("15 minutes", TimeSpan.FromMinutes(15)),
        ("30 minutes", TimeSpan.FromMinutes(30)),
        ("1 hour", TimeSpan.FromHours(1)),
        ("2 hours", TimeSpan.FromHours(2)),
        ("4 hours", TimeSpan.FromHours(4)),
        ("8 hours", TimeSpan.FromHours(8)),
    };

    public TrayApp()
    {
        _icons = Enum.GetValues<AwakeMode>().ToDictionary(m => m, Icons.For);
        _blanker = new ScreenBlanker(_settings);
        _lastSeenInputTick = _lastRealInputTick = Native.LastInputTick();

        _miUnlocked.Click += (_, _) => SetMode(AwakeMode.KeepUnlocked, keepExpiry: true);
        _miAwake.Click += (_, _) => SetMode(AwakeMode.KeepAwake, keepExpiry: true);
        _miOff.Click += (_, _) => SetMode(AwakeMode.Off);

        _miScreenOn.Click += (_, _) =>
        {
            _settings.KeepScreenOn = !_settings.KeepScreenOn;
            _settings.Save();
            if (_settings.KeepScreenOn) _blanker.Unblank();
            ApplyExecutionState();
            Refresh();
        };

        foreach (int minutes in BlankAfterChoices)
        {
            var item = new ToolStripMenuItem(minutes == 1 ? "1 minute idle" : $"{minutes} minutes idle") { Tag = minutes };
            item.Click += (_, _) =>
            {
                _settings.BlankAfterMinutes = minutes;
                _settings.Save();
                Refresh();
            };
            _miBlankAfter.DropDownItems.Add(item);
        }

        _miBlankNow.Click += (_, _) => BlankNow();

        foreach (var (label, span) in Durations)
        {
            var item = new ToolStripMenuItem(label) { Tag = span };
            item.Click += (_, _) =>
            {
                var mode = _mode == AwakeMode.Off ? _settings.LastActiveMode : _mode;
                SetMode(mode);
                _durationChoice = span;
                _expiresAt = span is { } s ? DateTime.Now + s : null;
                Refresh();
            };
            _miDuration.DropDownItems.Add(item);
        }

        _miStartup.Checked = Settings.StartWithWindows;
        _miStartup.Click += (_, _) =>
        {
            try { Settings.StartWithWindows = !_miStartup.Checked; }
            catch (Exception ex) { Notify("Could not change startup setting: " + ex.Message); }
            _miStartup.Checked = Settings.StartWithWindows;
        };

        _miActivateOnStart.Checked = _settings.ActivateOnStartup;
        _miActivateOnStart.Click += (_, _) =>
        {
            _settings.ActivateOnStartup = _miActivateOnStart.Checked = !_miActivateOnStart.Checked;
            _settings.Save();
        };

        var menu = new ContextMenuStrip();
        menu.Items.AddRange(new ToolStripItem[]
        {
            _status,
            new ToolStripSeparator(),
            _miUnlocked, _miAwake, _miOff,
            new ToolStripSeparator(),
            _miScreenOn, _miBlankAfter, _miBlankNow,
            new ToolStripSeparator(),
            _miDuration,
            new ToolStripSeparator(),
            _miHotkey,
            _miStartup, _miActivateOnStart,
            new ToolStripSeparator(),
            new ToolStripMenuItem("Exit", null, (_, _) => ExitThread()),
        });
        menu.Opening += (_, _) => Refresh();

        _tray = new NotifyIcon { ContextMenuStrip = menu, Visible = true };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) Toggle();
        };

        _timer = new System.Windows.Forms.Timer { Interval = (int)TickInterval.TotalMilliseconds };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();

        _inputTimer = new System.Windows.Forms.Timer { Interval = 500 };
        _inputTimer.Tick += (_, _) => CheckInput();
        _inputTimer.Start();

        SystemEvents.SessionSwitch += OnSessionSwitch;

        _miHotkey.Click += (_, _) => ChangeHotkey();
        _hotkey.Pressed += OnHotkey;
        ApplyHotkey(GlobalHotkey.Parse(_settings.Hotkey), announceFailure: true);

        SetMode(_settings.ActivateOnStartup ? _settings.LastActiveMode : AwakeMode.Off);
    }

    private void Toggle() => SetMode(_mode == AwakeMode.Off ? _settings.LastActiveMode : AwakeMode.Off);

    private void OnHotkey()
    {
        Toggle();
        if (_settings.NotifyOnHotkey) Notify(_status.Text ?? "");
    }

    /// <returns>true if the hotkey is now active (or intentionally none).</returns>
    private bool ApplyHotkey(Keys keys, bool announceFailure)
    {
        string? error = _hotkey.Register(keys);
        _miHotkey.Text = $"Toggle hotkey: {GlobalHotkey.Format(keys)}...";
        if (error is null) return true;

        _miHotkey.Text = $"Toggle hotkey: {GlobalHotkey.Format(keys)} (unavailable)...";
        if (announceFailure)
            Notify($"Hotkey {GlobalHotkey.Format(keys)} is in use by another app. Right-click the tray icon to pick another.");
        return false;
    }

    private void ChangeHotkey()
    {
        if (_hotkeyDialogOpen) return;
        _hotkeyDialogOpen = true;
        var previous = GlobalHotkey.Parse(_settings.Hotkey);
        _hotkey.Unregister(); // so pressing the current combo in the dialog doesn't toggle
        try
        {
            using var dlg = new HotkeyDialog(previous);
            if (dlg.ShowDialog() == DialogResult.OK && dlg.Hotkey != previous)
            {
                if (ApplyHotkey(dlg.Hotkey, announceFailure: false))
                {
                    _settings.Hotkey = GlobalHotkey.Format(dlg.Hotkey);
                    _settings.Save();
                    return;
                }
                MessageBox.Show($"{GlobalHotkey.Format(dlg.Hotkey)} is already used by another application.\nKeeping {GlobalHotkey.Format(previous)}.",
                    "KeepAwake", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            ApplyHotkey(previous, announceFailure: false);
        }
        finally { _hotkeyDialogOpen = false; }
    }

    private void SetMode(AwakeMode mode, bool keepExpiry = false)
    {
        _mode = mode;
        if (mode != AwakeMode.KeepUnlocked) _blanker.Unblank();
        if (!keepExpiry || mode == AwakeMode.Off) { _expiresAt = null; _durationChoice = null; }

        ApplyExecutionState();

        if (mode != AwakeMode.Off && mode != _settings.LastActiveMode)
        {
            _settings.LastActiveMode = mode;
            _settings.Save();
        }

        Tick();
    }

    // In unlocked mode Windows must never turn the display off itself: on many machines
    // (Modern Standby + lock policy) a display-off locks the session immediately.
    // "Screen off" there means our own blank overlay instead, see CheckInput().
    private bool ScreenStaysOn => _mode == AwakeMode.KeepUnlocked || _settings.KeepScreenOn;

    private bool AutoBlankEnabled => _mode == AwakeMode.KeepUnlocked && !_settings.KeepScreenOn;

    private void ApplyExecutionState()
    {
        var flags = Native.ExecutionState.Continuous; // on its own this clears our previous request
        if (_mode != AwakeMode.Off)
        {
            flags |= Native.ExecutionState.SystemRequired;
            if (ScreenStaysOn) flags |= Native.ExecutionState.DisplayRequired;
        }
        Native.SetThreadExecutionState(flags);
    }

    private void Tick()
    {
        if (_expiresAt is { } exp && DateTime.Now >= exp)
        {
            _expiresAt = null;
            SetMode(AwakeMode.Off);
            Notify("Timer finished: normal sleep and lock behaviour restored.");
            return;
        }

        if (_mode == AwakeMode.KeepUnlocked && !_sessionLocked && Native.IdleTime() >= NudgeWhenIdleFor)
        {
            _lastNudgeTick = (uint)Environment.TickCount;
            Native.NudgeInput();
        }

        Refresh();
    }

    private void CheckInput()
    {
        uint last = Native.LastInputTick();
        if (last != _lastSeenInputTick)
        {
            _lastSeenInputTick = last;
            bool ours = unchecked(last - _lastNudgeTick) < 250; // our nudge registers within a few ms
            if (!ours) _lastRealInputTick = last;
        }

        if (_blanker.IsBlanked)
        {
            if (unchecked((int)(_lastRealInputTick - _blankedAtTick)) > 0 || _sessionLocked)
            {
                _blanker.Unblank();
                Refresh();
            }
            return;
        }

        if (AutoBlankEnabled && !_sessionLocked)
        {
            uint idleMs = unchecked((uint)Environment.TickCount - _lastRealInputTick);
            if (idleMs >= _settings.BlankAfterMinutes * 60_000u)
                Blank(graceMs: 0);
        }
    }

    private void BlankNow() => Blank(graceMs: 1000); // ignore the hand still settling after the click

    private void Blank(int graceMs)
    {
        if (_mode != AwakeMode.KeepUnlocked || _sessionLocked) return;
        _blankedAtTick = unchecked((uint)Environment.TickCount + (uint)graceMs);
        _blanker.Blank();
        Refresh();
    }

    private void Refresh()
    {
        string text = _mode switch
        {
            AwakeMode.KeepUnlocked when _blanker.IsBlanked => "Awake & unlocked, screen blanked",
            AwakeMode.KeepUnlocked when !_settings.KeepScreenOn => $"Awake & unlocked, screen blanks after {_settings.BlankAfterMinutes} min",
            AwakeMode.KeepUnlocked => "Awake & unlocked",
            AwakeMode.KeepAwake => ScreenStaysOn ? "Awake (screen on)" : "Awake (screen can turn off)",
            _ => "Off",
        };
        if (_mode != AwakeMode.Off)
            text += _expiresAt is { } exp ? $" · {FormatRemaining(exp - DateTime.Now)} left" : " · indefinitely";

        _status.Text = text;
        _tray.Text = Truncate("KeepAwake: " + text, 127);
        _tray.Icon = _icons[_mode];

        _miUnlocked.Checked = _mode == AwakeMode.KeepUnlocked;
        _miAwake.Checked = _mode == AwakeMode.KeepAwake;
        _miOff.Checked = _mode == AwakeMode.Off;

        _miScreenOn.Checked = _settings.KeepScreenOn;
        _miBlankAfter.Enabled = AutoBlankEnabled;
        foreach (ToolStripMenuItem item in _miBlankAfter.DropDownItems)
            item.Checked = Equals(item.Tag, _settings.BlankAfterMinutes);
        _miBlankNow.Enabled = _mode == AwakeMode.KeepUnlocked && !_blanker.IsBlanked;

        foreach (ToolStripMenuItem item in _miDuration.DropDownItems)
            item.Checked = _mode != AwakeMode.Off && Equals(item.Tag, _durationChoice);
    }

    private static string FormatRemaining(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:D2}m" : $"{Math.Max(1, (int)Math.Ceiling(t.TotalMinutes))}m";
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
        {
            _sessionLocked = true;
            _blanker.Unblank();
        }
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect)
            _sessionLocked = false;
    }

    private void Notify(string message) => _tray.ShowBalloonTip(4000, "KeepAwake", message, ToolTipIcon.Info);

    protected override void ExitThreadCore()
    {
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        _hotkey.Dispose();
        _timer.Stop();
        _inputTimer.Stop();
        _blanker.Dispose();
        Native.SetThreadExecutionState(Native.ExecutionState.Continuous);
        _tray.Visible = false;
        _tray.Dispose();
        foreach (var icon in _icons.Values) icon.Dispose();
        base.ExitThreadCore();
    }
}
