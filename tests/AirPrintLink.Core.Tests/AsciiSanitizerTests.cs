using AirPrintLink.Core.Mdns;

namespace AirPrintLink.Core.Tests;

public class AsciiSanitizerTests
{
    [Fact]
    public void Passes_Ascii_Unchanged()
    {
        Assert.Equal("HP LaserJet M404", AsciiSanitizer.ToAscii("HP LaserJet M404"));
    }

    [Fact]
    public void Transliterates_Cyrillic()
    {
        Assert.Equal("Kabinet", AsciiSanitizer.ToAscii("Кабинет"));
        Assert.Equal("Printer", AsciiSanitizer.ToAscii("Принтер"));
    }

    [Fact]
    public void Result_Is_Always_Ascii()
    {
        foreach (var s in new[] { "Кабинет — Office", "Café résumé", "日本語", "rp=ipp/print" })
            Assert.True(AsciiSanitizer.IsAscii(AsciiSanitizer.ToAscii(s)), $"not ascii: {s}");
    }

    [Fact]
    public void Strips_Latin_Accents()
    {
        Assert.Equal("Cafe resume", AsciiSanitizer.ToAscii("Café résumé"));
    }
}
