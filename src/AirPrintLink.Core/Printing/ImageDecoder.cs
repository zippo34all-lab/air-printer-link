using System.Drawing;

namespace AirPrintLink.Core.Printing;

/// <summary>Loads raster images (JPEG/PNG) that iOS may send directly for photo jobs.</summary>
public static class ImageDecoder
{
    public static Bitmap Load(byte[] data)
    {
        using var ms = new MemoryStream(data);
        using var img = Image.FromStream(ms);
        return new Bitmap(img);
    }

    public static bool LooksLikeJpeg(ReadOnlySpan<byte> d) =>
        d.Length >= 2 && d[0] == 0xFF && d[1] == 0xD8;

    public static bool LooksLikePng(ReadOnlySpan<byte> d) =>
        d.Length >= 4 && d[0] == 0x89 && d[1] == 0x50 && d[2] == 0x4E && d[3] == 0x47;
}
