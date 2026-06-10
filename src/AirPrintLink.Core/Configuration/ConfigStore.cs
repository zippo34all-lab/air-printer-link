using System.Text.Json;
using System.Text.Json.Serialization;
using AirPrintLink.Core.Models;

namespace AirPrintLink.Core.Configuration;

/// <summary>Loads/saves <see cref="AppConfig"/> as JSON under %ProgramData%\AirPrintLink.</summary>
public static class ConfigStore
{
    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "AirPrintLink");

    public static string DefaultPath => Path.Combine(DefaultDirectory, "config.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>Loads config from <paramref name="path"/> (or the default), returning defaults on any failure.</summary>
    public static AppConfig Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path))
            {
                var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path), JsonOpts);
                if (cfg is not null)
                {
                    Normalize(cfg);
                    return cfg;
                }
            }
        }
        catch
        {
            // Corrupt/unreadable config must never crash the service — fall back to defaults.
        }
        return new AppConfig();
    }

    /// <summary>Atomically writes config to <paramref name="path"/> (or the default).</summary>
    public static void Save(AppConfig config, string? path = null)
    {
        Normalize(config);
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(config, JsonOpts));
        File.Move(tmp, path, overwrite: true);
    }

    private static void Normalize(AppConfig config)
    {
        config.Settings ??= new AppSettings();
        config.Settings.Formats ??= new AcceptedFormats();
        config.Settings.Formats.Urf = true;
        config.Settings.Formats.PwgRaster = true;
        config.Settings.Language = NormalizeLanguage(config.Settings.Language);
    }

    private static string NormalizeLanguage(string? language) =>
        string.Equals(language, "ru", StringComparison.OrdinalIgnoreCase) ? "ru" :
        string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? "en" :
        "system";
}
