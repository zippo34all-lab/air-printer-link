using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AirPrintLink.Core;
using AirPrintLink.Core.Ipp;
using AirPrintLink.Core.Jobs;
using AirPrintLink.Core.Models;

namespace AirPrintLink.Core.Tests;

public class IppServerTests
{
    private static byte[] BuildRequest(
        IppOperation op,
        (IppTag tag, string name, object val)[] opAttrs,
        byte[]? doc = null,
        int requestId = 1,
        (IppTag tag, string name, object val)[]? jobAttrs = null)
    {
        using var ms = new MemoryStream();
        void U16(int v) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)v); ms.Write(b); }
        void I32(int v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, v); ms.Write(b); }
        void WriteGroup(IppTag delimiter, (IppTag tag, string name, object val)[] attrs)
        {
            ms.WriteByte((byte)delimiter);
            foreach (var (tag, name, val) in attrs)
            {
                ms.WriteByte((byte)tag);
                var n = Encoding.UTF8.GetBytes(name); U16(n.Length); ms.Write(n);
                if (val is int i && tag is IppTag.Integer or IppTag.Enum)
                {
                    U16(4);
                    I32(i);
                }
                else if (val is IppRange range && tag == IppTag.RangeOfInteger)
                {
                    U16(8);
                    I32(range.Lower);
                    I32(range.Upper);
                }
                else if (val is bool b && tag == IppTag.Boolean)
                {
                    U16(1);
                    ms.WriteByte(b ? (byte)1 : (byte)0);
                }
                else
                {
                    var v = Encoding.UTF8.GetBytes(val.ToString() ?? "");
                    U16(v.Length);
                    ms.Write(v);
                }
            }
        }

        ms.WriteByte(2); ms.WriteByte(0);
        Span<byte> o = stackalloc byte[2]; BinaryPrimitives.WriteInt16BigEndian(o, (short)op); ms.Write(o);
        Span<byte> r = stackalloc byte[4]; BinaryPrimitives.WriteInt32BigEndian(r, requestId); ms.Write(r);

        WriteGroup(IppTag.OperationAttributes, opAttrs);
        if (jobAttrs is { Length: > 0 })
            WriteGroup(IppTag.JobAttributes, jobAttrs);
        ms.WriteByte((byte)IppTag.EndOfAttributes);
        if (doc is not null) ms.Write(doc);
        return ms.ToArray();
    }

    private static (IppServer server, JobStore jobs) NewServer(
        AppSettings? settings = null,
        IPrintProcessor? processor = null)
    {
        settings ??= new AppSettings { Port = 6310 };
        settings.Port = 6310;
        var registry = new PrinterRegistry(new[] { DemoData.DemoPrinter() });
        var jobs = new JobStore(processor ?? new NullPrintProcessor(),
            Path.Combine(Path.GetTempPath(), "aplink_jobs_" + Guid.NewGuid().ToString("N")));
        return (new IppServer(settings, registry, jobs), jobs);
    }

    private static readonly (IppTag, string, object)[] BaseOpAttrs =
    {
        (IppTag.Charset, "attributes-charset", "utf-8"),
        (IppTag.NaturalLanguage, "attributes-natural-language", "en"),
        (IppTag.Uri, "printer-uri", "ipp://host:6310/ipp/print"),
    };

    [Fact]
    public async Task GetPrinterAttributes_Returns_Ok_With_Capabilities()
    {
        var (server, _) = NewServer();
        var req = BuildRequest(IppOperation.GetPrinterAttributes, BaseOpAttrs);

        var resp = IppReader.Parse(await server.HandleAsync("ipp/print", req, "host", default), out _);

        Assert.Equal(0, (int)resp.Operation); // status field; 0 == successful-ok
        var formats = resp.Find("document-format-supported")!.AsStrings.ToList();
        Assert.Contains("application/pdf", formats);
        Assert.Contains("image/urf", formats);
        Assert.Contains("image/pwg-raster", formats);
        Assert.Contains("image/jpeg", formats);
        Assert.Equal(true, resp.Find("printer-is-accepting-jobs")!.First);
        Assert.False(string.IsNullOrEmpty(resp.Find("printer-uuid")!.AsString));
        Assert.NotNull(resp.Find("urf-supported"));
        Assert.NotNull(resp.Find("pwg-raster-document-type-supported"));
        Assert.Equal("none", resp.Find("print-scaling-default")!.AsString);
        Assert.Equal(0, resp.Find("media-top-margin-supported")!.AsInt);
        Assert.Equal(0, resp.Find("media-bottom-margin-supported")!.AsInt);
    }

    [Fact]
    public async Task GetPrinterAttributes_Advertises_Collated_And_Uncollated_Copy_Handling()
    {
        // CUPS clients (macOS AirPrint, Linux) reset "copies" to 1 and omit it from the job when
        // multiple-document-handling-supported does not list the collated/uncollated value they use.
        var (server, _) = NewServer();
        var req = BuildRequest(IppOperation.GetPrinterAttributes, BaseOpAttrs);

        var resp = IppReader.Parse(await server.HandleAsync("ipp/print", req, "host", default), out _);

        var supported = resp.Find("multiple-document-handling-supported")!.AsStrings.ToList();
        Assert.Contains("separate-documents-collated-copies", supported);
        Assert.Contains("separate-documents-uncollated-copies", supported);
        Assert.Equal(
            "separate-documents-collated-copies",
            resp.Find("multiple-document-handling-default")!.AsString);
        Assert.Contains("copies", resp.Find("job-creation-attributes-supported")!.AsStrings);
        Assert.Equal(new IppRange(1, 99), Assert.IsType<IppRange>(resp.Find("copies-supported")!.First));
        Assert.Equal(1, resp.Find("copies-default")!.AsInt);
    }

    [Fact]
    public async Task GetPrinterAttributes_Reflects_Format_Settings_Keeping_Urf()
    {
        var settings = new AppSettings { Port = 6310 };
        settings.Formats.Pdf = false;
        settings.Formats.Urf = false;
        settings.Formats.Jpeg = false;
        settings.Formats.Png = true;
        var (server, _) = NewServer(settings);
        var req = BuildRequest(IppOperation.GetPrinterAttributes, BaseOpAttrs);

        var resp = IppReader.Parse(await server.HandleAsync("ipp/print", req, "host", default), out _);
        var formats = resp.Find("document-format-supported")!.AsStrings.ToList();

        Assert.Equal((int)IppStatus.SuccessfulOk, (int)resp.Operation);
        Assert.DoesNotContain("application/pdf", formats);
        Assert.Contains("image/urf", formats);
        Assert.Contains("image/pwg-raster", formats);
        Assert.DoesNotContain("image/jpeg", formats);
        Assert.Contains("image/png", formats);
        Assert.Equal("image/urf", resp.Find("document-format-default")!.AsString);
    }

    [Fact]
    public async Task PrintJob_Creates_Job_Saves_Document_And_Completes()
    {
        var (server, jobs) = NewServer();
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.4\nfake pdf body");
        var req = BuildRequest(IppOperation.PrintJob, BaseOpAttrs
            .Append((IppTag.MimeMediaType, "document-format", "application/pdf"))
            .Append((IppTag.NameWithoutLanguage, "job-name", "Contract.pdf"))
            .ToArray(), pdf);

        var resp = IppReader.Parse(await server.HandleAsync("ipp/print", req, "host", default), out _);

        Assert.Equal(0, (int)resp.Operation);
        var jobId = resp.Find("job-id")!.AsInt!.Value;
        Assert.True(jobId > 0);

        await Task.Delay(50); // allow the fire-and-forget processing to settle
        var job = jobs.Get(jobId)!;
        Assert.Equal(JobState.Done, job.State);
        Assert.Equal("Contract.pdf", job.Name);
        Assert.Equal("pdf", job.Type);
    }

    [Fact]
    public async Task PrintJob_Preserves_Copies_Through_Processor()
    {
        var processor = new CapturingPrintProcessor();
        var (server, jobs) = NewServer(processor: processor);
        var request = BuildRequest(
            IppOperation.PrintJob,
            BaseOpAttrs
                .Append((IppTag.MimeMediaType, "document-format", "application/pdf"))
                .Append((IppTag.NameWithoutLanguage, "job-name", "Four copies.pdf"))
                .ToArray(),
            Encoding.ASCII.GetBytes("%PDF-1.4\nfake pdf body"),
            jobAttrs:
            [
                (IppTag.Integer, "copies", 4),
            ]);

        var response = IppReader.Parse(
            await server.HandleAsync("ipp/print", request, "host", default),
            out _);

        Assert.Equal((int)IppStatus.SuccessfulOk, (int)response.Operation);
        Assert.Equal(4, response.Find("copies")!.AsInt);
        var jobId = response.Find("job-id")!.AsInt!.Value;
        Assert.Equal(4, jobs.Get(jobId)!.Copies);
        Assert.Equal(4, await processor.Copies.WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task Mac_A4_Job_Preserves_Media_Actual_Size_And_Landscape()
    {
        var processor = new CapturingPrintProcessor();
        var (server, jobs) = NewServer(processor: processor);
        var request = BuildRequest(
            IppOperation.PrintJob,
            BaseOpAttrs
                .Append((IppTag.MimeMediaType, "document-format", "application/pdf"))
                .ToArray(),
            Encoding.ASCII.GetBytes("%PDF-1.4\nfake pdf body"),
            jobAttrs:
            [
                (IppTag.Keyword, "media", "iso_a4_210x297mm"),
                (IppTag.Keyword, "print-scaling", "none"),
                (IppTag.Enum, "orientation-requested", 4),
            ]);

        var response = IppReader.Parse(
            await server.HandleAsync("ipp/print", request, "host", default), out _);
        var jobId = response.Find("job-id")!.AsInt!.Value;
        await processor.Copies.WaitAsync(TimeSpan.FromSeconds(2));
        var job = jobs.Get(jobId)!;

        Assert.Equal("iso_a4_210x297mm", job.Media);
        Assert.Equal(21000, job.MediaWidth);
        Assert.Equal(29700, job.MediaHeight);
        Assert.Equal("none", job.PrintScaling);
        Assert.Equal(4, job.OrientationRequested);
    }

    [Fact]
    public async Task PrintJob_Preserves_Disjoint_Page_Ranges()
    {
        var processor = new CapturingPrintProcessor();
        var (server, jobs) = NewServer(processor: processor);
        var request = BuildRequest(
            IppOperation.PrintJob,
            BaseOpAttrs.Append((IppTag.MimeMediaType, "document-format", "application/pdf")).ToArray(),
            Encoding.ASCII.GetBytes("%PDF-1.4\nfake pdf body"),
            jobAttrs:
            [
                (IppTag.RangeOfInteger, "page-ranges", new IppRange(1, 1)),
                (IppTag.RangeOfInteger, "page-ranges", new IppRange(3, 3)),
                (IppTag.RangeOfInteger, "page-ranges", new IppRange(7, 7)),
                (IppTag.RangeOfInteger, "page-ranges", new IppRange(10, 10)),
            ]);

        var response = IppReader.Parse(await server.HandleAsync("ipp/print", request, "host", default), out _);
        await processor.Copies.WaitAsync(TimeSpan.FromSeconds(2));
        var ranges = jobs.Get(response.Find("job-id")!.AsInt!.Value)!.PageRanges;

        Assert.Equal(new[] { 1, 3, 7, 10 }, ranges.Select(r => r.First));
    }

    [Fact]
    public async Task PrintJob_Disabled_Format_Returns_NotSupported_And_DoesNotCreateJob()
    {
        var settings = new AppSettings { Port = 6310 };
        settings.Formats.Pdf = false;
        var (server, jobs) = NewServer(settings);
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.4\nfake pdf body");
        var req = BuildRequest(IppOperation.PrintJob, BaseOpAttrs
            .Append((IppTag.MimeMediaType, "document-format", "application/pdf"))
            .Append((IppTag.NameWithoutLanguage, "job-name", "Blocked.pdf"))
            .ToArray(), pdf);

        var resp = IppReader.Parse(await server.HandleAsync("ipp/print", req, "host", default), out _);

        Assert.Equal((int)IppStatus.ClientErrorDocumentFormatNotSupported, (int)resp.Operation);
        Assert.Empty(jobs.List());
    }

    [Fact]
    public async Task SendDocument_Disabled_Format_Fails_ExistingJob()
    {
        var settings = new AppSettings { Port = 6310 };
        settings.Formats.Pdf = false;
        var (server, jobs) = NewServer(settings);
        var createReq = BuildRequest(IppOperation.CreateJob, BaseOpAttrs
            .Append((IppTag.NameWithoutLanguage, "job-name", "Held.pdf"))
            .ToArray());
        var createResp = IppReader.Parse(await server.HandleAsync("ipp/print", createReq, "host", default), out _);
        var jobId = createResp.Find("job-id")!.AsInt!.Value;

        var sendReq = BuildRequest(IppOperation.SendDocument, BaseOpAttrs
            .Append((IppTag.Integer, "job-id", jobId))
            .Append((IppTag.MimeMediaType, "document-format", "application/pdf"))
            .ToArray(), Encoding.ASCII.GetBytes("%PDF-1.4\nfake pdf body"));
        var sendResp = IppReader.Parse(await server.HandleAsync("ipp/print", sendReq, "host", default), out _);

        Assert.Equal((int)IppStatus.ClientErrorDocumentFormatNotSupported, (int)sendResp.Operation);
        var job = jobs.Get(jobId)!;
        Assert.Equal(JobState.Failed, job.State);
        Assert.Contains("application/pdf", job.Error ?? "");
    }

    [Fact]
    public async Task Create_SendDocument_Then_CloseJob_Completes_Job()
    {
        var (server, jobs) = NewServer();
        var createReq = BuildRequest(IppOperation.CreateJob, BaseOpAttrs
            .Append((IppTag.MimeMediaType, "document-format", "image/pwg-raster"))
            .Append((IppTag.NameWithoutLanguage, "job-name", "Android raster"))
            .ToArray());
        var createResp = IppReader.Parse(await server.HandleAsync("ipp/print", createReq, "host", default), out _);
        var jobId = createResp.Find("job-id")!.AsInt!.Value;

        var sendReq = BuildRequest(IppOperation.SendDocument, BaseOpAttrs
            .Append((IppTag.Integer, "job-id", jobId))
            .Append((IppTag.MimeMediaType, "document-format", "image/pwg-raster"))
            .Append((IppTag.Boolean, "last-document", false))
            .ToArray(), Encoding.ASCII.GetBytes("RaS2 placeholder"));
        var sendResp = IppReader.Parse(await server.HandleAsync("ipp/print", sendReq, "host", default), out _);

        Assert.Equal((int)IppStatus.SuccessfulOk, (int)sendResp.Operation);
        Assert.Equal(JobState.Pending, jobs.Get(jobId)!.State);

        var closeReq = BuildRequest(IppOperation.CloseJob, BaseOpAttrs
            .Append((IppTag.Integer, "job-id", jobId))
            .ToArray());
        var closeResp = IppReader.Parse(await server.HandleAsync("ipp/print", closeReq, "host", default), out _);

        Assert.Equal((int)IppStatus.SuccessfulOk, (int)closeResp.Operation);
        await Task.Delay(50);
        var job = jobs.Get(jobId)!;
        Assert.Equal(JobState.Done, job.State);
        Assert.Equal("photo", job.Type);
    }

    [Fact]
    public async Task CreateJob_SendDocument_Preserves_Copies_Through_Processor()
    {
        var processor = new CapturingPrintProcessor();
        var (server, jobs) = NewServer(processor: processor);
        var createRequest = BuildRequest(
            IppOperation.CreateJob,
            BaseOpAttrs
                .Append((IppTag.MimeMediaType, "document-format", "application/pdf"))
                .Append((IppTag.NameWithoutLanguage, "job-name", "Three copies.pdf"))
                .ToArray(),
            jobAttrs:
            [
                (IppTag.Integer, "copies", 3),
            ]);
        var createResponse = IppReader.Parse(
            await server.HandleAsync("ipp/print", createRequest, "host", default),
            out _);
        var jobId = createResponse.Find("job-id")!.AsInt!.Value;

        var sendRequest = BuildRequest(
            IppOperation.SendDocument,
            BaseOpAttrs
                .Append((IppTag.Integer, "job-id", jobId))
                .Append((IppTag.MimeMediaType, "document-format", "application/pdf"))
                .ToArray(),
            Encoding.ASCII.GetBytes("%PDF-1.4\nfake pdf body"));
        var sendResponse = IppReader.Parse(
            await server.HandleAsync("ipp/print", sendRequest, "host", default),
            out _);

        Assert.Equal((int)IppStatus.SuccessfulOk, (int)sendResponse.Operation);
        Assert.Equal(3, sendResponse.Find("copies")!.AsInt);
        Assert.Equal(3, jobs.Get(jobId)!.Copies);
        Assert.Equal(3, await processor.Copies.WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task SendDocument_Copies_Are_Applied_When_CreateJob_Omits_Copies()
    {
        var processor = new CapturingPrintProcessor();
        var (server, jobs) = NewServer(processor: processor);
        var createRequest = BuildRequest(
            IppOperation.CreateJob,
            BaseOpAttrs
                .Append((IppTag.MimeMediaType, "document-format", "application/pdf"))
                .Append((IppTag.NameWithoutLanguage, "job-name", "Three copies.pdf"))
                .ToArray());
        var createResponse = IppReader.Parse(
            await server.HandleAsync("ipp/print", createRequest, "host", default),
            out _);
        var jobId = createResponse.Find("job-id")!.AsInt!.Value;
        Assert.Equal(1, createResponse.Find("copies")!.AsInt);

        var sendRequest = BuildRequest(
            IppOperation.SendDocument,
            BaseOpAttrs
                .Append((IppTag.Integer, "job-id", jobId))
                .Append((IppTag.MimeMediaType, "document-format", "application/pdf"))
                .ToArray(),
            Encoding.ASCII.GetBytes("%PDF-1.4\nfake pdf body"),
            jobAttrs:
            [
                (IppTag.Integer, "copies", 3),
            ]);
        var sendResponse = IppReader.Parse(
            await server.HandleAsync("ipp/print", sendRequest, "host", default),
            out _);

        Assert.Equal((int)IppStatus.SuccessfulOk, (int)sendResponse.Operation);
        Assert.Equal(3, sendResponse.Find("copies")!.AsInt);
        Assert.Equal(3, jobs.Get(jobId)!.Copies);
        Assert.Equal(3, await processor.Copies.WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task Unsupported_Operation_Returns_NotSupported_Status()
    {
        var (server, _) = NewServer();
        // 0x0099 is not a supported operation id.
        var req = BuildRequest((IppOperation)0x0099, BaseOpAttrs);

        var resp = IppReader.Parse(await server.HandleAsync("ipp/print", req, "host", default), out _);
        Assert.Equal((int)IppStatus.ServerErrorOperationNotSupported, (int)resp.Operation);
    }

    private sealed class CapturingPrintProcessor : IPrintProcessor
    {
        private readonly TaskCompletionSource<int> _copies =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<int> Copies => _copies.Task;

        public Task ProcessAsync(
            PrintJobInfo job,
            string documentPath,
            string documentFormat,
            PrinterShare printer,
            Action<PrintJobInfo> progress,
            CancellationToken ct)
        {
            _copies.TrySetResult(job.Copies);
            return Task.CompletedTask;
        }
    }
}
