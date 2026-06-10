using System.Drawing;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace AirPrintLink.Core.Printing;

/// <summary>
/// Renders PDF pages to <see cref="Bitmap"/>s using the built-in Windows PDF engine
/// (Windows.Data.Pdf) — no external native dependency. Each page is rendered at the target DPI.
/// </summary>
public static class PdfRenderer
{
    /// <summary>
    /// Renders every page of the PDF at <paramref name="dpi"/>, invoking <paramref name="onPage"/>
    /// once per page. The callback takes ownership of the supplied bitmap (it is independent of any
    /// underlying stream, so it stays valid after this method returns).
    /// </summary>
    public static async Task RenderAsync(string path, int dpi, Func<int, int, Bitmap, Task> onPage, CancellationToken ct)
    {
        var bytes = await File.ReadAllBytesAsync(path, ct);

        using var input = new InMemoryRandomAccessStream();
        await input.WriteAsync(bytes.AsBuffer());
        input.Seek(0);

        var pdf = await PdfDocument.LoadFromStreamAsync(input);
        var scale = dpi / 96.0; // PdfPage.Size is in 96-DPI device-independent pixels
        int count = (int)pdf.PageCount;

        for (uint i = 0; i < pdf.PageCount; i++)
        {
            ct.ThrowIfCancellationRequested();
            using var page = pdf.GetPage(i);
            var options = new PdfPageRenderOptions
            {
                DestinationWidth = (uint)Math.Max(1, Math.Round(page.Size.Width * scale)),
                DestinationHeight = (uint)Math.Max(1, Math.Round(page.Size.Height * scale)),
            };

            using var output = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(output, options);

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
        var bytes = await File.ReadAllBytesAsync(path, ct);
        using var input = new InMemoryRandomAccessStream();
        await input.WriteAsync(bytes.AsBuffer());
        input.Seek(0);
        var pdf = await PdfDocument.LoadFromStreamAsync(input);
        return (int)pdf.PageCount;
    }
}
