using AirPrintLink.Core.Models;

namespace AirPrintLink.Core;

/// <summary>
/// A seed printer used before real printer enumeration (Ф3) and the UI (Ф5) exist, so discovery
/// and the IPP server are testable end-to-end from day one.
/// </summary>
public static class DemoData
{
    public static PrinterShare DemoPrinter() => new()
    {
        Id = "demo",
        Name = "AirPrint Link Demo",
        Driver = "Virtual · debug",
        Shared = true,
        ShareName = "AirPrint Link Demo",
        Location = "Test",
        Color = true,
        ColorCapable = true,
        Duplex = false,
        DuplexCapable = false,
        Uuid = "11112222-3333-4444-5555-666677778888",
        Rp = "ipp/print",
    };
}
