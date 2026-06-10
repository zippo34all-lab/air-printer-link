using System.Buffers.Binary;
using System.Linq;
using System.Text;
using AirPrintLink.Core.Ipp;

namespace AirPrintLink.Core.Tests;

public class IppCodecTests
{
    [Fact]
    public void Write_Then_Read_RoundTrips_All_Value_Types()
    {
        var resp = new IppResponse { RequestId = 42, Status = IppStatus.SuccessfulOk };
        var op = resp.AddGroup(IppTag.OperationAttributes);
        op.Add(IppTag.Charset, "attributes-charset", "utf-8");
        op.Add(IppTag.NaturalLanguage, "attributes-natural-language", "en");

        var pr = resp.AddGroup(IppTag.PrinterAttributes);
        pr.Add(IppTag.Enum, "printer-state", 3);
        pr.Add(IppTag.Boolean, "printer-is-accepting-jobs", true);
        pr.Add(IppTag.Integer, "queued-job-count", 7);
        pr.Add(IppTag.Resolution, "printer-resolution-default", IppResolution.Dpi(300));
        pr.Add(IppTag.MimeMediaType, "document-format-supported", "application/pdf", "image/urf", "image/jpeg");

        var bytes = IppWriter.Write(resp);
        var parsed = IppReader.Parse(bytes, out var docOffset);

        Assert.Equal(42, parsed.RequestId);
        Assert.Equal(docOffset, bytes.Length); // no document payload

        Assert.Equal(3, parsed.Find("printer-state")!.AsInt);
        Assert.Equal(true, parsed.Find("printer-is-accepting-jobs")!.First);
        Assert.Equal(7, parsed.Find("queued-job-count")!.AsInt);
        Assert.Equal(IppResolution.Dpi(300), (IppResolution)parsed.Find("printer-resolution-default")!.First!);

        var formats = parsed.Find("document-format-supported")!.AsStrings.ToList();
        Assert.Equal(new[] { "application/pdf", "image/urf", "image/jpeg" }, formats);
    }

    [Fact]
    public void Parses_A_Handcrafted_GetPrinterAttributes_Request_With_Document_Boundary()
    {
        // Build: version 2.0, op Get-Printer-Attributes, request-id 7,
        // operation-attributes { charset, natural-language, printer-uri }, end, then "DOC".
        using var ms = new MemoryStream();
        void U16(int v) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)v); ms.Write(b); }
        void Str(IppTag tag, string name, string val)
        {
            ms.WriteByte((byte)tag);
            var n = Encoding.UTF8.GetBytes(name); U16(n.Length); ms.Write(n);
            var v = Encoding.UTF8.GetBytes(val); U16(v.Length); ms.Write(v);
        }

        ms.WriteByte(2); ms.WriteByte(0);                                   // version 2.0
        Span<byte> opc = stackalloc byte[2];
        BinaryPrimitives.WriteInt16BigEndian(opc, (short)IppOperation.GetPrinterAttributes); ms.Write(opc);
        Span<byte> rid = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(rid, 7); ms.Write(rid);

        ms.WriteByte((byte)IppTag.OperationAttributes);
        Str(IppTag.Charset, "attributes-charset", "utf-8");
        Str(IppTag.NaturalLanguage, "attributes-natural-language", "en");
        Str(IppTag.Uri, "printer-uri", "ipp://host:631/ipp/print");
        ms.WriteByte((byte)IppTag.EndOfAttributes);
        var docBytes = Encoding.ASCII.GetBytes("DOC");
        ms.Write(docBytes);

        var all = ms.ToArray();
        var req = IppReader.Parse(all, out var docOffset);

        Assert.Equal(IppOperation.GetPrinterAttributes, req.Operation);
        Assert.Equal(7, req.RequestId);
        Assert.Equal("utf-8", req.Find("attributes-charset")!.AsString);
        Assert.Equal("ipp://host:631/ipp/print", req.Find("printer-uri")!.AsString);
        Assert.Equal("DOC", Encoding.ASCII.GetString(all, docOffset, all.Length - docOffset));
    }
}
