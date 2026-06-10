namespace AirPrintLink.Core.Mdns;

/// <summary>A single printer to advertise over mDNS as <c>_ipp._tcp</c> (+ <c>_universal</c> subtype).</summary>
public sealed record AdvertisedPrinter(
    string InstanceName,
    int Port,
    IReadOnlyList<KeyValuePair<string, string>> Txt);

/// <summary>
/// Advertises AirPrint printers over multicast DNS. Implementations: a self-contained managed
/// responder (default) and an Apple-Bonjour-backed fallback.
/// </summary>
public interface IMdnsAdvertiser : IAsyncDisposable
{
    /// <summary>Replaces the current advertisement set with <paramref name="printers"/>.</summary>
    Task AdvertiseAsync(IReadOnlyList<AdvertisedPrinter> printers, CancellationToken ct = default);

    /// <summary>Stops advertising everything.</summary>
    Task StopAsync(CancellationToken ct = default);
}
