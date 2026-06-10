using System;
using System.IO;
using AirPrintLink.Core.Configuration;
using AirPrintLink.Core.Models;

namespace AirPrintLink.Core.Tests;

public class ConfigStoreTests
{
    [Fact]
    public void Save_Then_Load_RoundTrips()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "aplink_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var cfg = new AppConfig();
            cfg.Settings.Port = 6310;
            cfg.Settings.Mdns = "Bonjour";
            cfg.Settings.Dpi = 600;
            cfg.Settings.Theme = "dark";
            cfg.Settings.Language = "en";
            cfg.Settings.Formats.Urf = false;
            cfg.Settings.Formats.PwgRaster = false;
            cfg.Settings.Formats.Png = false;
            cfg.Printers.Add(new PrinterShare
            {
                Id = "hp",
                Name = "HP LaserJet Pro M404",
                Driver = "HP · USB001",
                Shared = true,
                ShareName = "HP — Office",
                Location = "Office",
                Color = false,
                Duplex = true,
                ColorCapable = false,
                DuplexCapable = true,
                Uuid = "e9b1c2a4-7f30-4d11-9a02-1c4f5e8a6b21",
                Rp = "ipp/print",
            });

            ConfigStore.Save(cfg, tmp);
            var loaded = ConfigStore.Load(tmp);

            Assert.Equal(6310, loaded.Settings.Port);
            Assert.Equal("Bonjour", loaded.Settings.Mdns);
            Assert.Equal(600, loaded.Settings.Dpi);
            Assert.Equal("dark", loaded.Settings.Theme);
            Assert.Equal("en", loaded.Settings.Language);
            Assert.True(loaded.Settings.Formats.Urf);
            Assert.True(loaded.Settings.Formats.PwgRaster);
            Assert.False(loaded.Settings.Formats.Png);
            Assert.True(loaded.Settings.Formats.Pdf);
            Assert.Single(loaded.Printers);
            Assert.Equal("HP LaserJet Pro M404", loaded.Printers[0].Name);
            Assert.True(loaded.Printers[0].Shared);
            Assert.True(loaded.Printers[0].DuplexCapable);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    [Fact]
    public void Load_Missing_File_Returns_Defaults()
    {
        var missing = Path.Combine(Path.GetTempPath(), "aplink_missing_" + Guid.NewGuid().ToString("N") + ".json");
        var cfg = ConfigStore.Load(missing);

        Assert.Equal(631, cfg.Settings.Port);
        Assert.Equal("Managed", cfg.Settings.Mdns);
        Assert.Equal(300, cfg.Settings.Dpi);
        Assert.Equal("system", cfg.Settings.Language);
        Assert.Empty(cfg.Printers);
    }

    [Fact]
    public void Load_Normalizes_Unknown_Language_To_System()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "aplink_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var cfg = new AppConfig();
            cfg.Settings.Language = "de";
            ConfigStore.Save(cfg, tmp);

            var loaded = ConfigStore.Load(tmp);

            Assert.Equal("system", loaded.Settings.Language);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
