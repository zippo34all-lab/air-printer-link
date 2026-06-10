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

    public static bool LooksLikePwgRaster(ReadOnlySpan<byte> data) =>
        data.Length >= 4 && IsMagic(data[..4]);

    public static IReadOnlyList<Bitmap> Decode(byte[] data)
    {
        if (!LooksLikePwgRaster(data))
            throw new InvalidDataException("Not a PWG Raster stream (missing RaS2/RaS3 magic).");

        var magic = data.AsSpan(0, 4);
        bool compressed = magic.SequenceEqual("RaS2"u8) || magic.SequenceEqual("2SaR"u8);
        bool littleEndian = magic.SequenceEqual("2SaR"u8) || magic.SequenceEqual("3SaR"u8);

        var pages = new List<Bitmap>();
        int pos = 4;
        while (pos + HeaderSize <= data.Length)
        {
            var header = data.AsSpan(pos, HeaderSize);
            pos += HeaderSize;

            var h = PageHeader.Parse(header, littleEndian);
            if (h.Width <= 0 || h.Height <= 0)
                break;

            ValidateSupported(h);
            pages.Add(compressed
                ? DecodeCompressedPage(data, ref pos, h)
                : DecodeRawPage(data, ref pos, h));
        }

        if (pages.Count == 0)
            throw new InvalidDataException("PWG Raster stream contains no decodable pages.");

        return pages;
    }

    private static Bitmap DecodeCompressedPage(byte[] data, ref int pos, PageHeader h)
    {
        var bmp = NewBitmap(h);
        var bits = bmp.LockBits(new Rectangle(0, 0, h.Width, h.Height), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            var srcLine = new byte[h.BytesPerLine];
            var bgrRow = new byte[bits.Stride];
            int valueSize = Math.Max(1, (h.BitsPerPixel + 7) / 8);
            int row = 0;

            while (row < h.Height && pos < data.Length)
            {
                int repeat = data[pos++] + 1;
                DecodeCompressedLine(data, ref pos, srcLine, valueSize);
                BuildBgrRow(srcLine, bgrRow, h);
                for (int r = 0; r < repeat && row < h.Height; r++, row++)
                    Marshal.Copy(bgrRow, 0, bits.Scan0 + row * bits.Stride, bits.Stride);
            }
        }
        finally
        {
            bmp.UnlockBits(bits);
        }
        return bmp;
    }

    private static Bitmap DecodeRawPage(byte[] data, ref int pos, PageHeader h)
    {
        var bmp = NewBitmap(h);
        var bits = bmp.LockBits(new Rectangle(0, 0, h.Width, h.Height), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            var srcLine = new byte[h.BytesPerLine];
            var bgrRow = new byte[bits.Stride];
            for (int row = 0; row < h.Height && pos + h.BytesPerLine <= data.Length; row++)
            {
                Array.Copy(data, pos, srcLine, 0, h.BytesPerLine);
                pos += h.BytesPerLine;
                BuildBgrRow(srcLine, bgrRow, h);
                Marshal.Copy(bgrRow, 0, bits.Scan0 + row * bits.Stride, bits.Stride);
            }
        }
        finally
        {
            bmp.UnlockBits(bits);
        }
        return bmp;
    }

    private static void DecodeCompressedLine(byte[] data, ref int pos, byte[] line, int valueSize)
    {
        Array.Clear(line);
        int col = 0;
        while (col < line.Length && pos < data.Length)
        {
            byte code = data[pos++];
            if (code <= 127)
            {
                int run = code + 1;
                if (pos + valueSize > data.Length)
                    break;
                int valueStart = pos;
                pos += valueSize;
                for (int i = 0; i < run && col + valueSize <= line.Length; i++, col += valueSize)
                    Array.Copy(data, valueStart, line, col, valueSize);
            }
            else if (code >= 129)
            {
                int run = 257 - code;
                int bytes = run * valueSize;
                int copy = Math.Min(bytes, Math.Min(line.Length - col, data.Length - pos));
                Array.Copy(data, pos, line, col, copy);
                pos += bytes;
                col += copy;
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
        if (h.ColorOrder != 0)
            throw new NotSupportedException($"Unsupported PWG Raster color order: {h.ColorOrder}");
        if (h.BitsPerColor != 8)
            throw new NotSupportedException($"Unsupported PWG Raster bits per color: {h.BitsPerColor}");
        if (h.IsGray)
        {
            if (h.BitsPerPixel != 8)
                throw new NotSupportedException($"Unsupported PWG Raster gray bits per pixel: {h.BitsPerPixel}");
            return;
        }
        if (!h.IsRgb || h.BitsPerPixel is not (24 or 32))
            throw new NotSupportedException($"Unsupported PWG Raster color space/bits: {h.ColorSpace}/{h.BitsPerPixel}");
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
