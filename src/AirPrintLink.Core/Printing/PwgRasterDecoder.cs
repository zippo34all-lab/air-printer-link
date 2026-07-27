using System.Buffers.Binary;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace AirPrintLink.Core.Printing;

/// <summary>
/// Decodes the IPP Everywhere PWG Raster subset Android/Mopria clients commonly send.
/// PWG Raster is a constrained CUPS Raster v2/v3 stream: "RaS2" is PackBits-like compressed,
/// "RaS3" is raw. We intentionally support only chunked 8-bit gray/sRGB/RGB data because those
/// are the document types we advertise through IPP.
/// </summary>
public static class PwgRasterDecoder
{
    private const int HeaderSize = 1796;
    private const int MaxDimension = 20_000;
    private const long MaxPixelsPerPage = 50_000_000;

    public static bool LooksLikePwgRaster(ReadOnlySpan<byte> data) =>
        data.Length >= 4 && IsMagic(data[..4]);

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
        var magic = new byte[4];
        ReadExactly(input, magic);
        if (!LooksLikePwgRaster(magic))
            throw new InvalidDataException("Not a PWG Raster stream (missing RaS2/RaS3 magic).");

        bool compressed = IsCompressedMagic(magic);
        bool littleEndian = IsLittleEndianMagic(magic);

        var count = 0;
        var header = new byte[HeaderSize];
        while (TryReadExactly(input, header))
        {
            ct.ThrowIfCancellationRequested();
            var h = PageHeader.Parse(header, littleEndian);
            if (h.Width <= 0 || h.Height <= 0)
                break;

            ValidateSupported(h);
            count++;
            yield return compressed
                ? DecodeCompressedPage(input, h, ct)
                : DecodeRawPage(input, h, ct);
        }

        if (count == 0)
            throw new InvalidDataException("PWG Raster stream contains no decodable pages.");
    }

    private static Bitmap DecodeCompressedPage(Stream input, PageHeader h, CancellationToken ct)
    {
        var bmp = NewBitmap(h);
        BitmapData bits;
        try
        {
            bits = bmp.LockBits(
                new Rectangle(0, 0, h.Width, h.Height),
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
            var srcLine = new byte[h.BytesPerLine];
            var bgrRow = new byte[bits.Stride];
            int valueSize = Math.Max(1, (h.BitsPerPixel + 7) / 8);
            var value = new byte[valueSize];
            int row = 0;

            while (row < h.Height)
            {
                ct.ThrowIfCancellationRequested();
                int repeat = ReadByte(input) + 1;
                DecodeCompressedLine(input, srcLine, value);
                BuildBgrRow(srcLine, bgrRow, h);
                for (int r = 0; r < repeat && row < h.Height; r++, row++)
                    Marshal.Copy(bgrRow, 0, bits.Scan0 + row * bits.Stride, bits.Stride);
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

    private static Bitmap DecodeRawPage(Stream input, PageHeader h, CancellationToken ct)
    {
        var bmp = NewBitmap(h);
        BitmapData bits;
        try
        {
            bits = bmp.LockBits(
                new Rectangle(0, 0, h.Width, h.Height),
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
            var srcLine = new byte[h.BytesPerLine];
            var bgrRow = new byte[bits.Stride];
            for (int row = 0; row < h.Height; row++)
            {
                ct.ThrowIfCancellationRequested();
                ReadExactly(input, srcLine);
                BuildBgrRow(srcLine, bgrRow, h);
                Marshal.Copy(bgrRow, 0, bits.Scan0 + row * bits.Stride, bits.Stride);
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

    private static void DecodeCompressedLine(Stream input, byte[] line, byte[] value)
    {
        Array.Clear(line);
        int col = 0;
        while (col < line.Length)
        {
            byte code = (byte)ReadByte(input);
            if (code <= 127)
            {
                int run = code + 1;
                if (run * value.Length > line.Length - col)
                    throw new InvalidDataException("PWG Raster repeated value run exceeds the scanline width.");
                ReadExactly(input, value);
                for (int i = 0; i < run; i++, col += value.Length)
                    Array.Copy(value, 0, line, col, value.Length);
            }
            else if (code >= 129)
            {
                int run = 257 - code;
                int bytes = run * value.Length;
                if (bytes > line.Length - col)
                    throw new InvalidDataException("PWG Raster literal value run exceeds the scanline width.");
                ReadExactly(input, line.AsSpan(col, bytes));
                col += bytes;
            }
            else
            {
                // 0x80 is reserved in the CUPS/PWG PackBits variant. Treat it as a no-op.
            }
        }
    }

    private static void BuildBgrRow(byte[] src, byte[] bgr, PageHeader h)
    {
        Array.Clear(bgr);
        for (int x = 0; x < h.Width; x++)
        {
            int d = x * 3;
            if (h.IsGray)
            {
                byte g = src[x];
                bgr[d + 0] = bgr[d + 1] = bgr[d + 2] = g;
            }
            else
            {
                int s = x * (h.BitsPerPixel / 8);
                bgr[d + 0] = src[s + 2];
                bgr[d + 1] = src[s + 1];
                bgr[d + 2] = src[s + 0];
            }
        }
    }

    private static Bitmap NewBitmap(PageHeader h) =>
        new(h.Width, h.Height, PixelFormat.Format24bppRgb);

    private static void ValidateSupported(PageHeader h)
    {
        if (h.Width > MaxDimension || h.Height > MaxDimension ||
            (long)h.Width * h.Height > MaxPixelsPerPage)
        {
            throw new InvalidDataException(
                $"PWG Raster page dimensions are outside safe limits: {h.Width}x{h.Height}.");
        }
        if (h.ColorOrder != 0)
            throw new NotSupportedException($"Unsupported PWG Raster color order: {h.ColorOrder}");
        if (h.BitsPerColor != 8)
            throw new NotSupportedException($"Unsupported PWG Raster bits per color: {h.BitsPerColor}");
        if (h.IsGray)
        {
            if (h.BitsPerPixel != 8)
                throw new NotSupportedException($"Unsupported PWG Raster gray bits per pixel: {h.BitsPerPixel}");
        }
        else if (!h.IsRgb || h.BitsPerPixel is not (24 or 32))
        {
            throw new NotSupportedException($"Unsupported PWG Raster color space/bits: {h.ColorSpace}/{h.BitsPerPixel}");
        }

        var minimumBytesPerLine = checked(h.Width * Math.Max(1, h.BitsPerPixel / 8));
        if (h.BytesPerLine < minimumBytesPerLine || h.BytesPerLine > minimumBytesPerLine + 64 * 1024)
            throw new InvalidDataException($"Invalid PWG Raster bytes-per-line value: {h.BytesPerLine}.");
    }

    private static bool IsCompressedMagic(byte[] data) =>
        (data[0] == (byte)'R' && data[1] == (byte)'a' && data[2] == (byte)'S' && data[3] == (byte)'2') ||
        (data[0] == (byte)'2' && data[1] == (byte)'S' && data[2] == (byte)'a' && data[3] == (byte)'R');

    private static bool IsLittleEndianMagic(byte[] data) =>
        (data[0] == (byte)'2' || data[0] == (byte)'3') &&
        data[1] == (byte)'S' && data[2] == (byte)'a' && data[3] == (byte)'R';

    private static int ReadByte(Stream input)
    {
        var value = input.ReadByte();
        return value >= 0 ? value : throw new EndOfStreamException("Unexpected end of PWG Raster stream.");
    }

    private static bool TryReadExactly(Stream input, byte[] buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = input.Read(buffer, offset, buffer.Length - offset);
            if (read == 0)
            {
                if (offset == 0)
                    return false;
                throw new EndOfStreamException("Unexpected end of PWG Raster stream.");
            }
            offset += read;
        }
        return true;
    }

    private static void ReadExactly(Stream input, byte[] buffer) =>
        ReadExactly(input, buffer.AsSpan());

    private static void ReadExactly(Stream input, Span<byte> buffer)
    {
        while (!buffer.IsEmpty)
        {
            var read = input.Read(buffer);
            if (read == 0)
                throw new EndOfStreamException("Unexpected end of PWG Raster stream.");
            buffer = buffer[read..];
        }
    }

    private static bool IsMagic(ReadOnlySpan<byte> data) =>
        data.SequenceEqual("RaS2"u8) || data.SequenceEqual("2SaR"u8) ||
        data.SequenceEqual("RaS3"u8) || data.SequenceEqual("3SaR"u8);

    private sealed record PageHeader(
        int Width,
        int Height,
        int BitsPerColor,
        int BitsPerPixel,
        int BytesPerLine,
        int ColorOrder,
        int ColorSpace)
    {
        public bool IsGray => ColorSpace is 0 or 18;
        public bool IsRgb => ColorSpace is 1 or 2 or 19 or 20;

        public static PageHeader Parse(ReadOnlySpan<byte> h, bool littleEndian) => new(
            ReadInt32(h, 372, littleEndian),
            ReadInt32(h, 376, littleEndian),
            ReadInt32(h, 384, littleEndian),
            ReadInt32(h, 388, littleEndian),
            ReadInt32(h, 392, littleEndian),
            ReadInt32(h, 396, littleEndian),
            ReadInt32(h, 400, littleEndian));

        private static int ReadInt32(ReadOnlySpan<byte> data, int offset, bool littleEndian) =>
            littleEndian
                ? BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset, 4))
                : BinaryPrimitives.ReadInt32BigEndian(data.Slice(offset, 4));
    }
}
