using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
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
    private static readonly MethodInfo? MakaretuNetworkChangedMethod = typeof(MulticastService)
        .GetMethod("OnNetworkAddressChanged", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? MakaretuClientField = typeof(MulticastService)
        .GetField("client", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? MakaretuUnicastClientIp4Field = typeof(MulticastService)
        .GetField("unicastClientIp4", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? MakaretuUnicastClientIp6Field = typeof(MulticastService)
        .GetField("unicastClientIp6", BindingFlags.Instance | BindingFlags.NonPublic);
    private static int _reflectionWarningLogged;

    private readonly ILogger? _log;
    private MulticastService? _mdns;
    private ServiceDiscovery? _sd;
    private readonly List<ServiceProfile> _profiles = new();

    public MakaretuMdnsAdvertiser(ILogger? log = null) => _log = log;

    public Task AdvertiseAsync(IReadOnlyList<AdvertisedPrinter> printers, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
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

        List<Exception>? profileFailures = null;
        foreach (var p in printers)
        {
            ct.ThrowIfCancellationRequested();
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
                (profileFailures ??= new()).Add(ex);
            }
        }

        var expectedProfiles = printers.Count * 2;
        if (profileFailures is not null || _profiles.Count != expectedProfiles)
        {
            var failures = profileFailures ?? new List<Exception>();
            if (_profiles.Count != expectedProfiles)
            {
                failures.Add(new InvalidOperationException(
                    $"Created {_profiles.Count} of {expectedProfiles} required DNS-SD profiles."));
            }
            StopInternal();
            throw new AggregateException("Failed to build the complete mDNS advertisement set.", failures);
        }

        var mdns = _mdns;
        try
        {
            mdns.Start();

            // Makaretu 0.27.0 catches socket setup failures inside Start(), leaving its private
            // client null and making every later Announce a silent no-op. Detect that state so the
            // hosted-service recovery loop can replace the responder instead of reporting success.
            if (MakaretuClientField is not null && MakaretuClientField.GetValue(mdns) is null)
                throw new InvalidOperationException("Makaretu multicast sockets were not created.");
        }
        catch (Exception ex)
        {
            _log?.LogError(ex, "[mDNS] multicast start failed");
            DetachMakaretuNetworkChangeHandler(mdns);
            StopInternal();
            throw;
        }

        // Makaretu 0.27.0 subscribes every MulticastService to this static event in Start(), but
        // never unsubscribes in Stop()/Dispose(). Re-advertising would therefore root every old
        // responder forever and a later NIC change could even resurrect its disposed sockets.
        // MdnsHostedService already owns network-change handling, so detach the library handler.
        DetachMakaretuNetworkChangeHandler(mdns);

        foreach (var profile in _profiles)
        {
            ct.ThrowIfCancellationRequested();
            try { _sd.Announce(profile); }
            catch (Exception ex) { _log?.LogWarning(ex, "[mDNS] announce failed for {Name}", profile.InstanceName); }
        }

        return Task.CompletedTask;
    }

    public Task RefreshAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        // Re-send unsolicited announcements for the existing profiles. This keeps iOS/Android caches
        // warm without tearing down the responder, so a printer that has been advertised for days
        // does not drop off the print sheet between actual changes.
        if (_sd is null || _profiles.Count == 0)
            return Task.CompletedTask;

        List<Exception>? failures = null;
        foreach (var profile in _profiles)
        {
            ct.ThrowIfCancellationRequested();
            try { _sd.Announce(profile); }
            catch (Exception ex)
            {
                _log?.LogWarning(ex, "[mDNS] refresh announce failed for {Name}", profile.InstanceName);
                (failures ??= new()).Add(ex);
            }
        }
        if (failures is not null)
            throw new AggregateException("One or more mDNS refresh announcements failed.", failures);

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
        var sd = _sd;
        var mdns = _mdns;
        _sd = null;
        _mdns = null;

        foreach (var profile in _profiles)
        {
            try { sd?.Unadvertise(profile); } catch { /* best effort */ }
        }
        _profiles.Clear();

        try { sd?.Dispose(); } catch { /* best effort */ }
        if (mdns is not null)
        {
            // Defensive repeat in case Start() subscribed after a partial failure.
            DetachMakaretuNetworkChangeHandler(mdns);
            try { mdns.Stop(); } catch { /* best effort */ }
            DisposeMakaretuUnicastClients(mdns);
            try { mdns.Dispose(); } catch { /* best effort */ }
        }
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

    private void DetachMakaretuNetworkChangeHandler(MulticastService mdns)
    {
        Exception? failure = null;
        if (TryDetachMakaretuNetworkChangeHandler(mdns, out failure))
            return;

        // The workaround is tied to the pinned 0.27.0 dependency. If that package changes,
        // keep advertising and emit one actionable warning rather than failing the service.
        if (Interlocked.Exchange(ref _reflectionWarningLogged, 1) == 0)
        {
            _log?.LogWarning(failure,
                "[mDNS] could not detach Makaretu's network-change handler; old responders may be retained");
        }
    }

    internal static bool TryDetachMakaretuNetworkChangeHandler(
        MulticastService mdns, out Exception? failure)
    {
        try
        {
            if (MakaretuNetworkChangedMethod is null)
                throw new MissingMethodException(typeof(MulticastService).FullName, "OnNetworkAddressChanged");

            var handler = (NetworkAddressChangedEventHandler)MakaretuNetworkChangedMethod.CreateDelegate(
                typeof(NetworkAddressChangedEventHandler), mdns);
            NetworkChange.NetworkAddressChanged -= handler;
            failure = null;
            return true;
        }
        catch (Exception ex)
        {
            failure = ex;
            return false;
        }
    }

    private void DisposeMakaretuUnicastClients(MulticastService mdns)
    {
        Exception? failure = null;
        if (TryDisposeMakaretuUnicastClients(mdns, out failure))
            return;

        if (Interlocked.Exchange(ref _reflectionWarningLogged, 1) == 0)
        {
            _log?.LogWarning(failure,
                "[mDNS] could not close Makaretu's unicast sockets; responder handles may be retained");
        }
    }

    internal static bool TryDisposeMakaretuUnicastClients(
        MulticastService mdns, out Exception? failure)
    {
        var failures = new List<Exception>();
        foreach (var field in new[] { MakaretuUnicastClientIp4Field, MakaretuUnicastClientIp6Field })
        {
            if (field is null)
            {
                failures.Add(new MissingFieldException(
                    typeof(MulticastService).FullName, "unicastClientIp4/unicastClientIp6"));
                continue;
            }

            try
            {
                if (field.GetValue(mdns) is UdpClient client)
                    client.Dispose();
                field.SetValue(mdns, null);
            }
            catch (Exception ex)
            {
                failures.Add(ex);
            }
        }

        if (failures.Count == 0)
        {
            failure = null;
            return true;
        }

        failure = new AggregateException("Failed to dispose Makaretu unicast sockets.", failures);
        return false;
    }
}
