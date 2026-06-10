using AirPrintLink.Core.Models;

namespace AirPrintLink.Core.AirPrint;

/// <summary>
/// Builds the DNS-SD TXT records AirPrint (iOS) needs to discover and use a printer.
/// The set mirrors the design's <c>txtRecords()</c> and Apple's Bonjour Printing Specification.
/// Two rules iOS enforces: the <c>URF</c> key must be present and non-empty, and <c>pdl</c>
/// must include <c>image/urf</c> — otherwise the printer is never listed.
/// </summary>
public static class AirPrintTxtBuilder
{
    /// <summary>URF (Apple Raster) capability string. Must be non-empty.</summary>
    public const string Urf = "V1.4,CP1,PQ4,RS300-600,SRGB24,W8,DM1,IS1";

    public static IReadOnlyList<KeyValuePair<string, string>> Build(
        PrinterShare p,
        AppSettings? settings = null,
        string? host = null,
        int port = 631)
    {
        settings ??= new AppSettings();
        var ty = string.IsNullOrWhiteSpace(p.ShareName) ? p.Name : p.ShareName;
        var rp = string.IsNullOrWhiteSpace(p.Rp) ? "ipp/print" : p.Rp;
        var pdl = string.Join(",", DocumentFormatPolicy.Advertised(settings));

        var txt = new List<KeyValuePair<string, string>>
        {
            Kv("txtvers", "1"),
            Kv("qtotal", "1"),
            Kv("rp", rp),
            Kv("ty", ty),
            Kv("note", p.Location ?? ""),
            Kv("pdl", pdl),
            Kv("URF", Urf),
            Kv("Color", p is { Color: true, ColorCapable: true } ? "T" : "F"),
            Kv("Duplex", p is { Duplex: true, DuplexCapable: true } ? "T" : "F"),
            Kv("Scan", "F"),
            Kv("Fax", "F"),
            Kv("kind", "document"),
            Kv("UUID", p.Uuid),
            Kv("priority", "50"),
        };

        if (!string.IsNullOrEmpty(host))
            txt.Add(Kv("adminurl", $"http://{host}:{port}/"));

        return txt;
    }

    private static KeyValuePair<string, string> Kv(string key, string value) => new(key, value);
}
