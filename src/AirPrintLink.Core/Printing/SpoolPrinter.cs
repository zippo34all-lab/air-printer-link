using System.Drawing;
using System.Drawing.Printing;

namespace AirPrintLink.Core.Printing;

/// <summary>Options applied when spooling a job to a Windows printer.</summary>
public sealed class PrintOptions
{
    public int Copies { get; set; } = 1;
    public bool Color { get; set; } = true;
    public bool Duplex { get; set; }
    public int Dpi { get; set; } = 300;

    /// <summary>If set, render to this file instead of paper (headless verification via "Microsoft Print to PDF").</summary>
    public string? PrintToFile { get; set; }
}

/// <summary>Sends rendered page bitmaps to a Windows printer through the spooler (GDI).</summary>
public static class SpoolPrinter
{
    public static void Print(string printerName, IReadOnlyList<Bitmap> pages, PrintOptions options)
    {
        if (pages.Count == 0)
            throw new InvalidOperationException("No pages to print.");

        using var doc = new PrintDocument { DocumentName = "Air Printer Link" };
        doc.PrinterSettings.PrinterName = printerName;
        if (!doc.PrinterSettings.IsValid)
            throw new InvalidOperationException($"Printer not found or invalid: '{printerName}'.");

        doc.PrinterSettings.Copies = (short)Math.Clamp(options.Copies, 1, 99);
        if (options.Duplex && doc.PrinterSettings.CanDuplex)
            doc.PrinterSettings.Duplex = Duplex.Vertical;
        doc.DefaultPageSettings.Color = options.Color;

        if (!string.IsNullOrEmpty(options.PrintToFile))
        {
            doc.PrinterSettings.PrintToFile = true;
            doc.PrinterSettings.PrintFileName = options.PrintToFile;
        }

        int index = 0;
        doc.PrintPage += (_, e) =>
        {
            var bmp = pages[index];

            // Fill the physical printable area (full page minus hardware margins), not
            // MarginBounds — the latter subtracts the default 1-inch soft margins and shrinks
            // the page to ~80%. Graphics origin sits at the printable area's top-left.
            var pa = e.PageSettings.PrintableArea;
            var area = new RectangleF(0, 0, pa.Width, pa.Height);

            // Rotate landscape pages onto portrait paper (and vice versa) instead of shrinking.
            if ((bmp.Width > bmp.Height) != (area.Width > area.Height))
                bmp.RotateFlip(RotateFlipType.Rotate90FlipNone);

            e.Graphics!.DrawImage(bmp, FitPreservingAspect(bmp.Width, bmp.Height, area));
            index++;
            e.HasMorePages = index < pages.Count;
        };

        doc.Print();
    }

    private static RectangleF FitPreservingAspect(int w, int h, RectangleF area)
    {
        if (w <= 0 || h <= 0) return area;
        var scale = Math.Min(area.Width / w, area.Height / h);
        float dw = w * scale, dh = h * scale;
        float x = area.X + (area.Width - dw) / 2, y = area.Y + (area.Height - dh) / 2;
        return new RectangleF(x, y, dw, dh);
    }
}
