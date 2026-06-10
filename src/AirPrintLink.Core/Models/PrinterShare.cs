namespace AirPrintLink.Core.Models;

/// <summary>
/// A local Windows printer together with its AirPrint sharing configuration.
/// Property names intentionally mirror the UI data contract (see design <c>views.jsx</c>),
/// so they serialize (camelCase) straight into the WebView2 UI.
/// </summary>
public sealed class PrinterShare
{
    /// <summary>Stable slug used as the UI/key identifier (independent of display name).</summary>
    public string Id { get; set; } = "";

    /// <summary>Exact Windows spooler printer name — the key used to actually print.</summary>
    public string Name { get; set; } = "";

    /// <summary>Human-readable driver/port line, e.g. "HP LaserJet · USB001".</summary>
    public string Driver { get; set; } = "";

    /// <summary>Whether this printer is advertised over AirPrint.</summary>
    public bool Shared { get; set; }

    /// <summary>AirPrint display name (TXT <c>ty</c>); defaults to <see cref="Name"/>.</summary>
    public string ShareName { get; set; } = "";

    /// <summary>AirPrint location (TXT <c>note</c>).</summary>
    public string Location { get; set; } = "";

    /// <summary>Advertise color support (TXT <c>Color</c>). Only meaningful if <see cref="ColorCapable"/>.</summary>
    public bool Color { get; set; }

    /// <summary>Advertise duplex support (TXT <c>Duplex</c>). Only meaningful if <see cref="DuplexCapable"/>.</summary>
    public bool Duplex { get; set; }

    /// <summary>True if the underlying spooler driver reports color support.</summary>
    public bool ColorCapable { get; set; }

    /// <summary>True if the underlying spooler driver reports duplex support.</summary>
    public bool DuplexCapable { get; set; }

    /// <summary>Stable printer UUID advertised in DNS-SD TXT and IPP printer-uuid.</summary>
    public string Uuid { get; set; } = "";

    /// <summary>IPP resource path (TXT <c>rp</c>), e.g. "ipp/print".</summary>
    public string Rp { get; set; } = "ipp/print";
}
