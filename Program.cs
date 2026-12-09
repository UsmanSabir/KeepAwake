namespace KeepAwake;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(initiallyOwned: true, @"Local\KeepAwake-TrayUtility", out bool isFirst);
        if (!isFirst) return; // already running

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApp());
    }
}
