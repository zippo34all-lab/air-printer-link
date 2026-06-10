using System.Drawing.Printing;
using System.Security.Cryptography;
using System.Text;
using AirPrintLink.Core.Models;

namespace AirPrintLink.Core.Printing;

/// <summary>Enumerates installed Windows printers and their capabilities into <see cref="PrinterShare"/>s.</summary>
public static class WindowsPrinters
{
    public static List<PrinterShare> Enumerate()
    {
        var result = new List<PrinterShare>();
        foreach (string? name in PrinterSettings.InstalledPrinters)
        {
            if (string.IsNullOrWhiteSpace(name))
                continue;

            bool color = false, duplex = false;
            try
            {
                var ps = new PrinterSettings { PrinterName = name };
                color = ps.SupportsColor;
                duplex = ps.CanDuplex;
            }
            catch { /* some virtual printers throw on capability probing */ }

            var slug = Slug(name);
            result.Add(new PrinterShare
            {
                Id = slug,
                Name = name,
                Driver = "Windows printer",
                Shared = false,
                ShareName = name,
                Location = "",
                Color = color,
                ColorCapable = color,
                Duplex = false,
                DuplexCapable = duplex,
                Uuid = StableUuid(name),
                Rp = "ipp/print/" + slug,
            });
        }
        return result;
    }

    public static string Slug(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s.ToLowerInvariant())
            sb.Append(char.IsLetterOrDigit(ch) ? ch : '-');
        return sb.ToString().Trim('-');
    }

    /// <summary>A stable per-printer UUID derived from its name, so it persists across restarts.</summary>
    public static string StableUuid(string name) =>
        new Guid(MD5.HashData(Encoding.UTF8.GetBytes("AirPrintLink:" + name))).ToString();
}
