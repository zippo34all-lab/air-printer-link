using System.Collections.Generic;
using System.Linq;
using AirPrintLink.Core.AirPrint;
using AirPrintLink.Core.Models;

namespace AirPrintLink.Core.Tests;

public class AirPrintTxtBuilderTests
{
    private static PrinterShare Sample(bool color = true, bool duplex = true) => new()
    {
        Id = "hp",
        Name = "HP LaserJet Pro M404",
        ShareName = "HP — Office",
        Location = "Office",
        Color = color,
        Duplex = duplex,
        ColorCapable = color,
        DuplexCapable = duplex,
        Uuid = "e9b1c2a4-7f30-4d11-9a02-1c4f5e8a6b21",
        Rp = "ipp/print",
    };

    private static string Get(IReadOnlyList<KeyValuePair<string, string>> txt, string key) =>
        txt.First(kv => kv.Key == key).Value;

    [Fact]
    public void Includes_Required_AirPrint_Keys()
    {
        var txt = AirPrintTxtBuilder.Build(Sample());
        var keys = txt.Select(kv => kv.Key).ToHashSet();

        foreach (var required in new[] { "txtvers", "qtotal", "rp", "ty", "pdl", "URF", "UUID", "kind" })
            Assert.Contains(required, keys);

        Assert.Equal("1", Get(txt, "txtvers"));
        Assert.Equal("document", Get(txt, "kind"));
        Assert.Equal("T", Get(txt, "Copies"));
        Assert.Equal("T", Get(txt, "Collate"));
    }

    [Fact]
    public void Urf_Is_Present_And_NonEmpty_And_Pdl_Contains_Urf()
    {
        var txt = AirPrintTxtBuilder.Build(Sample());

        Assert.False(string.IsNullOrWhiteSpace(Get(txt, "URF")));
        Assert.Contains("image/urf", Get(txt, "pdl"));
        Assert.Contains("image/pwg-raster", Get(txt, "pdl"));
    }

    [Fact]
    public void Pdl_Reflects_Settings_And_Keeps_Urf()
    {
        var settings = new AppSettings();
        settings.Formats.Pdf = false;
        settings.Formats.Urf = false;
        settings.Formats.Jpeg = false;
        settings.Formats.Png = true;

        var pdl = Get(AirPrintTxtBuilder.Build(Sample(), settings), "pdl");

        Assert.DoesNotContain("application/pdf", pdl);
        Assert.Contains("image/urf", pdl);
        Assert.Contains("image/pwg-raster", pdl);
        Assert.DoesNotContain("image/jpeg", pdl);
        Assert.Contains("image/png", pdl);
    }

    [Fact]
    public void Ty_Falls_Back_To_Name_When_ShareName_Empty()
    {
        var p = Sample();
        p.ShareName = "";
        var txt = AirPrintTxtBuilder.Build(p);
        Assert.Equal("HP LaserJet Pro M404", Get(txt, "ty"));
    }

    [Theory]
    [InlineData(true, true, "T")]
    [InlineData(false, true, "F")]   // requested off
    [InlineData(true, false, "F")]   // not capable
    public void Color_Reflects_Request_And_Capability(bool requested, bool capable, string expected)
    {
        var p = Sample();
        p.Color = requested;
        p.ColorCapable = capable;
        Assert.Equal(expected, Get(AirPrintTxtBuilder.Build(p), "Color"));
    }

    [Fact]
    public void Adminurl_Added_Only_When_Host_Provided()
    {
        Assert.DoesNotContain(AirPrintTxtBuilder.Build(Sample()), kv => kv.Key == "adminurl");

        var withHost = AirPrintTxtBuilder.Build(Sample(), host: "192.168.1.24", port: 631);
        Assert.Equal("http://192.168.1.24:631/", Get(withHost, "adminurl"));
    }
}
