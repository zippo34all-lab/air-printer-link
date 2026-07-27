using AirPrintLink.Core;
using AirPrintLink.Core.Configuration;
using AirPrintLink.Core.Ipp;
using AirPrintLink.Core.Diagnostics;
using AirPrintLink.Core.Ipc;
using AirPrintLink.Core.Jobs;
using AirPrintLink.Core.Models;
using AirPrintLink.Core.Printing;
using AirPrintLink.Service;

const long MaxIppRequestBytes = 512L * 1024 * 1024;
const long LargeIppRequestBytes = 1024L * 1024;

var builder = WebApplication.CreateBuilder(args);
var largeUploadGate = new SemaphoreSlim(1, 1);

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
    k.Limits.MaxRequestBodySize = MaxIppRequestBytes;
    k.Limits.KeepAliveTimeout = TimeSpan.FromMinutes(5);
});

var app = builder.Build();

app.MapGet("/", () => Results.Text("AirPrint Link service is running.", "text/plain"));

// IPP endpoint: iOS POSTs binary IPP to the printer's resource path (e.g. /ipp/print).
app.MapPost("/{**path}", async (HttpContext ctx, IppServer ipp, string? path) =>
{
    var serializeUpload = ctx.Request.ContentLength is null or > LargeIppRequestBytes;
    var gateTaken = false;
    byte[] body;
    byte[] responseBytes;
    try
    {
        if (serializeUpload)
        {
            await largeUploadGate.WaitAsync(ctx.RequestAborted);
            gateTaken = true;
        }

        body = await ReadRequestBodyAsync(ctx.Request, MaxIppRequestBytes, ctx.RequestAborted);
        // Keep the admission slot until HandleAsync has persisted the document. This prevents a
        // second large upload from allocating while the first request body is still live.
        responseBytes = await ipp.HandleAsync(path ?? "", body, ctx.Request.Host.Host, ctx.RequestAborted);
        body = null!; // release the potentially large array before admitting the next upload
    }
    catch (IppRequestTooLargeException ex)
    {
        app.Logger.LogWarning("[IPP] rejected oversized request body: {Bytes} bytes", ex.ObservedBytes);
        ctx.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        return;
    }
    catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
    {
        app.Logger.LogWarning("[IPP] Kestrel rejected an oversized request body");
        ctx.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        return;
    }
    catch (Exception ex)
    {
        // Aborted/oversized upload — answer 400 instead of bubbling a 500 exception page.
        app.Logger.LogWarning("[IPP] request body read failed: {Message}", ex.Message);
        ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }
    finally
    {
        if (gateTaken)
            largeUploadGate.Release();
    }

    ctx.Response.ContentType = "application/ipp";
    ctx.Response.Headers.CacheControl = "no-cache";
    // Explicit length (no chunked encoding) — keeps strict IPP clients (iOS/CUPS) happy.
    ctx.Response.ContentLength = responseBytes.Length;
    await ctx.Response.Body.WriteAsync(responseBytes, ctx.RequestAborted);
});

app.Run();

static async Task<byte[]> ReadRequestBodyAsync(HttpRequest request, long maxBytes, CancellationToken ct)
{
    if (request.ContentLength is long contentLength)
    {
        if (contentLength > maxBytes || contentLength > int.MaxValue)
            throw new IppRequestTooLargeException(contentLength);

        var body = GC.AllocateUninitializedArray<byte>((int)contentLength);
        await request.Body.ReadExactlyAsync(body, ct);
        return body;
    }

    // Chunked IPP uploads are uncommon, but still keep them bounded without MemoryStream's growth
    // buffer plus ToArray duplicate. A delete-on-close temporary file lets us allocate exactly once
    // after the final length is known.
    var tempPath = Path.Combine(Path.GetTempPath(), $"AirPrintLink-request-{Guid.NewGuid():N}.tmp");
    await using var temp = new FileStream(
        tempPath,
        FileMode.CreateNew,
        FileAccess.ReadWrite,
        FileShare.None,
        bufferSize: 64 * 1024,
        FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.DeleteOnClose);
    var buffer = new byte[64 * 1024];
    long total = 0;
    while (true)
    {
        var read = await request.Body.ReadAsync(buffer, ct);
        if (read == 0)
            break;
        total += read;
        if (total > maxBytes || total > int.MaxValue)
            throw new IppRequestTooLargeException(total);
        await temp.WriteAsync(buffer.AsMemory(0, read), ct);
    }

    var result = GC.AllocateUninitializedArray<byte>((int)total);
    temp.Position = 0;
    await temp.ReadExactlyAsync(result, ct);
    return result;
}

sealed class IppRequestTooLargeException(long observedBytes) : Exception
{
    public long ObservedBytes { get; } = observedBytes;
}
