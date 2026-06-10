using System.Linq;
using AirPrintLink.Core.Ipp;

namespace AirPrintLink.Core.Tests;

public class IppCollectionTests
{
    [Fact]
    public void Collection_Attributes_RoundTrip_Through_Writer_And_Reader()
    {
        var resp = new IppResponse { RequestId = 5 };
        var op = resp.AddGroup(IppTag.OperationAttributes);
        op.Add(IppTag.Charset, "attributes-charset", "utf-8");
        op.Add(IppTag.NaturalLanguage, "attributes-natural-language", "en");

        var pr = resp.AddGroup(IppTag.PrinterAttributes);

        var a4 = new IppCollection()
            .Add(IppTag.Integer, "x-dimension", 21000)
            .Add(IppTag.Integer, "y-dimension", 29700);
        var letter = new IppCollection()
            .Add(IppTag.Integer, "x-dimension", 21590)
            .Add(IppTag.Integer, "y-dimension", 27940);
        pr.Add(new IppAttribute(IppTag.BegCollection, "media-size-supported", a4, letter));

        var mediaCol = new IppCollection()
            .Add(IppTag.BegCollection, "media-size", a4)
            .Add(IppTag.Integer, "media-top-margin", 500);
        pr.Add(new IppAttribute(IppTag.BegCollection, "media-col-default", mediaCol));

        // A plain attribute after the collections must still parse correctly.
        pr.Add(IppTag.Keyword, "media-default", "iso_a4_210x297mm");

        var bytes = IppWriter.Write(resp);
        var parsed = IppReader.Parse(bytes, out var docOffset);

        Assert.Equal(bytes.Length, docOffset);

        var sizes = parsed.Find("media-size-supported")!;
        Assert.Equal(2, sizes.Values.Count);
        var c0 = Assert.IsType<IppCollection>(sizes.Values[0]);
        var c1 = Assert.IsType<IppCollection>(sizes.Values[1]);
        Assert.Equal(21000, c0.Get("x-dimension")!.AsInt);
        Assert.Equal(29700, c0.Get("y-dimension")!.AsInt);
        Assert.Equal(21590, c1.Get("x-dimension")!.AsInt);

        var def = Assert.IsType<IppCollection>(parsed.Find("media-col-default")!.First);
        Assert.Equal(500, def.Get("media-top-margin")!.AsInt);
        var nested = Assert.IsType<IppCollection>(def.Get("media-size")!.First);
        Assert.Equal(21000, nested.Get("x-dimension")!.AsInt);

        Assert.Equal("iso_a4_210x297mm", parsed.Find("media-default")!.AsString);
    }
}
