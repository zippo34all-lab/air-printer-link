using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using AirPrintLink.Core.Printing;

namespace AirPrintLink.Core.Tests;

public class PdfRendererTests
{
    [Fact]
    public async Task Renders_All_Pages_As_NonEmpty_Bitmaps()
    {
        var path = Path.Combine(Path.GetTempPath(), "aplink_" + Guid.NewGuid().ToString("N") + ".pdf");
        await File.WriteAllBytesAsync(path, MinimalPdf.Create(pages: 2));
        try
        {
            Assert.Equal(2, await PdfRenderer.GetPageCountAsync(path));

            var sizes = new List<(int w, int h)>();
            await PdfRenderer.RenderAsync(path, dpi: 150, (i, total, bmp) =>
            {
                sizes.Add((bmp.Width, bmp.Height));
                bmp.Dispose();
                return Task.CompletedTask;
            }, default);

            Assert.Equal(2, sizes.Count);
            Assert.All(sizes, s => Assert.True(s.w > 100 && s.h > 100, $"page too small: {s.w}x{s.h}"));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
