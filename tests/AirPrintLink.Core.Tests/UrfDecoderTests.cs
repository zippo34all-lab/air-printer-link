using System.Buffers.Binary;
using System.Drawing;
using System.IO;
using System.Text;
using AirPrintLink.Core.Printing;

namespace AirPrintLink.Core.Tests;

public class UrfDecoderTests
{
    private static byte[] UrfHeader(int width, int height)
    {
        var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes("UNIRAST\0"));
        Span<byte> u = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(u, 1); ms.Write(u); // page count = 1

        var hdr = new byte[32];
        hdr[0] = 24; // bpp
        hdr[1] = 1;  // colorspace sRGB
        BinaryPrimitives.WriteInt32BigEndian(hdr.AsSpan(12, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(hdr.AsSpan(16, 4), height);
        BinaryPrimitives.WriteInt32BigEndian(hdr.AsSpan(20, 4), 300); // dpi
        ms.Write(hdr);
        return ms.ToArray();
    }

    [Fact]
    public void Decodes_Literal_Run_With_Correct_Colors()
    {
        var ms = new MemoryStream();
        ms.Write(UrfHeader(4, 1));
        ms.WriteByte(0);            // line repeat (appears once)
        ms.WriteByte(0xFD);         // n = -3 -> literal run of (1-(-3))=4 pixels
        ms.Write(new byte[] { 255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 0 }); // R,G,B,Yellow (RGB order)

        var pages = UrfDecoder.Decode(ms.ToArray());
        Assert.Single(pages);
        using var bmp = pages[0];
        Assert.Equal(4, bmp.Width);
        Assert.Equal(1, bmp.Height);
        Assert.Equal(Color.FromArgb(255, 0, 0), Strip(bmp.GetPixel(0, 0)));
        Assert.Equal(Color.FromArgb(0, 255, 0), Strip(bmp.GetPixel(1, 0)));
        Assert.Equal(Color.FromArgb(0, 0, 255), Strip(bmp.GetPixel(2, 0)));
        Assert.Equal(Color.FromArgb(255, 255, 0), Strip(bmp.GetPixel(3, 0)));
    }

    [Fact]
    public void Decodes_Repeat_Run()
    {
        var ms = new MemoryStream();
        ms.Write(UrfHeader(3, 1));
        ms.WriteByte(0);            // line repeat
        ms.WriteByte(2);            // n = 2 -> repeat next pixel (2+1)=3 times
        ms.Write(new byte[] { 0, 128, 255 });

        var pages = UrfDecoder.Decode(ms.ToArray());
        using var bmp = pages[0];
        Assert.Equal(3, bmp.Width);
        for (int x = 0; x < 3; x++)
            Assert.Equal(Color.FromArgb(0, 128, 255), Strip(bmp.GetPixel(x, 0)));
    }

    [Fact]
    public void Honors_Line_Repeat_Count()
    {
        var ms = new MemoryStream();
        ms.Write(UrfHeader(2, 2));
        ms.WriteByte(1);            // line repeat -> this line fills 2 rows
        ms.WriteByte(0xFF);         // n = -1 -> literal run of 2 pixels
        ms.Write(new byte[] { 10, 20, 30, 40, 50, 60 });

        var pages = UrfDecoder.Decode(ms.ToArray());
        using var bmp = pages[0];
        Assert.Equal(2, bmp.Height);
        Assert.Equal(Color.FromArgb(10, 20, 30), Strip(bmp.GetPixel(0, 0)));
        Assert.Equal(Color.FromArgb(10, 20, 30), Strip(bmp.GetPixel(0, 1))); // second row identical
        Assert.Equal(Color.FromArgb(40, 50, 60), Strip(bmp.GetPixel(1, 1)));
    }

    [Fact]
    public void Code_Minus128_Fills_Rest_Of_Line_With_White()
    {
        var ms = new MemoryStream();
        ms.Write(UrfHeader(4, 1));
        ms.WriteByte(0);            // line repeat
        ms.WriteByte(0);            // n = 0 -> repeat next pixel once (1 black pixel)
        ms.Write(new byte[] { 0, 0, 0 });
        ms.WriteByte(0x80);         // -128 -> rest of line is white

        var pages = UrfDecoder.Decode(ms.ToArray());
        using var bmp = pages[0];
        Assert.Equal(Color.FromArgb(0, 0, 0), Strip(bmp.GetPixel(0, 0)));
        for (int x = 1; x < 4; x++)
            Assert.Equal(Color.FromArgb(255, 255, 255), Strip(bmp.GetPixel(x, 0)));
    }

    [Fact]
    public void DecodePages_Streams_From_File_And_Releases_It_On_Early_Dispose()
    {
        var ms = new MemoryStream();
        ms.Write(UrfHeader(1, 1));
        ms.WriteByte(0);
        ms.WriteByte(0);
        ms.Write(new byte[] { 1, 2, 3 });
        var path = Path.Combine(Path.GetTempPath(), "aplink_urf_" + Guid.NewGuid().ToString("N"));
        File.WriteAllBytes(path, ms.ToArray());
        try
        {
            using (var pages = UrfDecoder.DecodePages(path).GetEnumerator())
            {
                Assert.True(pages.MoveNext());
                using var page = pages.Current;
                Assert.Equal(Color.FromArgb(1, 2, 3), Strip(page.GetPixel(0, 0)));
            }

            File.Delete(path);
            Assert.False(File.Exists(path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Rejects_Page_Dimensions_Above_Memory_Limit()
    {
        Assert.Throws<InvalidDataException>(() => UrfDecoder.Decode(UrfHeader(20_001, 1)));
    }

    private static Color Strip(Color c) => Color.FromArgb(c.R, c.G, c.B);
}
