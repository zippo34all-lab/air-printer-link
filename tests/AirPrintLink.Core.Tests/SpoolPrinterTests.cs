using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AirPrintLink.Core.Printing;

namespace AirPrintLink.Core.Tests;

public class SpoolPrinterTests
{
    [Fact]
    public async Task Renders_And_Spools_Pdf_To_File_Via_MicrosoftPrintToPdf()
    {
        const string printer = "Microsoft Print to PDF";
        var installed = PrinterSettings.InstalledPrinters.Cast<string>().ToList();
        Assert.True(installed.Contains(printer), $"'{printer}' not installed; available: {string.Join(", ", installed)}");

        var pdfPath = Path.Combine(Path.GetTempPath(), "aplink_in_" + Guid.NewGuid().ToString("N") + ".pdf");
        var outPath = Path.Combine(Path.GetTempPath(), "aplink_out_" + Guid.NewGuid().ToString("N") + ".pdf");
        await File.WriteAllBytesAsync(pdfPath, MinimalPdf.Create(pages: 2));

        try
        {
            var pages = new List<Bitmap>();
            await PdfRenderer.RenderAsync(pdfPath, dpi: 150, (i, total, bmp) =>
            {
                pages.Add(bmp);
                return Task.CompletedTask;
            }, default);

            try
            {
                SpoolPrinter.Print(printer, pages, new PrintOptions { PrintToFile = outPath, Color = true });
            }
            finally
            {
                foreach (var b in pages) b.Dispose();
            }

            // The PDF driver writes via the spooler; give it a moment to flush.
            for (int i = 0; i < 50 && (!File.Exists(outPath) || new FileInfo(outPath).Length == 0); i++)
                await Task.Delay(100);

            Assert.True(File.Exists(outPath), "spooler produced no output file");
            Assert.True(new FileInfo(outPath).Length > 0, "output file is empty");
        }
        finally
        {
            if (File.Exists(pdfPath)) File.Delete(pdfPath);
            if (File.Exists(outPath)) File.Delete(outPath);
        }
    }

    [Fact]
    public async Task Lazy_Page_Factory_Is_Consumed_Sequentially_By_One_PrintDocument()
    {
        const string printer = "Microsoft Print to PDF";
        var installed = PrinterSettings.InstalledPrinters.Cast<string>().ToList();
        Assert.True(installed.Contains(printer), $"'{printer}' not installed; available: {string.Join(", ", installed)}");

        var outPath = Path.Combine(Path.GetTempPath(), "aplink_lazy_" + Guid.NewGuid().ToString("N") + ".pdf");
        var requested = new List<int>();
        try
        {
            SpoolPrinter.PrintOwnedPages(
                printer,
                pageCount: 3,
                index =>
                {
                    requested.Add(index);
                    var bitmap = new Bitmap(120, 160);
                    using var graphics = Graphics.FromImage(bitmap);
                    graphics.Clear(Color.White);
                    graphics.DrawString($"Page {index + 1}", SystemFonts.DefaultFont, Brushes.Black, 10, 10);
                    return bitmap;
                },
                new PrintOptions { PrintToFile = outPath, Color = true });

            for (int i = 0; i < 50 && (!File.Exists(outPath) || new FileInfo(outPath).Length == 0); i++)
                await Task.Delay(100);

            Assert.Equal(new[] { 0, 1, 2 }, requested);
            Assert.True(File.Exists(outPath) && new FileInfo(outPath).Length > 0);
        }
        finally
        {
            if (File.Exists(outPath)) File.Delete(outPath);
        }
    }
}
