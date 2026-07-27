using System.Drawing;

namespace AirPrintLink.Core.Printing;

/// <summary>Loads raster images (JPEG/PNG) that iOS may send directly for photo jobs.</summary>
public static class ImageDecoder
{
    private const int MaxDimension = 20_000;
    private const long MaxPixelsPerPage = 50_000_000;

    public static Bitmap Load(byte[] data)
    {
        using var ms = new MemoryStream(data);
        using var img = Image.FromStream(ms);
        ValidateDimensions(img);
        return new Bitmap(img);
    }

    public static Bitmap Load(string path, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        using var input = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 64 * 1024,
            FileOptions.SequentialScan);
        using var img = Image.FromStream(input);
        ValidateDimensions(img);
        var bitmap = new Bitmap(img);
        if (ct.IsCancellationRequested)
        {
            bitmap.Dispose();
            ct.ThrowIfCancellationRequested();
        }
        return bitmap;
    }

    /// <summary>Provides a replayable, lazily loaded single-page image sequence.</summary>
    public static IEnumerable<Bitmap> DecodePages(string path, CancellationToken ct = default)
    {
        yield return Load(path, ct);
    }

    public static bool LooksLikeJpeg(ReadOnlySpan<byte> d) =>
        d.Length >= 2 && d[0] == 0xFF && d[1] == 0xD8;

    public static bool LooksLikePng(ReadOnlySpan<byte> d) =>
        d.Length >= 4 && d[0] == 0x89 && d[1] == 0x50 && d[2] == 0x4E && d[3] == 0x47;

    private static void ValidateDimensions(Image image)
    {
        if (image.Width <= 0 || image.Height <= 0 ||
            image.Width > MaxDimension || image.Height > MaxDimension ||
            (long)image.Width * image.Height > MaxPixelsPerPage)
        {
            throw new InvalidDataException(
                $"Image dimensions are outside safe limits: {image.Width}x{image.Height}.");
        }
    }
}
