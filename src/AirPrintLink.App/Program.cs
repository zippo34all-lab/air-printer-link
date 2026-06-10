namespace AirPrintLink.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Single instance: a second launch just exits (the tray icon is already there).
        using var mutex = new Mutex(true, "AirPrintLink.App.SingleInstance", out bool created);
        if (!created)
            return;

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
