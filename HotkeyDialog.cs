namespace KeepAwake;

/// <summary>Small dialog that captures a new key combination.</summary>
internal sealed class HotkeyDialog : Form
{
    private readonly Label _combo;
    private readonly Button _ok;

    public Keys Hotkey { get; private set; }

    public HotkeyDialog(Keys current)
    {
        Hotkey = current;

        Text = "KeepAwake - Toggle hotkey";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = true;
        TopMost = true;
        StartPosition = FormStartPosition.CenterScreen;
        if (Environment.ProcessPath is { } exe) Icon = Icon.ExtractAssociatedIcon(exe);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };

        layout.Controls.Add(new Label
        {
            AutoSize = true,
            Text = "Press the new key combination.\nIt must include Ctrl and/or Alt (Shift is optional).",
            Margin = new Padding(0, 0, 0, 8),
        });

        _combo = new Label
        {
            AutoSize = false,
            Size = new Size(300, 36),
            TextAlign = ContentAlignment.MiddleCenter,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font(Font.FontFamily, 12f, FontStyle.Bold),
            Text = GlobalHotkey.Format(current),
            Margin = new Padding(0, 0, 0, 10),
        };
        layout.Controls.Add(_combo);

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        _ok = new Button { Text = "Save", DialogResult = DialogResult.OK, AutoSize = true };
        var clear = new Button { Text = "No hotkey", AutoSize = true };
        clear.Click += (_, _) => SetCombo(Keys.None);
        buttons.Controls.AddRange(new Control[] { cancel, _ok, clear });
        layout.Controls.Add(buttons);

        Controls.Add(layout);
        CancelButton = cancel;
    }

    private void SetCombo(Keys keys)
    {
        Hotkey = keys;
        _combo.Text = GlobalHotkey.Format(keys);
    }

    // Capture combos here, before buttons and Alt-mnemonics can swallow them.
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        bool modifierOnly = key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin;
        bool hasCtrlOrAlt = (keyData & (Keys.Control | Keys.Alt)) != 0;

        if (hasCtrlOrAlt && !modifierOnly)
        {
            SetCombo(keyData);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData); // plain Esc/Enter/Tab keep working
    }
}
