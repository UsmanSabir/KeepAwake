using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace KeepAwake;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AwakeMode
{
    Off,
    /// <summary>Prevent sleep (and optionally display-off) via SetThreadExecutionState.</summary>
    KeepAwake,
    /// <summary>KeepAwake + periodic zero-pixel input so idle-based screen saver / lock never triggers.</summary>
    KeepUnlocked,
}

internal sealed class Settings
{
    public AwakeMode LastActiveMode { get; set; } = AwakeMode.KeepUnlocked;
    public bool ActivateOnStartup { get; set; } = true;
    /// <summary>
    /// KeepAwake mode: false lets Windows turn the display off as usual.
    /// KeepUnlocked mode: false blanks the screen ourselves after BlankAfterMinutes without real input
    /// (a real display-off would lock the session on many machines).
    /// </summary>
    public bool KeepScreenOn { get; set; } = true;
    public int BlankAfterMinutes { get; set; } = 5;
    public bool DimMonitorsWhenBlank { get; set; } = true;
    /// <summary>Brightness to restore after blanking. Persisted so a crash doesn't leave monitors dark.</summary>
    public List<int>? SavedBrightness { get; set; }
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
