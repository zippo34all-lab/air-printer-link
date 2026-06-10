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
    public static bool LooksLikeUrf(ReadOnlySpan<byte> data) =>
        data.Length >= 7 && Encoding.ASCII.GetString(data[..7]) == "UNIRAST";

    public static IReadOnlyList<Bitmap> Decode(byte[] data)
    {
        if (!LooksLikeUrf(data))
            throw new InvalidDataException("Not a URF stream (missing UNIRAST magic).");

        int pageCount = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(8, 4));
        var pages = new List<Bitmap>();
        int pos = 12;

        for (int p = 0; p < pageCount && pos + 32 <= data.Length; p++)
        {
            byte bpp = data[pos + 0];
            byte colorspace = data[pos + 1];
            int width = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(pos + 12, 4));
            int height = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(pos + 16, 4));
            pos += 32;

            int pixelSize = Math.Max(1, bpp / 8);
            pages.Add(DecodePage(data, ref pos, width, height, pixelSize));
        }

        return pages;
    }

    private static Bitmap DecodePage(byte[] data, ref int pos, int width, int height, int pixelSize)
    {
        var bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        var bits = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
        try
        {
            int stride = bits.Stride;
            var srcLine = new byte[width * pixelSize];
            var bgrRow = new byte[stride];
            int row = 0;

            while (row < height && pos < data.Length)
            {
                int lineRepeat = data[pos++]; // line appears (lineRepeat + 1) times
                int col = 0;

                // RLE codes per Apple Raster (see cups-filters urftopdf):
                //   n >= 0      → one pixel follows, repeated (n + 1) times
                //   -127…-1     → (1 - n) literal pixels follow
                //   n == -128   → fill the rest of the line with white
                while (col < width && pos < data.Length)
                {
                    sbyte n = (sbyte)data[pos++];
                    if (n == -128)
                    {
                        for (; col < width; col++)
                            for (int b = 0; b < pixelSize; b++)
                                srcLine[col * pixelSize + b] = 0xFF;
                        break;
                    }

                    if (n >= 0)
                    {
                        // Repeat the next pixel (n + 1) times.
                        int run = n + 1;
                        if (pos + pixelSize > data.Length) break;
                        int pixelStart = pos;
                        pos += pixelSize;
                        for (int k = 0; k < run && col < width; k++, col++)
                            Array.Copy(data, pixelStart, srcLine, col * pixelSize, pixelSize);
                    }
                    else
                    {
                        // Literal run of (1 - n) distinct pixels.
                        int run = 1 - n;
                        for (int k = 0; k < run && col < width && pos + pixelSize <= data.Length; k++, col++)
                        {
                            Array.Copy(data, pos, srcLine, col * pixelSize, pixelSize);
                            pos += pixelSize;
                        }
                    }
                }

                BuildBgrRow(srcLine, bgrRow, width, pixelSize);
                for (int r = 0; r <= lineRepeat && row < height; r++, row++)
                    Marshal.Copy(bgrRow, 0, bits.Scan0 + row * stride, stride);
            }
        }
        finally
        {
            bmp.UnlockBits(bits);
        }
        return bmp;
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
