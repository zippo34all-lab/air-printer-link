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
    public void A4_Request_Selects_A4_When_Driver_Default_Is_Letter()
    {
        var letter = new PaperSize("Letter", 850, 1100) { RawKind = (int)PaperKind.Letter };
        var a4 = new PaperSize("A4", 827, 1169) { RawKind = (int)PaperKind.A4 };

        var selected = SpoolPrinter.ResolvePaperSize(
            new[] { letter, a4 }, "iso_a4_210x297mm", 21000, 29700);

        Assert.Same(a4, selected);
        Assert.Equal(PaperKind.A4, selected.Kind);
    }

    [Fact]
    public void Actual_Size_Uses_Physical_Page_And_Does_Not_Fit_Printable_Area()
    {
        var physical = new RectangleF(-17, -23, 827, 1169);
        var printable = new RectangleF(0, 0, 793, 1123);

        var destination = SpoolPrinter.GetDestination(2481, 3507, physical, printable, "none");

        Assert.Equal(physical, destination);
    }

    [Fact]
    public void A4_Actual_Size_Uses_Exact_Physical_Width_For_Left_And_Right_Margins()
    {
        var driverPage = new RectangleF(-17, -23, 828, 1170);
        var options = new PrintOptions
        {
            MediaName = "iso_a4_210x297mm",
            MediaWidth = 21000,
            MediaHeight = 29700,
            Scaling = "none",
        };

        var sheet = SpoolPrinter.RequestedSheetBounds(driverPage, options);

        Assert.InRange(sheet.Width, 826.76f, 826.78f);
        Assert.InRange(sheet.Height, 1169.28f, 1169.30f);
        var expectedX = driverPage.X + (driverPage.Width - sheet.Width) / 2;
        Assert.InRange(sheet.X, expectedX - 0.001f, expectedX + 0.001f);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(7, true)]
    [InlineData(10, true)]
    public void Disjoint_Page_Ranges_Select_Only_Requested_Pages(int page, bool expected)
    {
        var ranges = new[]
        {
            new AirPrintLink.Core.Models.PrintPageRange(1, 1),
            new AirPrintLink.Core.Models.PrintPageRange(3, 3),
            new AirPrintLink.Core.Models.PrintPageRange(7, 7),
            new AirPrintLink.Core.Models.PrintPageRange(10, 10),
        };

        Assert.Equal(expected, WindowsPrintProcessor.IsSelected(page, ranges));
    }

    [Fact]
    public void Explicit_Fit_Still_Uses_Printable_Area()
    {
        var physical = new RectangleF(-17, -23, 827, 1169);
        var printable = new RectangleF(0, 0, 793, 1123);

        var destination = SpoolPrinter.GetDestination(2481, 3507, physical, printable, "fit");

        Assert.True(destination.Width <= printable.Width);
        Assert.True(destination.Height <= printable.Height);
    }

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
