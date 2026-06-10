namespace AirPrintLink.Core.Models;

/// <summary>Root persisted configuration (machine-wide, %ProgramData%\AirPrintLink\config.json).</summary>
public sealed class AppConfig
{
    public AppSettings Settings { get; set; } = new();
    public List<PrinterShare> Printers { get; set; } = new();
}
