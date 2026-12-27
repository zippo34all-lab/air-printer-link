using System.Collections.Concurrent;
using AirPrintLink.Core.AirPrint;
using AirPrintLink.Core.Jobs;
using AirPrintLink.Core.Models;
using Microsoft.Extensions.Logging;

namespace AirPrintLink.Core.Ipp;

/// <summary>
/// Transport-agnostic IPP request handler. Takes the raw request body and returns the raw response
/// body; the hosting layer (Kestrel) only deals with HTTP. Implements the operation subset AirPrint uses.
/// </summary>
public sealed class IppServer
{
    private readonly AppSettings _settings;
    private readonly PrinterRegistry _printers;
    private readonly JobStore _jobs;
    private readonly ILogger? _log;
    private readonly ConcurrentDictionary<int, string> _jobFormats = new();

    public IppServer(AppSettings settings, PrinterRegistry printers, JobStore jobs, ILogger? log = null)
    {
        _settings = settings;
        _printers = printers;
        _jobs = jobs;
        _log = log;
    }

    public async Task<byte[]> HandleAsync(string path, byte[] body, string host, CancellationToken ct)
    {
        IppRequest req;
        int docOffset;
        try
        {
            req = IppReader.Parse(body, out docOffset);
        }
        catch (Exception ex)
        {
            _log?.LogWarning(ex, "[IPP] malformed request ({Bytes} bytes)", body.Length);
            return IppWriter.Write(new IppResponse { Status = IppStatus.ClientErrorBadRequest });
        }

        var printer = _printers.ResolveByPath(path) ?? DemoData.DemoPrinter();
        _log?.LogInformation("[IPP] {Op} req#{Id} path=/{Path} -> {Printer}", req.Operation, req.RequestId, path.Trim('/'), printer.Name);
        PruneJobFormats();

        try
        {
            return req.Operation switch
            {
                IppOperation.GetPrinterAttributes => GetPrinterAttributes(req, printer, host),
                IppOperation.ValidateJob => ValidateJob(req).ToBytes(),
                IppOperation.IdentifyPrinter => Base(req).ToBytes(),
                IppOperation.PrintJob => await PrintJobAsync(req, body, docOffset, printer, host, ct),
                IppOperation.CreateJob => CreateJob(req, printer, host),
                IppOperation.SendDocument => await SendDocumentAsync(req, body, docOffset, printer, host, ct),
                IppOperation.CloseJob => CloseJob(req, printer, host),
                IppOperation.GetJobAttributes => GetJobAttributes(req, printer, host),
                IppOperation.GetJobs => GetJobs(req),
                IppOperation.CancelJob => CancelJob(req),
                IppOperation.CancelMyJobs => CancelMyJobs(req),
                _ => Base(req, IppStatus.ServerErrorOperationNotSupported).ToBytes(),
            };
        }
        catch (Exception ex)
        {
            _log?.LogError(ex, "[IPP] handler error for {Op}", req.Operation);
            return Base(req, IppStatus.ServerErrorInternalError).ToBytes();
        }
    }

    private byte[] GetPrinterAttributes(IppRequest req, PrinterShare printer, string host)
    {
        var resp = Base(req);
        IppPrinterAttributes.Fill(resp.AddGroup(IppTag.PrinterAttributes), printer, _settings, host);
        return resp.ToBytes();
    }

    private IppResponse ValidateJob(IppRequest req)
    {
        var fmt = req.Find("document-format")?.AsString;
        return DocumentFormatPolicy.IsAccepted(fmt, _settings)
            ? Base(req)
            : Base(req, IppStatus.ClientErrorDocumentFormatNotSupported);
    }

    private async Task<byte[]> PrintJobAsync(IppRequest req, byte[] body, int docOffset, PrinterShare printer, string host, CancellationToken ct)
    {
        var fmt = req.Find("document-format")?.AsString ?? DocumentFormatPolicy.Default(_settings);
        if (!DocumentFormatPolicy.IsAccepted(fmt, _settings))
            return RejectUnsupportedFormat(req, fmt);

        var template = JobTemplateOf(req);
        var job = _jobs.Create(
            printer,
            req.Find("job-name")?.AsString ?? "Document",
            SourceOf(req),
            TypeOf(fmt),
            CopiesOf(req),
            template.Media,
            template.Width,
            template.Height,
            template.Scaling,
            template.Orientation,
            template.MediaSpecified,
            PageRangesOf(req));

        var doc = body.AsMemory(docOffset);
        if (doc.Length > 0)
            await _jobs.AddDocumentAsync(job.Id, doc, ct);

        var resp = Base(req);
        AddJobGroup(resp, job, printer, host);
        // Process asynchronously; iOS polls Get-Job-Attributes for completion. The client closes
        // the HTTP connection right after this response, so the background work must NOT inherit
        // the request's cancellation token — it would abort the render mid-flight.
        _ = _jobs.CloseJobAsync(job.Id, fmt, CancellationToken.None);
        return resp.ToBytes();
    }

    private byte[] CreateJob(IppRequest req, PrinterShare printer, string host)
    {
        var fmt = req.Find("document-format")?.AsString;
        if (!DocumentFormatPolicy.IsAccepted(fmt, _settings))
            return RejectUnsupportedFormat(req, fmt ?? "");

        var effectiveFormat = string.IsNullOrWhiteSpace(fmt) ? DocumentFormatPolicy.Default(_settings) : fmt;
        var template = JobTemplateOf(req);
        var job = _jobs.Create(
            printer,
            req.Find("job-name")?.AsString ?? "Document",
            SourceOf(req),
            TypeOf(effectiveFormat),
            CopiesOf(req),
            template.Media,
            template.Width,
            template.Height,
            template.Scaling,
            template.Orientation,
            template.MediaSpecified,
            PageRangesOf(req));
        _jobFormats[job.Id] = effectiveFormat;
        var resp = Base(req);
        AddJobGroup(resp, job, printer, host);
        return resp.ToBytes();
    }

    private async Task<byte[]> SendDocumentAsync(IppRequest req, byte[] body, int docOffset, PrinterShare printer, string host, CancellationToken ct)
    {
        var jobId = req.Find("job-id")?.AsInt ?? 0;
        var job = _jobs.Get(jobId);
        if (job is null)
            return Base(req, IppStatus.ClientErrorNotFound).ToBytes();

        // RFC 8011 puts copies on Create-Job, but some clients only include it with the document.
        // Honor a copy count sent on Send-Document when Create-Job left it at the default of 1.
        var sendCopies = CopiesOf(req);
        if (sendCopies > 1 && job.Copies <= 1)
        {
            job.Copies = sendCopies;
            _log?.LogInformation("[IPP] job #{Id} copies set from Send-Document: {Copies}", jobId, sendCopies);
        }

        var fmt = req.Find("document-format")?.AsString ?? DocumentFormatPolicy.Default(_settings);
        if (!DocumentFormatPolicy.IsAccepted(fmt, _settings))
        {
            _jobs.Fail(jobId, FormatError(fmt));
            _jobFormats.TryRemove(jobId, out _);
            return RejectUnsupportedFormat(req, fmt);
        }
        _jobFormats[jobId] = fmt;

        var doc = body.AsMemory(docOffset);
        if (doc.Length > 0)
            await _jobs.AddDocumentAsync(jobId, doc, ct);

        var last = req.Find("last-document")?.First as bool? ?? true;
        var resp = Base(req);
        AddJobGroup(resp, job, printer, host);
        if (last)
        {
            _jobFormats.TryRemove(jobId, out _);
            _ = _jobs.CloseJobAsync(jobId, fmt, CancellationToken.None); // outlives the HTTP request
        }
        return resp.ToBytes();
    }

    private byte[] CloseJob(IppRequest req, PrinterShare printer, string host)
    {
        var jobId = req.Find("job-id")?.AsInt ?? 0;
        var job = _jobs.Get(jobId);
        if (job is null)
            return Base(req, IppStatus.ClientErrorNotFound).ToBytes();

        var fmt = _jobFormats.TryGetValue(jobId, out var storedFormat)
            ? storedFormat
            : req.Find("document-format")?.AsString ?? DocumentFormatPolicy.Default(_settings);
        _jobFormats.TryRemove(jobId, out _);
        if (!DocumentFormatPolicy.IsAccepted(fmt, _settings))
        {
            _jobs.Fail(jobId, FormatError(fmt));
            return RejectUnsupportedFormat(req, fmt);
        }

        var resp = Base(req);
        AddJobGroup(resp, job, printer, host);
        _ = _jobs.CloseJobAsync(jobId, fmt, CancellationToken.None);
        return resp.ToBytes();
    }

    private byte[] GetJobAttributes(IppRequest req, PrinterShare printer, string host)
    {
        var jobId = req.Find("job-id")?.AsInt ?? 0;
        var job = _jobs.Get(jobId);
        if (job is null)
            return Base(req, IppStatus.ClientErrorNotFound).ToBytes();

        var resp = Base(req);
        AddJobGroup(resp, job, printer, host);
        return resp.ToBytes();
    }

    private byte[] GetJobs(IppRequest req)
    {
        // AirPrint tolerates an empty job list here; we keep history in the UI instead.
        return Base(req).ToBytes();
    }

    private byte[] CancelJob(IppRequest req)
    {
        var jobId = req.Find("job-id")?.AsInt ?? 0;
        _jobFormats.TryRemove(jobId, out _);
        _jobs.Cancel(jobId);
        return Base(req).ToBytes();
    }

    private byte[] CancelMyJobs(IppRequest req)
    {
        foreach (var job in _jobs.List())
        {
            _jobFormats.TryRemove(job.Id, out _);
            _jobs.Cancel(job.Id);
        }
        return Base(req).ToBytes();
    }

    private void PruneJobFormats()
    {
        foreach (var (jobId, _) in _jobFormats)
        {
            var job = _jobs.Get(jobId);
            if (job is null || job.State is JobState.Done or JobState.Failed)
                _jobFormats.TryRemove(jobId, out _);
        }
    }

    private void AddJobGroup(IppResponse resp, PrintJobInfo job, PrinterShare printer, string host)
    {
        var g = resp.AddGroup(IppTag.JobAttributes);
        g.Add(IppTag.Uri, "job-uri", $"{IppPrinterAttributes.PrinterUri(printer, host, _settings.Port)}/{job.Id}");
        g.Add(IppTag.Integer, "job-id", job.Id);
        g.Add(IppTag.Enum, "job-state", (int)MapState(job.State));
        g.Add(IppTag.Keyword, "job-state-reasons", job.State == JobState.Failed ? "job-aborted-by-system" : "none");
        g.Add(IppTag.NameWithoutLanguage, "job-name", job.Name);
        g.Add(IppTag.Integer, "copies", job.Copies);
        g.Add(
            IppTag.Integer,
            "job-impressions-completed",
            job.State == JobState.Done
                ? (int)Math.Min((long)Math.Max(job.Pages, 1) * job.Copies, int.MaxValue)
                : 0);
    }

    private static IppJobState MapState(JobState s) => s switch
    {
        JobState.Pending => IppJobState.Pending,
        JobState.Processing => IppJobState.Processing,
        JobState.Done => IppJobState.Completed,
        JobState.Failed => IppJobState.Aborted,
        _ => IppJobState.Pending,
    };

    private static string TypeOf(string format) =>
        DocumentFormatPolicy.Normalize(format).StartsWith("image/", StringComparison.OrdinalIgnoreCase) ? "photo" : "pdf";

    private static string SourceOf(IppRequest req) =>
        req.Find("requesting-user-name")?.AsString ?? "";

    private static int CopiesOf(IppRequest req) =>
        Math.Clamp(req.Find("copies")?.AsInt ?? 1, 1, 99);

    private readonly record struct JobTemplate(
        string Media, int Width, int Height, string Scaling, int Orientation, bool MediaSpecified);

    private static JobTemplate JobTemplateOf(IppRequest req)
    {
        var media = req.Find("media")?.AsString;
        var mediaSpecified = !string.IsNullOrWhiteSpace(media) || req.Find("media-col") is not null;
        var width = 0;
        var height = 0;
        if (req.Find("media-col")?.First is IppCollection mediaCol)
        {
            media ??= mediaCol.Get("media-size-name")?.AsString;
            if (mediaCol.Get("media-size")?.First is IppCollection size)
            {
                width = size.Get("x-dimension")?.AsInt ?? 0;
                height = size.Get("y-dimension")?.AsInt ?? 0;
            }
        }

        if (width <= 0 || height <= 0)
        {
            (width, height) = media?.ToLowerInvariant() switch
            {
                "na_letter_8.5x11in" => (21590, 27940),
                "na_legal_8.5x14in" => (21590, 35560),
                _ => (21000, 29700),
            };
        }

        media ??= DimensionsMatch(width, height, 21590, 35560)
            ? "na_legal_8.5x14in"
            : DimensionsMatch(width, height, 21590, 27940)
                ? "na_letter_8.5x11in"
                : "iso_a4_210x297mm";
        var scaling = req.Find("print-scaling")?.AsString?.ToLowerInvariant();
        if (scaling is not ("auto" or "auto-fit" or "fill" or "fit" or "none"))
            scaling = "none";
        var orientation = req.Find("orientation-requested")?.AsInt ?? 3;
        if (orientation is < 3 or > 6) orientation = 3;
        return new JobTemplate(media, width, height, scaling, orientation, mediaSpecified);
    }

    private static IReadOnlyList<PrintPageRange> PageRangesOf(IppRequest req) =>
        req.Groups.SelectMany(g => g.Attributes)
            .Where(a => a.Name.Equals("page-ranges", StringComparison.OrdinalIgnoreCase))
            .SelectMany(a => a.Values)
            .OfType<IppRange>()
            .Select(r => new PrintPageRange(Math.Max(1, r.Lower), Math.Max(Math.Max(1, r.Lower), r.Upper)))
            .ToList();

    private static bool DimensionsMatch(int w, int h, int expectedW, int expectedH) =>
        (Math.Abs(w - expectedW) <= 10 && Math.Abs(h - expectedH) <= 10) ||
        (Math.Abs(w - expectedH) <= 10 && Math.Abs(h - expectedW) <= 10);

    private byte[] RejectUnsupportedFormat(IppRequest req, string format)
    {
        _log?.LogWarning("[IPP] rejected unsupported document format: {Format}", format);
        return Base(req, IppStatus.ClientErrorDocumentFormatNotSupported).ToBytes();
    }

    private static string FormatError(string format) =>
        $"Unsupported or disabled document format: {DocumentFormatPolicy.Normalize(format)}";

    /// <summary>Builds a response pre-populated with the mandatory operation attributes.</summary>
    private static IppResponse Base(IppRequest req, IppStatus status = IppStatus.SuccessfulOk)
    {
        var resp = new IppResponse(req, status);
        var op = resp.AddGroup(IppTag.OperationAttributes);
        op.Add(IppTag.Charset, "attributes-charset", "utf-8");
        op.Add(IppTag.NaturalLanguage, "attributes-natural-language", "en");
        return resp;
    }
}

internal static class IppResponseExtensions
{
    public static byte[] ToBytes(this IppResponse resp) => IppWriter.Write(resp);
}
