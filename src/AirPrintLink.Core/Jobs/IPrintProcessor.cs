using AirPrintLink.Core.Models;

namespace AirPrintLink.Core.Jobs;

/// <summary>
/// Renders a received document and sends it to the Windows spooler. The Ф2 build uses
/// <see cref="NullPrintProcessor"/> (accept + acknowledge only); Ф3 plugs in the real pipeline.
/// </summary>
public interface IPrintProcessor
{
    Task ProcessAsync(
        PrintJobInfo job,
        string documentPath,
        string documentFormat,
        PrinterShare printer,
        Action<PrintJobInfo> progress,
        CancellationToken ct);
}

/// <summary>Accepts jobs without printing — lets the IPP protocol flow complete during Ф2.</summary>
public sealed class NullPrintProcessor : IPrintProcessor
{
    public Task ProcessAsync(
        PrintJobInfo job,
        string documentPath,
        string documentFormat,
        PrinterShare printer,
        Action<PrintJobInfo> progress,
        CancellationToken ct)
        => Task.CompletedTask;
}
