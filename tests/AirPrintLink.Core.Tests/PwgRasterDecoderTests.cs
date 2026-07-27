using System.Buffers.Binary;
using System.Drawing;
using System.IO;
using System.Text;
using AirPrintLink.Core.Printing;

namespace AirPrintLink.Core.Tests;

public class PwgRasterDecoderTests
{
    private const int HeaderSize = 1796;

    [Fact]
    public void Decodes_Compressed_Srgb_Literal_Run()
    {
        var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes("RaS2"));
        ms.Write(Header(4, 1, bitsPerPixel: 24, bytesPerLine: 12, colorSpace: 19));
        ms.WriteByte(0);    // line repeat count: appears once
        ms.WriteByte(0xFD); // literal run of 4 color values
        ms.Write(new byte[] { 255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 0 });

        var pages = PwgRasterDecoder.Decode(ms.ToArray());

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
    public void Decodes_Compressed_Gray_Line_Repeat()
    {
        var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes("RaS2"));
        ms.Write(Header(3, 2, bitsPerPixel: 8, bytesPerLine: 3, colorSpace: 18));
        ms.WriteByte(1);    // line appears twice
        ms.WriteByte(2);    // repeat next gray value 3 times
        ms.WriteByte(128);

        var pages = PwgRasterDecoder.Decode(ms.ToArray());

        using var bmp = pages[0];
        Assert.Equal(3, bmp.Width);
        Assert.Equal(2, bmp.Height);
        for (int y = 0; y < 2; y++)
        for (int x = 0; x < 3; x++)
            Assert.Equal(Color.FromArgb(128, 128, 128), Strip(bmp.GetPixel(x, y)));
    }

    [Fact]
    public void Decodes_Raw_Srgb_Page()
    {
        var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes("RaS3"));
        ms.Write(Header(2, 1, bitsPerPixel: 24, bytesPerLine: 6, colorSpace: 19));
        ms.Write(new byte[] { 12, 34, 56, 200, 180, 160 });

        var pages = PwgRasterDecoder.Decode(ms.ToArray());

        using var bmp = pages[0];
        Assert.Equal(Color.FromArgb(12, 34, 56), Strip(bmp.GetPixel(0, 0)));
        Assert.Equal(Color.FromArgb(200, 180, 160), Strip(bmp.GetPixel(1, 0)));
    }

    [Fact]
    public void DecodePages_Streams_From_File_And_Releases_It_On_Early_Dispose()
    {
        var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes("RaS3"));
        ms.Write(Header(1, 1, bitsPerPixel: 24, bytesPerLine: 3, colorSpace: 19));
        ms.Write(new byte[] { 9, 8, 7 });
        var path = Path.Combine(Path.GetTempPath(), "aplink_pwg_" + Guid.NewGuid().ToString("N"));
        File.WriteAllBytes(path, ms.ToArray());
        try
        {
            using (var pages = PwgRasterDecoder.DecodePages(path).GetEnumerator())
            {
                Assert.True(pages.MoveNext());
                using var page = pages.Current;
                Assert.Equal(Color.FromArgb(9, 8, 7), Strip(page.GetPixel(0, 0)));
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
        var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes("RaS3"));
        ms.Write(Header(20_001, 1, bitsPerPixel: 24, bytesPerLine: 60_003, colorSpace: 19));

        Assert.Throws<InvalidDataException>(() => PwgRasterDecoder.Decode(ms.ToArray()));
    }

    private static byte[] Header(int width, int height, int bitsPerPixel, int bytesPerLine, int colorSpace)
    {
        var h = new byte[HeaderSize];
        Encoding.ASCII.GetBytes("PwgRaster\0").CopyTo(h, 0);
        Write(h, 372, width);
        Write(h, 376, height);
        Write(h, 384, 8); // cupsBitsPerColor
        Write(h, 388, bitsPerPixel);
        Write(h, 392, bytesPerLine);
        Write(h, 396, 0); // chunked
        Write(h, 400, colorSpace);
        Write(h, 420, colorSpace is 0 or 18 ? 1 : 3);
        return h;
    }

    private static void Write(byte[] target, int offset, int value) =>
        BinaryPrimitives.WriteInt32BigEndian(target.AsSpan(offset, 4), value);

    private static Color Strip(Color c) => Color.FromArgb(c.R, c.G, c.B);
}
