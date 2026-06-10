using Microsoft.Win32;

namespace AirPrintLink.App;

/// <summary>Manages the per-user "run at logon" registry entry for the tray app.</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "AirPrintLink";

    public static void Apply(bool enabled)
    {
        if (enabled) Enable();
        else Disable();
    }

    public static void Enable()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            key?.SetValue(ValueName, $"\"{Application.ExecutablePath}\"");
        }
        catch { /* non-fatal */ }
    }

    public static void Disable()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch { /* non-fatal */ }
    }
}
