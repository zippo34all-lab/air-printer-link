using AirPrintLink.Core.AirPrint;
using AirPrintLink.Core.Models;

namespace AirPrintLink.Core.Ipp;

/// <summary>Fills the printer-attributes group for a Get-Printer-Attributes response.</summary>
public static class IppPrinterAttributes
{
    private static readonly IppOperation[] SupportedOps =
    {
        IppOperation.PrintJob, IppOperation.ValidateJob, IppOperation.CreateJob,
        IppOperation.SendDocument, IppOperation.CancelJob, IppOperation.GetJobAttributes,
        IppOperation.GetJobs, IppOperation.GetPrinterAttributes, IppOperation.CancelMyJobs,
        IppOperation.CloseJob, IppOperation.IdentifyPrinter,
    };

    public static string PrinterUri(PrinterShare p, string host, int port) =>
        $"ipp://{host}:{port}/{(string.IsNullOrWhiteSpace(p.Rp) ? "ipp/print" : p.Rp.Trim('/'))}";

    public static void Fill(IppAttributeGroup g, PrinterShare p, AppSettings settings, string host)
    {
        var port = settings.Port;
        var name = string.IsNullOrWhiteSpace(p.ShareName) ? p.Name : p.ShareName;
        var formats = DocumentFormatPolicy.Advertised(settings);
        var cmd = string.Join(",", formats.Select(DeviceIdCommand).Distinct(StringComparer.OrdinalIgnoreCase));

        g.Add(IppTag.Uri, "printer-uri-supported", PrinterUri(p, host, port));
        g.Add(IppTag.Keyword, "uri-authentication-supported", "none");
        g.Add(IppTag.Keyword, "uri-security-supported", "none");
        g.Add(IppTag.NameWithoutLanguage, "printer-name", name);
        g.Add(IppTag.TextWithoutLanguage, "printer-location", p.Location ?? "");
        g.Add(IppTag.TextWithoutLanguage, "printer-info", name);
        g.Add(IppTag.TextWithoutLanguage, "printer-make-and-model", p.Name);
        g.Add(IppTag.TextWithoutLanguage, "printer-device-id", $"MFG:Air Printer Link;MDL:{p.Name};CMD:{cmd};");
        g.Add(IppTag.NameWithoutLanguage, "printer-dns-sd-name", name);
        g.Add(IppTag.Uri, "printer-more-info", $"http://{host}:{port}/");
        g.Add(IppTag.Uri, "printer-uuid", $"urn:uuid:{p.Uuid}");
        g.Add(IppTag.Uri, "device-uuid", $"urn:uuid:{p.Uuid}");
        g.Add(new IppAttribute(IppTag.Keyword, "ipp-features-supported",
            "airprint-1.4", "ipp-everywhere", "ipp-everywhere-server"));
        g.Add(IppTag.Enum, "printer-state", (int)IppPrinterState.Idle);
        g.Add(IppTag.Keyword, "printer-state-reasons", "none");
        g.Add(IppTag.Boolean, "printer-is-accepting-jobs", true);
        g.Add(IppTag.Integer, "queued-job-count", 0);
        g.Add(IppTag.Integer, "printer-up-time", (int)(Environment.TickCount64 / 1000));

        g.Add(new IppAttribute(IppTag.Keyword, "ipp-versions-supported", "1.1", "2.0"));

        var ops = new IppAttribute(IppTag.Enum, "operations-supported");
        foreach (var o in SupportedOps) ops.Values.Add((int)o);
        g.Add(ops);

        g.Add(IppTag.Charset, "charset-configured", "utf-8");
        g.Add(new IppAttribute(IppTag.Charset, "charset-supported", "utf-8"));
        g.Add(IppTag.NaturalLanguage, "natural-language-configured", "en");
        g.Add(new IppAttribute(IppTag.NaturalLanguage, "generated-natural-language-supported", "en"));

        g.Add(IppTag.MimeMediaType, "document-format-default", DocumentFormatPolicy.Default(settings));
        g.Add(new IppAttribute(IppTag.MimeMediaType, "document-format-supported",
            formats.Cast<object>().ToArray()));
        g.Add(IppTag.Keyword, "compression-supported", "none");
        g.Add(IppTag.Keyword, "pdl-override-supported", "attempted");
        g.Add(IppTag.Integer, "document-password-supported", 0);
        g.Add(IppTag.Boolean, "page-ranges-supported", true);
        // CUPS clients (macOS AirPrint, Linux IPP Everywhere) only send the requested IPP "copies"
        // count when the collated/uncollated value they choose is listed here. Advertising only
        // "single-document" makes the CUPS ipp backend silently reset copies to 1. The processor
        // replays the whole document per pass, which is collated output.
        g.Add(new IppAttribute(IppTag.Keyword, "multiple-document-handling-supported",
            "separate-documents-collated-copies",
            "separate-documents-uncollated-copies",
            "single-document"));
        g.Add(IppTag.Keyword, "multiple-document-handling-default", "separate-documents-collated-copies");

        g.Add(IppTag.Boolean, "color-supported", p.ColorCapable);
        var colorModes = new IppAttribute(IppTag.Keyword, "print-color-mode-supported", "monochrome");
        if (p.ColorCapable) colorModes.Values.Add("color");
        g.Add(colorModes);
        g.Add(IppTag.Keyword, "print-color-mode-default", p is { ColorCapable: true, Color: true } ? "color" : "monochrome");

        var sides = new IppAttribute(IppTag.Keyword, "sides-supported", "one-sided");
        if (p.DuplexCapable)
        {
            sides.Values.Add("two-sided-long-edge");
            sides.Values.Add("two-sided-short-edge");
        }
        g.Add(sides);
        g.Add(IppTag.Keyword, "sides-default", "one-sided");

        g.Add(new IppAttribute(IppTag.Keyword, "media-supported",
            "iso_a4_210x297mm", "na_letter_8.5x11in", "na_legal_8.5x14in"));
        g.Add(IppTag.Keyword, "media-default", "iso_a4_210x297mm");
        g.Add(new IppAttribute(IppTag.Keyword, "media-ready",
            "iso_a4_210x297mm", "na_letter_8.5x11in", "na_legal_8.5x14in"));
        g.Add(IppTag.Keyword, "media-source-supported", "auto");
        g.Add(IppTag.Keyword, "output-bin-supported", "face-down");

        // Collection-valued media attributes — iOS resolves printable areas from these.
        // Dimensions and margins are hundredths of millimetres. Advertise the physical sheet,
        // without inventing a software margin: the Windows driver supplies its real hard margins.
        const int margin = 0;
        var a4Size = new IppCollection()
            .Add(IppTag.Integer, "x-dimension", 21000)
            .Add(IppTag.Integer, "y-dimension", 29700);
        var letterSize = new IppCollection()
            .Add(IppTag.Integer, "x-dimension", 21590)
            .Add(IppTag.Integer, "y-dimension", 27940);
        var legalSize = new IppCollection()
            .Add(IppTag.Integer, "x-dimension", 21590)
            .Add(IppTag.Integer, "y-dimension", 35560);
        g.Add(new IppAttribute(IppTag.BegCollection, "media-size-supported", a4Size, letterSize, legalSize));

        g.Add(new IppAttribute(IppTag.Keyword, "media-col-supported",
            "media-size", "media-source", "media-top-margin", "media-bottom-margin",
            "media-left-margin", "media-right-margin"));

        var mediaColDefault = MediaCol(a4Size, margin);
        var mediaColLetter = MediaCol(letterSize, margin);
        var mediaColLegal = MediaCol(legalSize, margin);
        g.Add(new IppAttribute(IppTag.BegCollection, "media-col-database", mediaColDefault, mediaColLetter, mediaColLegal));
        g.Add(new IppAttribute(IppTag.BegCollection, "media-col-default", mediaColDefault));
        g.Add(new IppAttribute(IppTag.BegCollection, "media-col-ready", mediaColDefault, mediaColLetter, mediaColLegal));

        g.Add(IppTag.Integer, "media-top-margin-supported", margin);
        g.Add(IppTag.Integer, "media-bottom-margin-supported", margin);
        g.Add(IppTag.Integer, "media-left-margin-supported", margin);
        g.Add(IppTag.Integer, "media-right-margin-supported", margin);

        g.Add(new IppAttribute(IppTag.Enum, "orientation-requested-supported", 3, 4, 5, 6));
        g.Add(IppTag.Enum, "orientation-requested-default", 3);
        g.Add(IppTag.Integer, "pages-per-minute", 10);
        if (p.ColorCapable)
            g.Add(IppTag.Integer, "pages-per-minute-color", 10);

        g.Add(new IppAttribute(IppTag.Resolution, "printer-resolution-supported",
            IppResolution.Dpi(300), IppResolution.Dpi(600)));
        g.Add(IppTag.Resolution, "printer-resolution-default", IppResolution.Dpi(settings.Dpi));

        g.Add(new IppAttribute(IppTag.Enum, "print-quality-supported", 3, 4, 5));
        g.Add(IppTag.Enum, "print-quality-default", 4);
        g.Add(new IppAttribute(IppTag.Keyword, "print-scaling-supported", "auto", "auto-fit", "fill", "fit", "none"));
        g.Add(IppTag.Keyword, "print-scaling-default", "none");

        g.Add(IppTag.RangeOfInteger, "copies-supported", new IppRange(1, 99));
        g.Add(IppTag.Integer, "copies-default", 1);

        g.Add(new IppAttribute(IppTag.Enum, "finishings-supported", 3));
        g.Add(new IppAttribute(IppTag.Enum, "finishings-ready", 3));
        g.Add(IppTag.Enum, "finishings-default", 3);

        g.Add(IppTag.Keyword, "job-creation-attributes-supported",
            "copies", "document-format", "finishings", "media", "media-col", "page-ranges",
            "multiple-document-handling", "orientation-requested", "print-color-mode",
            "print-quality", "print-scaling", "printer-resolution", "sides");
        g.Add(new IppAttribute(IppTag.Keyword, "which-jobs-supported", "not-completed", "completed", "all"));

        // PWG Raster capabilities used by Android/Mopria/IPP Everywhere clients.
        g.Add(new IppAttribute(IppTag.Resolution, "pwg-raster-document-resolution-supported",
            IppResolution.Dpi(300), IppResolution.Dpi(600)));
        g.Add(IppTag.Keyword, "pwg-raster-document-sheet-back", "normal");
        g.Add(new IppAttribute(IppTag.Keyword, "pwg-raster-document-type-supported", "sgray_8", "srgb_8"));

        // URF (Apple Raster) capabilities — required for AirPrint raster jobs.
        var urf = new IppAttribute(IppTag.Keyword, "urf-supported",
            "V1.4", "CP1", "RS300-600", "SRGB24", "W8", "DM1", "IS1", "OB10");
        g.Add(urf);

        g.Add(new IppAttribute(IppTag.Keyword, "identify-actions-supported", "flash", "sound"));
        g.Add(IppTag.Keyword, "identify-actions-default", "flash");
    }

    private static string DeviceIdCommand(string format) => format switch
    {
        DocumentFormatPolicy.Pdf => "PDF",
        DocumentFormatPolicy.Urf => "URF",
        DocumentFormatPolicy.PwgRaster => "PWGRaster",
        DocumentFormatPolicy.Jpeg => "JPEG",
        DocumentFormatPolicy.Png => "PNG",
        _ => format,
    };

    private static IppCollection MediaCol(IppCollection mediaSize, int margin) => new IppCollection()
        .Add(IppTag.BegCollection, "media-size", mediaSize)
        .Add(IppTag.Integer, "media-top-margin", margin)
        .Add(IppTag.Integer, "media-bottom-margin", margin)
        .Add(IppTag.Integer, "media-left-margin", margin)
        .Add(IppTag.Integer, "media-right-margin", margin)
        .Add(IppTag.Keyword, "media-source", "auto");
}
