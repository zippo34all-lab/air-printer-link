namespace AirPrintLink.Core.Models;

/// <summary>Global service/network settings. Mirrors the Settings screen in the design.</summary>
public sealed class AppSettings
{
    /// <summary>IPP listen port (AirPrint standard is 631).</summary>
    public int Port { get; set; } = 631;

    /// <summary>mDNS mechanism: "Managed" (built-in) or "Bonjour" (Apple fallback).</summary>
    public string Mdns { get; set; } = "Managed";

    /// <summary>Rasterization DPI for PDF/URF → spooler. One of 150 / 300 / 600.</summary>
    public int Dpi { get; set; } = 300;

    /// <summary>Launch the tray app at Windows logon.</summary>
    public bool Autostart { get; set; } = true;

    /// <summary>Document formats the IPP server will accept.</summary>
    public AcceptedFormats Formats { get; set; } = new();

    /// <summary>UI theme: "light" or "dark".</summary>
    public string Theme { get; set; } = "light";

    /// <summary>UI language: "system", "ru", or "en".</summary>
    public string Language { get; set; } = "system";
}

/// <summary>Toggles for accepted incoming document formats (see Settings screen).</summary>
public sealed class AcceptedFormats
{
    public bool Pdf { get; set; } = true;
    public bool Urf { get; set; } = true;
    public bool PwgRaster { get; set; } = true;
    public bool Jpeg { get; set; } = true;
    public bool Png { get; set; } = true;
}
