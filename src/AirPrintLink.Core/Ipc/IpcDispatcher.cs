using System.Text.Json;
using AirPrintLink.Core.Configuration;
using AirPrintLink.Core.Diagnostics;
using AirPrintLink.Core.Jobs;
using AirPrintLink.Core.Models;
using AirPrintLink.Core.Net;
using AirPrintLink.Core.Printing;

namespace AirPrintLink.Core.Ipc;

/// <summary>
/// Handles UI → service requests against the live service state. Transport-agnostic: the named-pipe
/// host calls <see cref="Handle"/> with a method + JSON params and serializes the returned object.
/// </summary>
public sealed class IpcDispatcher
{
    private readonly AppConfig _config;
    private readonly PrinterRegistry _registry;
    private readonly JobStore _jobs;
    private readonly LogBus _log;
    private readonly RuntimeState _state;

    private static readonly JsonSerializerOptions ParamOpts = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public IpcDispatcher(AppConfig config, PrinterRegistry registry, JobStore jobs, LogBus log, RuntimeState state)
    {
        _config = config;
        _registry = registry;
        _jobs = jobs;
        _log = log;
        _state = state;
    }

    public object? Handle(string method, JsonElement? prms) => method switch
    {
        IpcMethods.PrintersList => _registry.All,
        IpcMethods.PrintersRefresh => RefreshPrinters(),
        IpcMethods.PrintersUpdate => UpdatePrinter(prms),
        IpcMethods.JobsList => Jobs(),
        IpcMethods.SettingsGet => _config.Settings,
        IpcMethods.SettingsSet => SetSettings(prms),
        IpcMethods.StatusGet => Status(),
        IpcMethods.ServiceStart => SetRunning(true),
        IpcMethods.ServiceStop => SetRunning(false),
        _ => throw new InvalidOperationException($"Unknown method: {method}"),
    };

    /// <summary>Re-enumerates installed printers, preserving the user's sharing settings.</summary>
    public IReadOnlyList<PrinterShare> RefreshPrinters()
    {
        var existing = _registry.All.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
        var enumerated = WindowsPrinters.Enumerate();

        foreach (var p in enumerated)
        {
            if (existing.TryGetValue(p.Id, out var prev))
            {
                p.Shared = prev.Shared;
                p.ShareName = string.IsNullOrWhiteSpace(prev.ShareName) ? p.ShareName : prev.ShareName;
                p.Location = prev.Location;
                p.Color = prev.Color && p.ColorCapable;
                p.Duplex = prev.Duplex && p.DuplexCapable;
                p.Uuid = string.IsNullOrWhiteSpace(prev.Uuid) ? p.Uuid : prev.Uuid;
            }
        }

        _registry.Replace(enumerated);
        Persist();
        _log.Add("info", $"[printers] refreshed — {enumerated.Count} installed, {enumerated.Count(p => p.Shared)} shared");
        return _registry.All;
    }

    private PrinterShare? UpdatePrinter(JsonElement? prms)
    {
        if (prms is not { } p) return null;
        var id = p.GetProperty("id").GetString();
        var patch = p.GetProperty("patch");

        var all = _registry.All.ToList();
        var printer = all.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
        if (printer is null) return null;

        if (patch.TryGetProperty("shared", out var v)) printer.Shared = v.GetBoolean();
        if (patch.TryGetProperty("shareName", out v)) printer.ShareName = v.GetString() ?? printer.ShareName;
        if (patch.TryGetProperty("location", out v)) printer.Location = v.GetString() ?? printer.Location;
        if (patch.TryGetProperty("color", out v)) printer.Color = v.GetBoolean() && printer.ColorCapable;
        if (patch.TryGetProperty("duplex", out v)) printer.Duplex = v.GetBoolean() && printer.DuplexCapable;

        _registry.Replace(all); // raises Changed -> re-advertise
        Persist();
        _log.Add("info", $"[printers] {printer.Name}: {(printer.Shared ? "shared" : "unshared")}");
        return printer;
    }

    private AppSettings SetSettings(JsonElement? prms)
    {
        if (prms is { } p)
        {
            var s = _config.Settings;
            s.Formats ??= new AcceptedFormats();
            if (p.TryGetProperty("port", out var v) && v.ValueKind == JsonValueKind.Number) s.Port = v.GetInt32();
            if (p.TryGetProperty("mdns", out v)) s.Mdns = v.GetString() ?? s.Mdns;
            if (p.TryGetProperty("dpi", out v) && v.ValueKind == JsonValueKind.Number) s.Dpi = v.GetInt32();
            if (p.TryGetProperty("autostart", out v)) s.Autostart = v.GetBoolean();
            if (p.TryGetProperty("theme", out v)) s.Theme = v.GetString() ?? s.Theme;
            if (p.TryGetProperty("language", out v)) s.Language = NormalizeLanguage(v.GetString());
            if (p.TryGetProperty("formats", out var f) && f.ValueKind == JsonValueKind.Object)
            {
                if (f.TryGetProperty("pdf", out v)) s.Formats.Pdf = v.GetBoolean();
                if (f.TryGetProperty("urf", out v)) s.Formats.Urf = v.GetBoolean();
                if (f.TryGetProperty("pwgRaster", out v)) s.Formats.PwgRaster = v.GetBoolean();
                if (f.TryGetProperty("jpeg", out v)) s.Formats.Jpeg = v.GetBoolean();
                if (f.TryGetProperty("png", out v)) s.Formats.Png = v.GetBoolean();
            }
            s.Formats.Urf = true;
            s.Formats.PwgRaster = true;
            Persist();
            _log.Add("info", "[settings] updated");
        }
        return _config.Settings;
    }

    private static string NormalizeLanguage(string? language) =>
        string.Equals(language, "ru", StringComparison.OrdinalIgnoreCase) ? "ru" :
        string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? "en" :
        "system";

    private UiStatus SetRunning(bool running)
    {
        _state.Running = running;
        _log.Add("info", running ? "[service] sharing resumed" : "[service] sharing paused");
        return Status();
    }

    private List<UiJob> Jobs() => _jobs.List().Select(ToUiJob).ToList();

    private UiStatus Status()
    {
        var jobs = _jobs.List();
        var net = NetworkInfo.Primary();
        var shared = _registry.Shared.Count;
        var port = _config.Settings.Port;
        var today = DateTimeOffset.Now.Date;

        return new UiStatus
        {
            Running = _state.Running,
            Port = port,
            Metrics = new UiMetrics
            {
                DoneToday = jobs.Count(j => j.State == JobState.Done && j.CreatedAt.LocalDateTime.Date == today),
                Active = jobs.Count(j => j.State is JobState.Pending or JobState.Processing),
                Shared = shared,
                Total = _registry.All.Count,
            },
            Kestrel = _state.Running ? $"0.0.0.0:{port} · POST /ipp/print" : "—",
            MdnsActive = _state.Running && shared > 0,
            MdnsText = _state.Running ? $"Анонсируется · {shared} принтер." : "Не анонсируется",
            Firewall = $"TCP {port} · UDP 5353",
            NetInterface = $"{net.Name} · {net.Ip}",
            Log = _log.Recent().Select(l => new UiLogLine
            {
                Time = l.Time.ToLocalTime().ToString("HH:mm:ss"),
                Level = l.Level,
                Message = l.Message,
            }).ToList(),
        };
    }

    private static UiJob ToUiJob(PrintJobInfo j) => new()
    {
        Id = j.Id,
        Name = j.Name,
        Type = j.Type,
        Source = string.IsNullOrWhiteSpace(j.Source) ? "AirPrint" : j.Source,
        Printer = j.Printer,
        Pages = j.Pages,
        State = j.State switch
        {
            JobState.Pending => "pend",
            JobState.Processing => "proc",
            JobState.Done => "done",
            JobState.Failed => "fail",
            _ => "pend",
        },
        Progress = j.Progress,
        Error = j.Error ?? "",
        Time = RelativeTime(j.CreatedAt),
    };

    private void Persist()
    {
        _config.Printers = _registry.All.ToList();
        try { ConfigStore.Save(_config); }
        catch { /* config persistence is best-effort */ }
    }

    private static string RelativeTime(DateTimeOffset t)
    {
        var d = DateTimeOffset.Now - t;
        if (d.TotalSeconds < 10) return "сейчас";
        if (d.TotalMinutes < 1) return $"{(int)d.TotalSeconds} с назад";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes} мин назад";
        if (d.TotalHours < 24) return $"{(int)d.TotalHours} ч назад";
        return t.LocalDateTime.ToString("dd.MM HH:mm");
    }
}
