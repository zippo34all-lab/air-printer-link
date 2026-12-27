using System.Drawing;
using System.Runtime.ExceptionServices;
using System.Threading.Channels;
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
    // GDI+/WinRT raster buffers are native allocations and can be very large at 600 DPI. Serializing
    // the whole render->spool pipeline prevents simultaneous IPP jobs from multiplying that peak.
    private static readonly SemaphoreSlim PipelineGate = new(1, 1);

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
        await PipelineGate.WaitAsync(ct);
        try
        {
            await ProcessCoreAsync(job, documentPath, documentFormat, printer, progress, ct);
        }
        finally
        {
            PipelineGate.Release();
        }
    }

    private async Task ProcessCoreAsync(
        PrintJobInfo job,
        string documentPath,
        string documentFormat,
        PrinterShare printer,
        Action<PrintJobInfo> progress,
        CancellationToken ct)
    {
        var head = await ReadHeadAsync(documentPath, ct);
        var copyPlan = SpoolPrinter.PlanCopies(printer.Name, job.Copies);
        var options = CreateOptions(copyPlan.DriverCopies, job, printer, documentPath);
        if (copyPlan.SoftwarePasses > 1)
        {
            _log?.LogInformation(
                "[spool] replaying the complete document {Copies} times for reliable collated copies",
                copyPlan.SoftwarePasses);
        }

        if (IsPdf(documentFormat, head))
        {
            _log?.LogInformation("[render] PDF -> rasters @ {Dpi} dpi", _settings.Dpi);
            for (var pass = 0; pass < copyPlan.SoftwarePasses; pass++)
            {
                await RenderAndSpoolPdfAsync(
                    job,
                    documentPath,
                    printer,
                    options,
                    progress,
                    pass,
                    copyPlan.SoftwarePasses,
                    ct);
            }
            job.Progress = 100;
            progress(job);
            return;
        }

        if (UrfDecoder.LooksLikeUrf(head) || documentFormat.Contains("urf", StringComparison.OrdinalIgnoreCase))
        {
            _log?.LogInformation("[render] URF (Apple Raster) -> rasters");
            job.Type = "photo";
            await DecodeAndSpoolAsync(
                job,
                printer,
                options,
                () => UrfDecoder.DecodePages(documentPath, ct),
                job.PageRanges,
                copyPlan.SoftwarePasses,
                progress,
                ct);
            return;
        }

        if (PwgRasterDecoder.LooksLikePwgRaster(head) ||
            documentFormat.Contains("pwg-raster", StringComparison.OrdinalIgnoreCase) ||
            documentFormat.Contains("cups-raster", StringComparison.OrdinalIgnoreCase))
        {
            _log?.LogInformation("[render] PWG Raster -> rasters");
            job.Type = "photo";
            await DecodeAndSpoolAsync(
                job,
                printer,
                options,
                () => PwgRasterDecoder.DecodePages(documentPath, ct),
                job.PageRanges,
                copyPlan.SoftwarePasses,
                progress,
                ct);
            return;
        }

        if (IsImage(documentFormat, head))
        {
            _log?.LogInformation("[render] image ({Format}) -> raster", documentFormat);
            job.Type = "photo";
            await DecodeAndSpoolAsync(
                job,
                printer,
                options,
                () => ImageDecoder.DecodePages(documentPath, ct),
                job.PageRanges,
                copyPlan.SoftwarePasses,
                progress,
                ct);
            return;
        }

        throw new NotSupportedException($"Unsupported document format: {documentFormat}");
    }

    private async Task DecodeAndSpoolAsync(
        PrintJobInfo job,
        PrinterShare printer,
        PrintOptions options,
        Func<IEnumerable<Bitmap>> pageSource,
        IReadOnlyList<PrintPageRange> pageRanges,
        int softwarePasses,
        Action<PrintJobInfo> progress,
        CancellationToken ct)
    {
        var expectedPages = 0;
        for (var pass = 0; pass < softwarePasses; pass++)
        {
            ct.ThrowIfCancellationRequested();
            var pages = await Task.Run(
                () => SpoolPrinter.PrintOwnedPages(
                    printer.Name,
                    SelectPages(pageSource(), pageRanges),
                    options,
                    _ => ct.ThrowIfCancellationRequested()),
                ct);
            if (pass == 0)
            {
                expectedPages = pages;
                job.Pages = pages;
            }
            else if (pages != expectedPages)
            {
                throw new InvalidDataException(
                    $"Document page count changed between copy passes ({expectedPages} -> {pages}).");
            }

            job.Progress = (int)((pass + 1) * 100.0 / softwarePasses);
            progress(job);
        }
    }

    private static IEnumerable<Bitmap> SelectPages(
        IEnumerable<Bitmap> pages, IReadOnlyList<PrintPageRange> ranges)
    {
        var pageNumber = 0;
        foreach (var page in pages)
        {
            pageNumber++;
            if (IsSelected(pageNumber, ranges))
                yield return page;
            else
                page.Dispose();
        }
    }

    internal static bool IsSelected(int oneBasedPage, IReadOnlyList<PrintPageRange> ranges) =>
        ranges.Count == 0 || ranges.Any(r => oneBasedPage >= r.First && oneBasedPage <= r.Last);

    internal static int SelectedPageCount(int total, IReadOnlyList<PrintPageRange> ranges) =>
        Enumerable.Range(1, total).Count(page => IsSelected(page, ranges));

    private PrintOptions CreateOptions(
        int driverCopies, PrintJobInfo job, PrinterShare printer, string documentPath)
    {
        var options = new PrintOptions
        {
            Copies = driverCopies,
            Color = printer is { Color: true, ColorCapable: true },
            Duplex = printer is { Duplex: true, DuplexCapable: true },
            Dpi = _settings.Dpi,
            MediaName = job.Media,
            MediaWidth = job.MediaWidth,
            MediaHeight = job.MediaHeight,
            Scaling = job.PrintScaling,
            OrientationRequested = job.OrientationRequested,
            MediaSpecified = job.MediaSpecified,
        };

        // "Microsoft Print to PDF" needs an explicit target file — without one the driver opens an
        // interactive save dialog, which hangs in a service session.
        if (printer.Name.Equals("Microsoft Print to PDF", StringComparison.OrdinalIgnoreCase))
        {
            options.PrintToFile = Path.Combine(Path.GetDirectoryName(documentPath)!, "output.pdf");
            _log?.LogInformation("[spool] Microsoft Print to PDF -> {File}", options.PrintToFile);
        }

        return options;
    }

    private async Task RenderAndSpoolPdfAsync(
        PrintJobInfo job,
        string documentPath,
        PrinterShare printer,
        PrintOptions options,
        Action<PrintJobInfo> progress,
        int pass,
        int passCount,
        CancellationToken ct)
    {
        using var pipelineCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var channel = Channel.CreateBounded<Bitmap>(new BoundedChannelOptions(1)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait,
        });
        using var pageConsumed = new SemaphoreSlim(0, 1);
        var pageCount = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var producer = ProducePdfPagesAsync(
            documentPath,
            job,
            progress,
            channel.Writer,
            pageCount,
            pageConsumed,
            pass,
            passCount,
            pipelineCts.Token);

        Exception? failure = null;
        try
        {
            var total = await pageCount.Task.WaitAsync(pipelineCts.Token);
            job.Pages = total;
            _log?.LogInformation("[spool] {Pages} page(s) -> {Printer}", total, printer.Name);

            await Task.Run(
                () => SpoolPrinter.PrintOwnedPages(
                    printer.Name,
                    total,
                    _ => channel.Reader.ReadAsync(pipelineCts.Token).AsTask().GetAwaiter().GetResult(),
                    options,
                    _ =>
                    {
                        pageConsumed.Release();
                        pipelineCts.Token.ThrowIfCancellationRequested();
                    }),
                pipelineCts.Token);

            await producer;
        }
        catch (Exception ex)
        {
            failure = ex;
            pipelineCts.Cancel();
        }
        finally
        {
            pipelineCts.Cancel();
            try
            {
                await producer;
            }
            catch (Exception ex)
            {
                // A failed producer closes the channel, so the spooler often observes only the
                // wrapper ChannelClosedException. Preserve the actual render failure instead.
                if (failure is null or ChannelClosedException)
                    failure = ex;
            }

            while (channel.Reader.TryRead(out var buffered))
                buffered.Dispose();
        }

        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private async Task ProducePdfPagesAsync(
        string documentPath,
        PrintJobInfo job,
        Action<PrintJobInfo> progress,
        ChannelWriter<Bitmap> writer,
        TaskCompletionSource<int> pageCount,
        SemaphoreSlim pageConsumed,
        int pass,
        int passCount,
        CancellationToken ct)
    {
        try
        {
            await PdfRenderer.RenderAsync(documentPath, _settings.Dpi, async (i, total, bmp) =>
            {
                var selectedTotal = SelectedPageCount(total, job.PageRanges);
                pageCount.TrySetResult(selectedTotal);
                if (!IsSelected(i + 1, job.PageRanges))
                {
                    bmp.Dispose();
                    return;
                }
                var transferred = false;
                try
                {
                    await writer.WriteAsync(bmp, ct);
                    transferred = true;
                    // Do not begin rendering the next page until GDI has drawn and disposed this
                    // one. The handshake keeps the true raster peak to one logical page.
                    await pageConsumed.WaitAsync(ct);
                }
                finally
                {
                    // Once written, the bounded channel/SpoolPrinter owns the bitmap. If writing
                    // was cancelled or failed, it never entered that ownership chain.
                    if (!transferred)
                        bmp.Dispose();
                }

                job.Pages = selectedTotal;
                var passProgress = total > 0 ? (i + 1) * 80.0 / total : 0;
                job.Progress = (int)((pass * 100.0 + passProgress) / passCount);
                progress(job);
            }, ct);

            if (!pageCount.Task.IsCompleted)
                throw new InvalidOperationException("PDF document produced no pages.");

            writer.TryComplete();
        }
        catch (Exception ex)
        {
            pageCount.TrySetException(ex);
            writer.TryComplete(ex);
            throw;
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
