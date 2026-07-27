using System.Drawing;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace AirPrintLink.Core.Printing;

/// <summary>
/// Renders PDF pages to <see cref="Bitmap"/>s using the built-in Windows PDF engine
/// (Windows.Data.Pdf) — no external native dependency. Each page is rendered at the target DPI.
/// </summary>
public static class PdfRenderer
{
    private const int MaxDimension = 20_000;
    private const long MaxPixelsPerPage = 50_000_000;

    /// <summary>
    /// Renders every page of the PDF at <paramref name="dpi"/>, invoking <paramref name="onPage"/>
    /// once per page. The callback takes ownership of the supplied bitmap (it is independent of any
    /// underlying stream, so it stays valid after this method returns).
    /// </summary>
    public static async Task RenderAsync(string path, int dpi, Func<int, int, Bitmap, Task> onPage, CancellationToken ct)
    {
        var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path)).AsTask(ct);
        using var input = await file.OpenReadAsync().AsTask(ct);
        var pdf = await PdfDocument.LoadFromStreamAsync(input).AsTask(ct);
        var scale = dpi / 96.0; // PdfPage.Size is in 96-DPI device-independent pixels
        int count = (int)pdf.PageCount;

        for (uint i = 0; i < pdf.PageCount; i++)
        {
            ct.ThrowIfCancellationRequested();
            using var page = pdf.GetPage(i);
            var destinationWidth = (long)Math.Max(1, Math.Round(page.Size.Width * scale));
            var destinationHeight = (long)Math.Max(1, Math.Round(page.Size.Height * scale));
            ValidateDimensions(destinationWidth, destinationHeight);
            var options = new PdfPageRenderOptions
            {
                DestinationWidth = (uint)destinationWidth,
                DestinationHeight = (uint)destinationHeight,
            };

            using var output = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(output, options).AsTask(ct);

            using var managed = output.AsStreamForRead();
            using var img = Image.FromStream(managed);
            // Copy into a standalone bitmap so it no longer depends on the stream.
            var bitmap = new Bitmap(img);

            await onPage((int)i, count, bitmap);
        }
    }

    /// <summary>Returns the page count without rendering.</summary>
    public static async Task<int> GetPageCountAsync(string path, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path)).AsTask(ct);
        using var input = await file.OpenReadAsync().AsTask(ct);
        var pdf = await PdfDocument.LoadFromStreamAsync(input).AsTask(ct);
        ct.ThrowIfCancellationRequested();
        return (int)pdf.PageCount;
    }

    private static void ValidateDimensions(long width, long height)
    {
        if (width <= 0 || height <= 0 ||
            width > MaxDimension || height > MaxDimension ||
            width * height > MaxPixelsPerPage)
        {
            throw new InvalidDataException(
                $"Rendered PDF page dimensions are outside safe limits: {width}x{height}.");
        }
    }
}
