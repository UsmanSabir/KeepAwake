using System.Text.Json;
using Microsoft.Win32;

namespace KeepAwake;

public enum AwakeMode
{
    Off,
    /// <summary>Prevent sleep and display-off via SetThreadExecutionState (the official API).</summary>
    KeepAwake,
    /// <summary>KeepAwake + periodic zero-pixel input so idle-based screen saver / lock never triggers.</summary>
    KeepUnlocked,
}

internal sealed class Settings
{
    public AwakeMode LastActiveMode { get; set; } = AwakeMode.KeepUnlocked;
    public bool ActivateOnStartup { get; set; } = true;
    /// <summary>Global toggle hotkey, e.g. "Ctrl+Alt+K". "None" disables it.</summary>
    public string Hotkey { get; set; } = "Ctrl+Alt+K";
    public bool NotifyOnHotkey { get; set; } = true;

    private static readonly string Dir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KeepAwake");
    private static readonly string FilePath = Path.Combine(Dir, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch { /* corrupt file: fall back to defaults */ }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* non-fatal */ }
    }

    // ---- Start with Windows (per-user Run key, no admin needed) ----
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "KeepAwake";

    public static bool StartWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValue) is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(RunValue, $"\"{Environment.ProcessPath}\"");
            else key.DeleteValue(RunValue, throwOnMissingValue: false);
        }
    }
}
