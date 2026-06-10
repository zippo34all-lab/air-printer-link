using System.Globalization;
using System.Text;

namespace AirPrintLink.Core.Mdns;

/// <summary>
/// Transliterates strings to ASCII for the managed mDNS path. The Makaretu wire writer rejects
/// non-ASCII in DNS-SD records, so Cyrillic (and accented Latin) names are romanized here.
/// The Bonjour advertiser path keeps full UTF-8 and needs no sanitizing.
/// </summary>
public static class AsciiSanitizer
{
    private static readonly Dictionary<char, string> Cyrillic = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ё'] = "e",
        ['ж'] = "zh", ['з'] = "z", ['и'] = "i", ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m",
        ['н'] = "n", ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t", ['у'] = "u",
        ['ф'] = "f", ['х'] = "kh", ['ц'] = "ts", ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "sch",
        ['ъ'] = "", ['ы'] = "y", ['ь'] = "", ['э'] = "e", ['ю'] = "yu", ['я'] = "ya",
    };

    public static bool IsAscii(string s)
    {
        foreach (var c in s)
            if (c > 0x7F) return false;
        return true;
    }

    public static string ToAscii(string input)
    {
        if (IsAscii(input))
            return input;

        var sb = new StringBuilder(input.Length);
        // Decompose so accented Latin (é, ü, …) splits into base char + combining mark we can drop.
        foreach (var ch in input.Normalize(NormalizationForm.FormD))
        {
            if (ch <= 0x7F)
            {
                sb.Append(ch);
                continue;
            }
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
                continue;

            var lower = char.ToLowerInvariant(ch);
            if (Cyrillic.TryGetValue(lower, out var mapped))
            {
                if (mapped.Length > 0)
                    sb.Append(char.IsUpper(ch) ? Capitalize(mapped) : mapped);
            }
            else
            {
                sb.Append('_');
            }
        }

        var result = sb.ToString().Trim();
        return result.Length == 0 ? "Printer" : result;
    }

    private static string Capitalize(string s) =>
        s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
