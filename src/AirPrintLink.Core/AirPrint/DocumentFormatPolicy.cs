using AirPrintLink.Core.Models;

namespace AirPrintLink.Core.AirPrint;

/// <summary>Single source of truth for document formats advertised to, and accepted from, AirPrint clients.</summary>
public static class DocumentFormatPolicy
{
    public const string Pdf = "application/pdf";
    public const string Urf = "image/urf";
    public const string Jpeg = "image/jpeg";
    public const string Png = "image/png";

    /// <summary>URF stays mandatory because iOS uses it as an AirPrint capability signal.</summary>
    public static IReadOnlyList<string> Advertised(AppSettings settings)
    {
        var formats = FormatsOf(settings);
        var result = new List<string>();
        if (formats.Pdf) result.Add(Pdf);
        result.Add(Urf);
        if (formats.Jpeg) result.Add(Jpeg);
        if (formats.Png) result.Add(Png);
        return result;
    }

    public static string Default(AppSettings settings) =>
        FormatsOf(settings).Pdf ? Pdf : Urf;

    public static bool IsAccepted(string? documentFormat, AppSettings settings)
    {
        var formats = FormatsOf(settings);
        var format = Normalize(documentFormat);
        if (string.IsNullOrEmpty(format))
            format = Pdf;

        return format switch
        {
            Pdf => formats.Pdf,
            Urf => true,
            Jpeg => formats.Jpeg,
            Png => formats.Png,
            _ => false,
        };
    }

    public static string Normalize(string? documentFormat)
    {
        if (string.IsNullOrWhiteSpace(documentFormat))
            return "";

        var format = documentFormat.Trim().ToLowerInvariant();
        var semi = format.IndexOf(';');
        if (semi >= 0)
            format = format[..semi].Trim();

        return format switch
        {
            "image/jpg" => Jpeg,
            _ => format,
        };
    }

    private static AcceptedFormats FormatsOf(AppSettings settings) =>
        settings.Formats ?? new AcceptedFormats();
}
