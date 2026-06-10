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
    private static byte[] BuildRequest(IppOperation op, (IppTag tag, string name, string val)[] opAttrs, byte[]? doc = null, int requestId = 1)
    {
        using var ms = new MemoryStream();
        void U16(int v) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)v); ms.Write(b); }

        ms.WriteByte(2); ms.WriteByte(0);
        Span<byte> o = stackalloc byte[2]; BinaryPrimitives.WriteInt16BigEndian(o, (short)op); ms.Write(o);
        Span<byte> r = stackalloc byte[4]; BinaryPrimitives.WriteInt32BigEndian(r, requestId); ms.Write(r);

        ms.WriteByte((byte)IppTag.OperationAttributes);
        foreach (var (tag, name, val) in opAttrs)
        {
            ms.WriteByte((byte)tag);
            var n = Encoding.UTF8.GetBytes(name); U16(n.Length); ms.Write(n);
            var v = Encoding.UTF8.GetBytes(val); U16(v.Length); ms.Write(v);
        }
        ms.WriteByte((byte)IppTag.EndOfAttributes);
        if (doc is not null) ms.Write(doc);
        return ms.ToArray();
    }

    private static (IppServer server, JobStore jobs) NewServer()
    {
        var settings = new AppSettings { Port = 6310 };
        var registry = new PrinterRegistry(new[] { DemoData.DemoPrinter() });
        var jobs = new JobStore(new NullPrintProcessor(),
            Path.Combine(Path.GetTempPath(), "aplink_jobs_" + Guid.NewGuid().ToString("N")));
        return (new IppServer(settings, registry, jobs), jobs);
    }

    private static readonly (IppTag, string, string)[] BaseOpAttrs =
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
        Assert.Equal(true, resp.Find("printer-is-accepting-jobs")!.First);
        Assert.False(string.IsNullOrEmpty(resp.Find("printer-uuid")!.AsString));
        Assert.NotNull(resp.Find("urf-supported"));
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
    public async Task Unsupported_Operation_Returns_NotSupported_Status()
    {
        var (server, _) = NewServer();
        // 0x0099 is not a supported operation id.
        var req = BuildRequest((IppOperation)0x0099, BaseOpAttrs);

        var resp = IppReader.Parse(await server.HandleAsync("ipp/print", req, "host", default), out _);
        Assert.Equal((int)IppStatus.ServerErrorOperationNotSupported, (int)resp.Operation);
    }
}
