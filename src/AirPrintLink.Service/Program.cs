using AirPrintLink.Core;
using AirPrintLink.Core.Configuration;
using AirPrintLink.Core.Ipp;
using AirPrintLink.Core.Diagnostics;
using AirPrintLink.Core.Ipc;
using AirPrintLink.Core.Jobs;
using AirPrintLink.Core.Models;
using AirPrintLink.Core.Printing;
using AirPrintLink.Service;

var builder = WebApplication.CreateBuilder(args);

// Run as a Windows service in production; a no-op when launched from a console.
builder.Host.UseWindowsService(o => o.ServiceName = "AirPrintLink");

// Machine-wide configuration (%ProgramData%\AirPrintLink\config.json).
var config = ConfigStore.Load();

// AIRPRINTLINK_PORT overrides the IPP port for local dev/testing (e.g. while Flyingbee holds 631).
if (Environment.GetEnvironmentVariable("AIRPRINTLINK_PORT") is { } s && int.TryParse(s, out var devPort))
    config.Settings.Port = devPort;

// The printer set: configured printers (persisted sharing), else the installed Windows printers,
// falling back to a demo printer only if none are installed.
var initialPrinters = config.Printers.Count > 0
    ? config.Printers
    : WindowsPrinters.Enumerate();
if (initialPrinters.Count == 0)
    initialPrinters = new List<PrinterShare> { DemoData.DemoPrinter() };

builder.Services.AddSingleton(config);
builder.Services.AddSingleton(config.Settings);
builder.Services.AddSingleton(new PrinterRegistry(initialPrinters));
builder.Services.AddSingleton<IPrintProcessor>(sp => new WindowsPrintProcessor(
    sp.GetRequiredService<AppSettings>(),
    sp.GetRequiredService<ILoggerFactory>().CreateLogger("Print")));
builder.Services.AddSingleton(sp => new JobStore(
    sp.GetRequiredService<IPrintProcessor>(),
    jobsDir: null,
    log: sp.GetRequiredService<ILoggerFactory>().CreateLogger("Jobs")));
builder.Services.AddSingleton(sp => new IppServer(
    sp.GetRequiredService<AppSettings>(),
    sp.GetRequiredService<PrinterRegistry>(),
    sp.GetRequiredService<JobStore>(),
    sp.GetRequiredService<ILoggerFactory>().CreateLogger("Ipp")));
builder.Services.AddHostedService<MdnsHostedService>();

// IPC for the tray/UI app + a log sink that surfaces our own logs in the UI event log.
var logBus = new LogBus();
builder.Logging.AddProvider(new LogBusLoggerProvider(logBus));
builder.Services.AddSingleton(logBus);
builder.Services.AddSingleton<RuntimeState>();
builder.Services.AddSingleton(sp => new IpcDispatcher(
    sp.GetRequiredService<AppConfig>(),
    sp.GetRequiredService<PrinterRegistry>(),
    sp.GetRequiredService<JobStore>(),
    sp.GetRequiredService<LogBus>(),
    sp.GetRequiredService<RuntimeState>()));
builder.Services.AddHostedService<IpcServerHostedService>();

builder.WebHost.ConfigureKestrel(k =>
{
    k.ListenAnyIP(config.Settings.Port);
    // iOS generates raster data on the fly and pauses mid-upload; the default minimum body
    // data rate (240 B/s after 5 s grace) aborts Send-Document. Print jobs can also be large.
    k.Limits.MinRequestBodyDataRate = null;
    k.Limits.MaxRequestBodySize = null;
    k.Limits.KeepAliveTimeout = TimeSpan.FromMinutes(5);
});

var app = builder.Build();

app.MapGet("/", () => Results.Text("AirPrint Link service is running.", "text/plain"));

// IPP endpoint: iOS POSTs binary IPP to the printer's resource path (e.g. /ipp/print).
app.MapPost("/{**path}", async (HttpContext ctx, IppServer ipp, string? path) =>
{
    using var ms = new MemoryStream();
    try
    {
        await ctx.Request.Body.CopyToAsync(ms, ctx.RequestAborted);
    }
    catch (Exception ex)
    {
        // Aborted/oversized upload — answer 400 instead of bubbling a 500 exception page.
        app.Logger.LogWarning("[IPP] request body read failed: {Message}", ex.Message);
        ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }
    var responseBytes = await ipp.HandleAsync(path ?? "", ms.ToArray(), ctx.Request.Host.Host, ctx.RequestAborted);
    ctx.Response.ContentType = "application/ipp";
    ctx.Response.Headers.CacheControl = "no-cache";
    // Explicit length (no chunked encoding) — keeps strict IPP clients (iOS/CUPS) happy.
    ctx.Response.ContentLength = responseBytes.Length;
    await ctx.Response.Body.WriteAsync(responseBytes, ctx.RequestAborted);
});

app.Run();
