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
    public string MediaName { get; set; } = "iso_a4_210x297mm";
    public int MediaWidth { get; set; } = 21000;
    public int MediaHeight { get; set; } = 29700;
    public string Scaling { get; set; } = "none";
    public int OrientationRequested { get; set; } = 3;
    public bool MediaSpecified { get; set; }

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
        // A number of shared/legacy Windows drivers report copy support but ignore dmCopies.
        // Replaying the complete document guarantees the exact, collated IPP copy count.
        return new PrintCopyPlan(1, requested);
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
            if (!enumerator.MoveNext())
                throw new InvalidOperationException("No pages to print.");
            current = enumerator.Current;
            DetectMediaFromPage(current, options);
            using var doc = CreateDocument(printerName, options);

            doc.PrintPage += (_, e) =>
            {
                var page = current ?? throw new InvalidOperationException("Page source ended unexpectedly.");
                current = null;
                try
                {
                    DrawPage(page, e, options);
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
        int index = 0;
        Bitmap? prefetched = null;
        try
        {
            prefetched = pageFactory(0);
            DetectMediaFromPage(prefetched, options);
        }
        catch
        {
            if (ownsPages) prefetched?.Dispose();
            throw;
        }
        PrintDocument doc;
        try
        {
            doc = CreateDocument(printerName, options);
        }
        catch
        {
            if (ownsPages) prefetched?.Dispose();
            throw;
        }
        using (doc)
        {
        doc.PrintPage += (_, e) =>
        {
            Bitmap? bmp = null;
            try
            {
                bmp = index == 0 ? prefetched : pageFactory(index);
                if (index == 0) prefetched = null;
                DrawPage(bmp, e, options);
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
    }

    internal static void DetectMediaFromPage(Bitmap page, PrintOptions options)
    {
        if (options.MediaSpecified || page.Width <= 0 || page.Height <= 0) return;
        var ratio = Math.Max(page.Width, page.Height) / (double)Math.Min(page.Width, page.Height);
        var choices = new[]
        {
            (Ratio: 297d / 210, Name: "iso_a4_210x297mm", Width: 21000, Height: 29700),
            (Ratio: 11d / 8.5, Name: "na_letter_8.5x11in", Width: 21590, Height: 27940),
            (Ratio: 14d / 8.5, Name: "na_legal_8.5x14in", Width: 21590, Height: 35560),
        };
        var match = choices.MinBy(c => Math.Abs(c.Ratio - ratio));
        options.MediaName = match.Name;
        options.MediaWidth = match.Width;
        options.MediaHeight = match.Height;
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
            doc.DefaultPageSettings.PaperSize = ResolvePaperSize(
                doc.PrinterSettings.PaperSizes,
                options.MediaName,
                options.MediaWidth,
                options.MediaHeight);
            doc.DefaultPageSettings.Landscape = options.OrientationRequested is 4 or 5;
            doc.OriginAtMargins = false;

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

    internal static PaperSize ResolvePaperSize(
        PrinterSettings.PaperSizeCollection available,
        string mediaName,
        int widthHundredthsMm,
        int heightHundredthsMm) =>
        ResolvePaperSize(available.Cast<PaperSize>(), mediaName, widthHundredthsMm, heightHundredthsMm);

    internal static PaperSize ResolvePaperSize(
        IEnumerable<PaperSize> available,
        string mediaName,
        int widthHundredthsMm,
        int heightHundredthsMm)
    {
        var kind = mediaName.Equals("na_letter_8.5x11in", StringComparison.OrdinalIgnoreCase)
            ? PaperKind.Letter
            : mediaName.Equals("iso_a4_210x297mm", StringComparison.OrdinalIgnoreCase)
                ? PaperKind.A4
                : mediaName.Equals("na_legal_8.5x14in", StringComparison.OrdinalIgnoreCase)
                    ? PaperKind.Legal
                : PaperKind.Custom;
        foreach (PaperSize paper in available)
            if (paper.Kind == kind) return paper;

        // PaperSize dimensions use hundredths of an inch. Supplying a custom size is preferable
        // to silently falling back to the driver's current default (commonly Letter).
        var width = Math.Max(1, (int)Math.Round(widthHundredthsMm / 25.4));
        var height = Math.Max(1, (int)Math.Round(heightHundredthsMm / 25.4));
        return new PaperSize(mediaName, width, height);
    }

    private static void DrawPage(Bitmap bmp, PrintPageEventArgs e, PrintOptions options)
    {
        // GDI's origin is the printable-area origin. Offset by the driver's hard margins so the
        // destination describes the physical sheet. Anything unreachable is naturally clipped.
        var bounds = e.PageSettings.Bounds;
        var physicalPage = new RectangleF(
            -e.PageSettings.HardMarginX,
            -e.PageSettings.HardMarginY,
            bounds.Width,
            bounds.Height);
        var printable = e.PageSettings.PrintableArea;
        var printableAtOrigin = new RectangleF(0, 0, printable.Width, printable.Height);

        if ((bmp.Width > bmp.Height) != (physicalPage.Width > physicalPage.Height))
            bmp.RotateFlip(RotateFlipType.Rotate90FlipNone);
        if (options.OrientationRequested is 5 or 6)
            bmp.RotateFlip(RotateFlipType.Rotate180FlipNone);

        // Actual Size is the default. Explicit IPP fit/fill modes are handled without changing
        // the behavior of clients that request them.
        var requestedSheet = RequestedSheetBounds(physicalPage, options);
        var destination = GetDestination(
            bmp.Width, bmp.Height, requestedSheet, printableAtOrigin, options.Scaling);
        e.Graphics!.DrawImage(
            bmp,
            destination,
            new RectangleF(0, 0, bmp.Width, bmp.Height),
            GraphicsUnit.Pixel);
    }

    /// <summary>
    /// Converts the IPP media dimensions to GDI's 1/100-inch coordinates. Using this rectangle
    /// instead of stretching independently to driver Bounds keeps the horizontal and vertical
    /// scale identical, so margins embedded in the submitted page remain unchanged.
    /// </summary>
    internal static RectangleF RequestedSheetBounds(RectangleF physicalPage, PrintOptions options)
    {
        var width = (float)(options.MediaWidth / 25.4);
        var height = (float)(options.MediaHeight / 25.4);
        if (physicalPage.Width > physicalPage.Height && width < height)
            (width, height) = (height, width);
        else if (physicalPage.Width < physicalPage.Height && width > height)
            (width, height) = (height, width);

        return new RectangleF(
            physicalPage.X + (physicalPage.Width - width) / 2,
            physicalPage.Y + (physicalPage.Height - height) / 2,
            width,
            height);
    }

    internal static RectangleF GetDestination(
        int width, int height, RectangleF physicalPage, RectangleF printableArea, string scaling)
    {
        return scaling.ToLowerInvariant() switch
        {
            "fit" or "auto-fit" => FitPreservingAspect(width, height, printableArea),
            "fill" => FillPreservingAspect(width, height, physicalPage),
            _ => physicalPage,
        };
    }

    private static RectangleF FitPreservingAspect(int w, int h, RectangleF area)
    {
        if (w <= 0 || h <= 0) return area;
        var scale = Math.Min(area.Width / w, area.Height / h);
        float dw = w * scale, dh = h * scale;
        float x = area.X + (area.Width - dw) / 2, y = area.Y + (area.Height - dh) / 2;
        return new RectangleF(x, y, dw, dh);
    }

    private static RectangleF FillPreservingAspect(int w, int h, RectangleF area)
    {
        if (w <= 0 || h <= 0) return area;
        var scale = Math.Max(area.Width / w, area.Height / h);
        var dw = w * scale;
        var dh = h * scale;
        return new RectangleF(area.X + (area.Width - dw) / 2, area.Y + (area.Height - dh) / 2, dw, dh);
    }
}
