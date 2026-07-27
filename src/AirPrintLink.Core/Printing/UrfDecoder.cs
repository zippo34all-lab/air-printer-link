using System.Buffers.Binary;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace AirPrintLink.Core.Printing;

/// <summary>
/// Decodes Apple Raster (URF) streams — the raster format iOS sends for photo/AirPrint jobs.
/// Layout: "UNIRAST\0" + page-count, then per page a 32-byte header followed by PackBits-style
/// per-line RLE (counts are in pixels). Color spaces 1 (sRGB, 3 bytes) and grayscale (1 byte)
/// are supported; others are treated best-effort.
/// </summary>
public static class UrfDecoder
{
    private const int MaxDimension = 20_000;
    private const long MaxPixelsPerPage = 50_000_000;

    public static bool LooksLikeUrf(ReadOnlySpan<byte> data) =>
        data.Length >= 7 && Encoding.ASCII.GetString(data[..7]) == "UNIRAST";

    public static IReadOnlyList<Bitmap> Decode(byte[] data)
    {
        var pages = new List<Bitmap>();
        try
        {
            pages.AddRange(DecodePages(data));
            return pages;
        }
        catch
        {
            foreach (var page in pages)
                page.Dispose();
            throw;
        }
    }

    /// <summary>Decodes pages on demand; the caller owns each yielded bitmap.</summary>
    public static IEnumerable<Bitmap> DecodePages(byte[] data, CancellationToken ct = default)
    {
        using var input = new MemoryStream(data, writable: false);
        foreach (var page in DecodePages(input, ct))
            yield return page;
    }

    /// <summary>Streams pages from a job file without loading the complete raster payload.</summary>
    public static IEnumerable<Bitmap> DecodePages(string path, CancellationToken ct = default)
    {
        using var input = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 64 * 1024,
            FileOptions.SequentialScan);
        foreach (var page in DecodePages(input, ct))
            yield return page;
    }

    private static IEnumerable<Bitmap> DecodePages(Stream input, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var fileHeader = new byte[12];
        ReadExactly(input, fileHeader);
        if (!LooksLikeUrf(fileHeader))
            throw new InvalidDataException("Not a URF stream (missing UNIRAST magic).");

        int pageCount = ReadBigEndianInt32(fileHeader, 8);
        if (pageCount <= 0)
            throw new InvalidDataException("URF stream contains no pages.");

        var pageHeader = new byte[32];
        for (int p = 0; p < pageCount; p++)
        {
            ct.ThrowIfCancellationRequested();
            ReadExactly(input, pageHeader);
            byte bpp = pageHeader[0];
            int width = ReadBigEndianInt32(pageHeader, 12);
            int height = ReadBigEndianInt32(pageHeader, 16);

            ValidateDimensions(width, height);
            int pixelSize = bpp switch
            {
                8 => 1,
                24 => 3,
                32 => 4,
                _ => throw new NotSupportedException($"Unsupported URF bits per pixel: {bpp}."),
            };
            yield return DecodePage(input, width, height, pixelSize, ct);
        }
    }

    private static Bitmap DecodePage(Stream input, int width, int height, int pixelSize, CancellationToken ct)
    {
        var bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        BitmapData bits;
        try
        {
            bits = bmp.LockBits(
                new Rectangle(0, 0, width, height),
                ImageLockMode.WriteOnly,
                PixelFormat.Format24bppRgb);
        }
        catch
        {
            bmp.Dispose();
            throw;
        }
        var success = false;
        try
        {
            int stride = bits.Stride;
            var srcLine = new byte[width * pixelSize];
            var bgrRow = new byte[stride];
            var pixel = new byte[pixelSize];
            int row = 0;

            while (row < height)
            {
                ct.ThrowIfCancellationRequested();
                int lineRepeat = ReadByte(input); // line appears (lineRepeat + 1) times
                int col = 0;

                // RLE codes per Apple Raster (see cups-filters urftopdf):
                //   n >= 0      → one pixel follows, repeated (n + 1) times
                //   -127…-1     → (1 - n) literal pixels follow
                //   n == -128   → fill the rest of the line with white
                while (col < width)
                {
                    sbyte n = (sbyte)ReadByte(input);
                    if (n == -128)
                    {
                        Array.Fill(srcLine, (byte)0xFF, col * pixelSize, (width - col) * pixelSize);
                        col = width;
                        break;
                    }

                    if (n >= 0)
                    {
                        // Repeat the next pixel (n + 1) times.
                        int run = n + 1;
                        if (run > width - col)
                            throw new InvalidDataException("URF repeated pixel run exceeds the scanline width.");
                        ReadExactly(input, pixel);
                        for (int k = 0; k < run; k++, col++)
                            Array.Copy(pixel, 0, srcLine, col * pixelSize, pixelSize);
                    }
                    else
                    {
                        // Literal run of (1 - n) distinct pixels.
                        int run = 1 - n;
                        if (run > width - col)
                            throw new InvalidDataException("URF literal pixel run exceeds the scanline width.");
                        ReadExactly(input, srcLine.AsSpan(col * pixelSize, run * pixelSize));
                        col += run;
                    }
                }

                BuildBgrRow(srcLine, bgrRow, width, pixelSize);
                for (int r = 0; r <= lineRepeat && row < height; r++, row++)
                    Marshal.Copy(bgrRow, 0, bits.Scan0 + row * stride, stride);
            }
            success = true;
        }
        finally
        {
            bmp.UnlockBits(bits);
            if (!success)
                bmp.Dispose();
        }
        return bmp;
    }

    private static int ReadByte(Stream input)
    {
        var value = input.ReadByte();
        return value >= 0 ? value : throw new EndOfStreamException("Unexpected end of URF stream.");
    }

    private static void ReadExactly(Stream input, byte[] buffer) =>
        ReadExactly(input, buffer.AsSpan());

    private static void ReadExactly(Stream input, Span<byte> buffer)
    {
        while (!buffer.IsEmpty)
        {
            var read = input.Read(buffer);
            if (read == 0)
                throw new EndOfStreamException("Unexpected end of URF stream.");
            buffer = buffer[read..];
        }
    }

    private static int ReadBigEndianInt32(byte[] data, int offset) =>
        BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset, 4));

    private static void ValidateDimensions(int width, int height)
    {
        if (width <= 0 || height <= 0 ||
            width > MaxDimension || height > MaxDimension ||
            (long)width * height > MaxPixelsPerPage)
        {
            throw new InvalidDataException($"URF page dimensions are outside safe limits: {width}x{height}.");
        }
    }

    private static void BuildBgrRow(byte[] src, byte[] bgr, int width, int pixelSize)
    {
        for (int x = 0; x < width; x++)
        {
            int s = x * pixelSize, d = x * 3;
            if (pixelSize >= 3)
            {
                // source is RGB; GDI 24bpp is BGR
                bgr[d + 0] = src[s + 2];
                bgr[d + 1] = src[s + 1];
                bgr[d + 2] = src[s + 0];
            }
            else
            {
                byte g = src[s];
                bgr[d + 0] = bgr[d + 1] = bgr[d + 2] = g;
            }
        }
    }
}
