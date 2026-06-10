using System.Drawing;
using AirPrintLink.Core.Jobs;
using AirPrintLink.Core.Models;
using Microsoft.Extensions.Logging;

namespace AirPrintLink.Core.Printing;

/// <summary>
/// The real print pipeline: decode the received document (PDF, Apple Raster/URF, PWG Raster,
/// or JPEG/PNG) to
/// page bitmaps, then spool them to the mapped Windows printer applying its color/duplex settings
/// and the configured DPI.
/// </summary>
public sealed class WindowsPrintProcessor : IPrintProcessor
{
    private readonly AppSettings _settings;
    private readonly ILogger? _log;

    public WindowsPrintProcessor(AppSettings settings, ILogger? log = null)
    {
        _settings = settings;
        _log = log;
    }

    public async Task ProcessAsync(
        PrintJobInfo job,
        string documentPath,
        string documentFormat,
        PrinterShare printer,
        Action<PrintJobInfo> progress,
        CancellationToken ct)
    {
        var pages = new List<Bitmap>();
        try
        {
            var head = await ReadHeadAsync(documentPath, ct);

            if (IsPdf(documentFormat, head))
            {
                _log?.LogInformation("[render] PDF -> rasters @ {Dpi} dpi", _settings.Dpi);
                await PdfRenderer.RenderAsync(documentPath, _settings.Dpi, (i, total, bmp) =>
                {
                    pages.Add(bmp);
                    job.Pages = total;
                    job.Progress = total > 0 ? (int)((i + 1) * 80.0 / total) : 0;
                    progress(job);
                    return Task.CompletedTask;
                }, ct);
            }
            else if (UrfDecoder.LooksLikeUrf(head) || documentFormat.Contains("urf", StringComparison.OrdinalIgnoreCase))
            {
                _log?.LogInformation("[render] URF (Apple Raster) -> rasters");
                pages.AddRange(UrfDecoder.Decode(await File.ReadAllBytesAsync(documentPath, ct)));
                job.Pages = pages.Count;
                job.Type = "photo";
                job.Progress = 80;
                progress(job);
            }
            else if (PwgRasterDecoder.LooksLikePwgRaster(head) ||
                     documentFormat.Contains("pwg-raster", StringComparison.OrdinalIgnoreCase) ||
                     documentFormat.Contains("cups-raster", StringComparison.OrdinalIgnoreCase))
            {
                _log?.LogInformation("[render] PWG Raster -> rasters");
                pages.AddRange(PwgRasterDecoder.Decode(await File.ReadAllBytesAsync(documentPath, ct)));
                job.Pages = pages.Count;
                job.Type = "photo";
                job.Progress = 80;
                progress(job);
            }
            else if (IsImage(documentFormat, head))
            {
                _log?.LogInformation("[render] image ({Format}) -> raster", documentFormat);
                pages.Add(ImageDecoder.Load(await File.ReadAllBytesAsync(documentPath, ct)));
                job.Pages = 1;
                job.Type = "photo";
                job.Progress = 80;
                progress(job);
            }
            else
            {
                throw new NotSupportedException($"Unsupported document format: {documentFormat}");
            }

            if (pages.Count == 0)
                throw new InvalidOperationException("Document produced no pages.");

            var options = new PrintOptions
            {
                Copies = 1,
                Color = printer is { Color: true, ColorCapable: true },
                Duplex = printer is { Duplex: true, DuplexCapable: true },
                Dpi = _settings.Dpi,
            };

            // "Microsoft Print to PDF" needs an explicit target file — without one the driver
            // opens an interactive save dialog, which hangs in a service session.
            if (printer.Name.Equals("Microsoft Print to PDF", StringComparison.OrdinalIgnoreCase))
            {
                options.PrintToFile = Path.Combine(Path.GetDirectoryName(documentPath)!, "output.pdf");
                _log?.LogInformation("[spool] Microsoft Print to PDF -> {File}", options.PrintToFile);
            }

            _log?.LogInformation("[spool] {Pages} page(s) -> {Printer}", pages.Count, printer.Name);
            await Task.Run(() => SpoolPrinter.Print(printer.Name, pages, options), ct);
            job.Progress = 100;
            progress(job);
        }
        finally
        {
            foreach (var b in pages)
                b.Dispose();
        }
    }

    private static async Task<byte[]> ReadHeadAsync(string path, CancellationToken ct)
    {
        await using var fs = File.OpenRead(path);
        var buf = new byte[8];
        int read = await fs.ReadAsync(buf.AsMemory(0, 8), ct);
        return read == 8 ? buf : buf[..read];
    }

    private static bool IsPdf(string format, byte[] head) =>
        format.Contains("pdf", StringComparison.OrdinalIgnoreCase) ||
        (head.Length >= 4 && head[0] == (byte)'%' && head[1] == (byte)'P' && head[2] == (byte)'D' && head[3] == (byte)'F');

    private static bool IsImage(string format, byte[] head) =>
        format.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ||
        ImageDecoder.LooksLikeJpeg(head) || ImageDecoder.LooksLikePng(head);
}
