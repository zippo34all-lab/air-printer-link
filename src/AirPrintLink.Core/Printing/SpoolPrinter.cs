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

/// <summary>
/// Copy strategy for a printer: use the driver when it reports enough capacity; otherwise replay
/// the document as separate print jobs so the exact requested count is preserved.
/// </summary>
public readonly record struct PrintCopyPlan(int DriverCopies, int SoftwarePasses);

/// <summary>Sends rendered page bitmaps to a Windows printer through the spooler (GDI).</summary>
public static class SpoolPrinter
{
    public static PrintCopyPlan PlanCopies(string printerName, int requestedCopies)
    {
        var settings = new PrinterSettings { PrinterName = printerName };
        if (!settings.IsValid)
            throw new InvalidOperationException($"Printer not found or invalid: '{printerName}'.");

        var requested = Math.Clamp(requestedCopies, 1, 99);
        var maximum = Math.Max(settings.MaximumCopies, 1);
        return requested <= maximum
            ? new PrintCopyPlan(requested, 1)
            : new PrintCopyPlan(1, requested);
    }

    public static void Print(string printerName, IReadOnlyList<Bitmap> pages, PrintOptions options)
    {
        if (pages.Count == 0)
            throw new InvalidOperationException("No pages to print.");

        PrintCore(printerName, pages.Count, index => pages[index], ownsPages: false, options);
    }

    /// <summary>
    /// Lazily obtains and prints one page at a time. Each bitmap returned by
    /// <paramref name="pageFactory"/> is disposed immediately after it has been drawn, keeping
    /// large multi-page jobs from retaining every raster in memory until the job completes.
    /// </summary>
    public static void PrintOwnedPages(
        string printerName,
        int pageCount,
        Func<int, Bitmap> pageFactory,
        PrintOptions options,
        Action<int>? pagePrinted = null)
    {
        ArgumentNullException.ThrowIfNull(pageFactory);
        if (pageCount <= 0)
            throw new InvalidOperationException("No pages to print.");

        PrintCore(printerName, pageCount, pageFactory, ownsPages: true, options, pagePrinted);
    }

    /// <summary>
    /// Prints an owned, lazily decoded sequence whose page count is not known up front. The
    /// enumerator is advanced only after the current page has been drawn and disposed.
    /// </summary>
    public static int PrintOwnedPages(
        string printerName,
        IEnumerable<Bitmap> pages,
        PrintOptions options,
        Action<int>? pagePrinted = null)
    {
        ArgumentNullException.ThrowIfNull(pages);
        using var enumerator = pages.GetEnumerator();
        Bitmap? current = null;
        var printed = 0;

        try
        {
            using var doc = CreateDocument(printerName, options);
            if (!enumerator.MoveNext())
                throw new InvalidOperationException("No pages to print.");
            current = enumerator.Current;

            doc.PrintPage += (_, e) =>
            {
                var page = current ?? throw new InvalidOperationException("Page source ended unexpectedly.");
                current = null;
                try
                {
                    DrawPage(page, e);
                }
                finally
                {
                    page.Dispose();
                }

                printed++;
                pagePrinted?.Invoke(printed);
                if (enumerator.MoveNext())
                {
                    current = enumerator.Current;
                    e.HasMorePages = true;
                }
                else
                {
                    e.HasMorePages = false;
                }
            };

            doc.Print();
            if (current is not null)
            {
                throw new InvalidOperationException(
                    $"Print driver stopped after {printed} page(s) before the document completed.");
            }
            return printed;
        }
        finally
        {
            // Covers driver failures before PrintPage and a prefetched final page after an abort.
            current?.Dispose();
        }
    }

    private static void PrintCore(
        string printerName,
        int pageCount,
        Func<int, Bitmap> pageFactory,
        bool ownsPages,
        PrintOptions options,
        Action<int>? pagePrinted = null)
    {
        using var doc = CreateDocument(printerName, options);
        int index = 0;
        doc.PrintPage += (_, e) =>
        {
            Bitmap? bmp = null;
            try
            {
                bmp = pageFactory(index);
                DrawPage(bmp, e);
            }
            finally
            {
                if (ownsPages)
                    bmp?.Dispose();
            }

            index++;
            pagePrinted?.Invoke(index);
            e.HasMorePages = index < pageCount;
        };

        doc.Print();
        if (index != pageCount)
        {
            throw new InvalidOperationException(
                $"Print driver stopped after {index} of {pageCount} page(s).");
        }
    }

    private static PrintDocument CreateDocument(string printerName, PrintOptions options)
    {
        var doc = new PrintDocument { DocumentName = "Air Printer Link" };
        try
        {
            doc.PrinterSettings.PrinterName = printerName;
            if (!doc.PrinterSettings.IsValid)
                throw new InvalidOperationException($"Printer not found or invalid: '{printerName}'.");

            var copies = Math.Clamp(options.Copies, 1, 99);
            var maximumCopies = Math.Max(doc.PrinterSettings.MaximumCopies, 1);
            if (copies > maximumCopies)
            {
                throw new InvalidOperationException(
                    $"Printer supports at most {maximumCopies} driver-handled copies; requested {copies}.");
            }
            doc.PrinterSettings.Copies = (short)copies;
            doc.PrinterSettings.Collate = true;
            if (options.Duplex && doc.PrinterSettings.CanDuplex)
                doc.PrinterSettings.Duplex = Duplex.Vertical;
            doc.DefaultPageSettings.Color = options.Color;

            if (!string.IsNullOrEmpty(options.PrintToFile))
            {
                doc.PrinterSettings.PrintToFile = true;
                doc.PrinterSettings.PrintFileName = options.PrintToFile;
            }

            return doc;
        }
        catch
        {
            doc.Dispose();
            throw;
        }
    }

    private static void DrawPage(Bitmap bmp, PrintPageEventArgs e)
    {
        // Fill the physical printable area (full page minus hardware margins), not MarginBounds —
        // the latter subtracts the default 1-inch soft margins and shrinks the page to ~80%.
        var pa = e.PageSettings.PrintableArea;
        var area = new RectangleF(0, 0, pa.Width, pa.Height);

        // Rotate landscape pages onto portrait paper (and vice versa) instead of shrinking.
        if ((bmp.Width > bmp.Height) != (area.Width > area.Height))
            bmp.RotateFlip(RotateFlipType.Rotate90FlipNone);

        e.Graphics!.DrawImage(bmp, FitPreservingAspect(bmp.Width, bmp.Height, area));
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
