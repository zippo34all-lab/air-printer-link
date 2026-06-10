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
    private const string ServiceName = "_ipp._tcp";
    private const string Subtype = "_universal";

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
                var profile = new ServiceProfile(instance, ServiceName, (ushort)p.Port,
                    lanAddresses.Count > 0 ? lanAddresses : null);

                if (lanAddresses.Count > 0)
                {
                    profile.HostName = hostName;
                    foreach (var srv in profile.Resources.OfType<SRVRecord>())
                        srv.Target = hostName;
                    profile.Resources.RemoveAll(r => r is AddressRecord);
                    foreach (var ip in lanAddresses)
                        profile.Resources.Add(AddressRecord.Create(hostName, ip));
                }

                // Replace the profile's auto-generated TXT with our exact, ordered AirPrint set.
                profile.Resources.RemoveAll(r => r is TXTRecord);
                var txt = new TXTRecord { Name = profile.FullyQualifiedName };
                foreach (var kv in p.Txt)
                    txt.Strings.Add(AsciiSanitizer.ToAscii($"{kv.Key}={kv.Value}"));
                profile.Resources.Add(txt);

                if (!profile.Subtypes.Contains(Subtype))
                    profile.Subtypes.Add(Subtype);

                // net-mdns does not reliably emit the subtype PTR from Subtypes, yet
                // "_universal._sub._ipp._tcp" is exactly what iOS browses for. Add it explicitly.
                profile.Resources.Add(new PTRRecord
                {
                    Name = $"{Subtype}._sub.{profile.QualifiedServiceName}",
                    DomainName = profile.FullyQualifiedName,
                });

                _sd.Advertise(profile);
                _profiles.Add(profile);
                _log?.LogInformation("[mDNS] advertised {Service} / {Name} (+{Subtype})", ServiceName, instance, Subtype);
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
}
