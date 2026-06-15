namespace AirPrintLink.Core.Mdns;

/// <summary>
/// A single printer to advertise over mDNS as IPP, with AirPrint (<c>_universal</c>)
/// and IPP Everywhere/Android (<c>_print</c>) subtypes.
/// </summary>
public sealed record AdvertisedPrinter(
    string InstanceName,
    int Port,
    IReadOnlyList<KeyValuePair<string, string>> Txt);

/// <summary>
/// Advertises driverless printers over multicast DNS. Implementations: a self-contained managed
/// responder (default) and an Apple-Bonjour-backed fallback.
/// </summary>
public interface IMdnsAdvertiser : IAsyncDisposable
{
    /// <summary>Replaces the current advertisement set with <paramref name="printers"/>.</summary>
    Task AdvertiseAsync(IReadOnlyList<AdvertisedPrinter> printers, CancellationToken ct = default);

    /// <summary>
    /// Re-announces the current advertisement set without tearing down/rebinding sockets.
    /// Cheap keep-alive that refreshes client caches (iOS expires SRV/TXT/A after ~120 s) so the
    /// printer does not silently disappear when nothing has changed. No-op if nothing is advertised.
    /// </summary>
    Task RefreshAsync(CancellationToken ct = default);

    /// <summary>Stops advertising everything.</summary>
    Task StopAsync(CancellationToken ct = default);
}
