using System.Net;
using AirPrintLink.Core.Net;
using Makaretu.Dns;
using Microsoft.Extensions.Logging;

namespace AirPrintLink.Core.Mdns;

/// <summary>
/// Self-contained managed mDNS responder (net-mdns / Makaretu). Binds UDP 5353 with address
/// reuse, so it coexists with Apple Bonjour and other responders already on the host.
/// </summary>
public sealed class MakaretuMdnsAdvertiser : IMdnsAdvertiser
{
    private const string IppServiceName = "_ipp._tcp";
    private const string PrinterServiceName = "_printer._tcp";
    private static readonly string[] IppSubtypes = { "_universal", "_print" };

    private readonly ILogger? _log;
    private MulticastService? _mdns;
    private ServiceDiscovery? _sd;
    private readonly List<ServiceProfile> _profiles = new();

    public MakaretuMdnsAdvertiser(ILogger? log = null) => _log = log;

    public Task AdvertiseAsync(IReadOnlyList<AdvertisedPrinter> printers, CancellationToken ct = default)
    {
        StopInternal();

        if (printers.Count == 0)
            return Task.CompletedTask;

        // Advertise only physical-LAN IPv4 addresses. Including VPN/virtual adapter addresses
        // (tun0, VirtualBox, vEthernet…) makes iOS resolve the printer to an unreachable IP and
        // show it as offline. The same filter restricts which NICs the responder binds to.
        var lanAddresses = NetworkInfo.LanIPv4Addresses();
        _mdns = lanAddresses.Count > 0
            ? new MulticastService(ifaces => ifaces.Where(NetworkInfo.IsPhysical))
            : new MulticastService(); // no physical NIC found — fall back to defaults
        _sd = new ServiceDiscovery(_mdns);
        _log?.LogInformation("[mDNS] host apl-{Machine}.local -> {Addrs}",
            Printing.WindowsPrinters.Slug(Environment.MachineName),
            lanAddresses.Count > 0 ? string.Join(", ", lanAddresses) : "(default: all interfaces)");

        // One shared, DNS-safe host name for all printers. net-mdns derives the SRV target from
        // the instance name ("Samsung SCX-3200 Series.ipp.local"), and hostnames with spaces
        // break some resolvers — replace with "apl-<machine>.local" + our A records.
        var hostLabel = "apl-" + Printing.WindowsPrinters.Slug(Environment.MachineName);
        var hostName = new DomainName(hostLabel, "local");

        foreach (var p in printers)
        {
            try
            {
                // Makaretu rejects non-ASCII on the wire — romanize names for the managed path.
                var instance = AsciiSanitizer.ToAscii(p.InstanceName);
                var profile = new ServiceProfile(instance, IppServiceName, (ushort)p.Port,
                    lanAddresses.Count > 0 ? lanAddresses : null);

                PinHost(profile, lanAddresses, hostName);
                ReplaceTxt(profile, p);
                foreach (var subtype in IppSubtypes)
                    AddSubtype(profile, subtype);

                _sd.Advertise(profile);
                _profiles.Add(profile);
                _log?.LogInformation("[mDNS] advertised {Service} / {Name} (+{Subtypes})",
                    IppServiceName, instance, string.Join(",", IppSubtypes));

                // IPP Everywhere expects the legacy flagship "_printer._tcp" service with port 0
                // to be present even though LPD is not supported.
                var printerProfile = new ServiceProfile(instance, PrinterServiceName, 0,
                    lanAddresses.Count > 0 ? lanAddresses : null);
                PinHost(printerProfile, lanAddresses, hostName);
                ReplaceTxt(printerProfile, p);
                _sd.Advertise(printerProfile);
                _profiles.Add(printerProfile);
                _log?.LogInformation("[mDNS] advertised {Service} / {Name} (port 0)", PrinterServiceName, instance);
            }
            catch (Exception ex)
            {
                _log?.LogError(ex, "[mDNS] failed to advertise {Name}", p.InstanceName);
            }
        }

        try { _mdns.Start(); }
        catch (Exception ex) { _log?.LogError(ex, "[mDNS] multicast start failed"); }

        foreach (var profile in _profiles)
        {
            try { _sd.Announce(profile); }
            catch (Exception ex) { _log?.LogWarning(ex, "[mDNS] announce failed for {Name}", profile.InstanceName); }
        }

        return Task.CompletedTask;
    }

    public Task RefreshAsync(CancellationToken ct = default)
    {
        // Re-send unsolicited announcements for the existing profiles. This keeps iOS/Android caches
        // warm without tearing down the responder, so a printer that has been advertised for days
        // does not drop off the print sheet between actual changes.
        if (_sd is null || _profiles.Count == 0)
            return Task.CompletedTask;

        foreach (var profile in _profiles)
        {
            try { _sd.Announce(profile); }
            catch (Exception ex) { _log?.LogWarning(ex, "[mDNS] refresh announce failed for {Name}", profile.InstanceName); }
        }
        _log?.LogDebug("[mDNS] refreshed {Count} announcement(s)", _profiles.Count);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct = default)
    {
        StopInternal();
        return Task.CompletedTask;
    }

    private void StopInternal()
    {
        foreach (var profile in _profiles)
        {
            try { _sd?.Unadvertise(profile); } catch { /* best effort */ }
        }
        _profiles.Clear();
        _sd?.Dispose();
        _sd = null;
        _mdns?.Stop();
        _mdns?.Dispose();
        _mdns = null;
    }

    public ValueTask DisposeAsync()
    {
        StopInternal();
        return ValueTask.CompletedTask;
    }

    private static void PinHost(ServiceProfile profile, IReadOnlyList<IPAddress> lanAddresses, DomainName hostName)
    {
        if (lanAddresses.Count == 0)
            return;

        profile.HostName = hostName;
        foreach (var srv in profile.Resources.OfType<SRVRecord>())
            srv.Target = hostName;
        profile.Resources.RemoveAll(r => r is AddressRecord);
        foreach (var ip in lanAddresses)
            profile.Resources.Add(AddressRecord.Create(hostName, ip));
    }

    private static void ReplaceTxt(ServiceProfile profile, AdvertisedPrinter p)
    {
        profile.Resources.RemoveAll(r => r is TXTRecord);
        var txt = new TXTRecord { Name = profile.FullyQualifiedName };
        foreach (var kv in p.Txt)
            txt.Strings.Add(AsciiSanitizer.ToAscii($"{kv.Key}={kv.Value}"));
        profile.Resources.Add(txt);
    }

    private static void AddSubtype(ServiceProfile profile, string subtype)
    {
        if (!profile.Subtypes.Contains(subtype))
            profile.Subtypes.Add(subtype);

        // net-mdns does not reliably emit subtype PTRs from Subtypes. Add them explicitly:
        // iOS browses "_universal._sub._ipp._tcp"; Android/IPP Everywhere browses "_print...".
        profile.Resources.Add(new PTRRecord
        {
            Name = $"{subtype}._sub.{profile.QualifiedServiceName}",
            DomainName = profile.FullyQualifiedName,
        });
    }
}
