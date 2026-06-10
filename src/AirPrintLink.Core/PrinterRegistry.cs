using AirPrintLink.Core.Models;

namespace AirPrintLink.Core;

/// <summary>
/// Thread-safe holder of the current printer set, shared by the mDNS advertiser and the IPP
/// server so both always see the same configuration.
/// </summary>
public sealed class PrinterRegistry
{
    private readonly object _gate = new();
    private List<PrinterShare> _all;

    /// <summary>Raised whenever the printer set is replaced (used to re-advertise / refresh UI).</summary>
    public event Action? Changed;

    public PrinterRegistry(IEnumerable<PrinterShare>? initial = null)
        => _all = initial?.ToList() ?? new List<PrinterShare>();

    public IReadOnlyList<PrinterShare> All
    {
        get { lock (_gate) return _all.ToList(); }
    }

    public IReadOnlyList<PrinterShare> Shared
    {
        get { lock (_gate) return _all.Where(p => p.Shared).ToList(); }
    }

    public void Replace(IEnumerable<PrinterShare> printers)
    {
        lock (_gate) _all = printers.ToList();
        Changed?.Invoke();
    }

    /// <summary>Resolves the printer addressed by an IPP request path (its <c>rp</c>).</summary>
    public PrinterShare? ResolveByPath(string path)
    {
        var rp = path.Trim('/');
        lock (_gate)
        {
            return _all.FirstOrDefault(p => RpEquals(p, rp))
                ?? _all.FirstOrDefault(p => rp.StartsWith(p.Rp.Trim('/'), StringComparison.OrdinalIgnoreCase))
                ?? _all.FirstOrDefault(p => p.Shared)
                ?? _all.FirstOrDefault();
        }

        static bool RpEquals(PrinterShare p, string rp) =>
            string.Equals(p.Rp.Trim('/'), rp, StringComparison.OrdinalIgnoreCase);
    }
}
