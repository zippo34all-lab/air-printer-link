using System.Net.NetworkInformation;
using AirPrintLink.Core;
using AirPrintLink.Core.AirPrint;
using AirPrintLink.Core.Mdns;
using AirPrintLink.Core.Models;
using AirPrintLink.Core.Net;

namespace AirPrintLink.Service;

/// <summary>
/// Advertises the shared printers over mDNS and keeps the advertisement alive over time:
/// re-advertises when the printer set, run-state, or the machine's LAN addresses change, and
/// periodically re-announces so clients (iOS expires records after ~120 s) keep listing the printer.
/// </summary>
public sealed class MdnsHostedService : IHostedService
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(60);

    private readonly AppSettings _settings;
    private readonly PrinterRegistry _registry;
    private readonly RuntimeState _state;
    private readonly ILogger<MdnsHostedService> _log;
    private readonly ILoggerFactory _loggerFactory;
    private IMdnsAdvertiser? _advertiser;

    // Serializes advertise/refresh so periodic ticks, network events and UI changes don't race on
    // the responder sockets.
    private readonly SemaphoreSlim _gate = new(1, 1);
    // Snapshot of the LAN IPv4 set we last advertised; a change means our A-records went stale.
    private HashSet<string> _lastLan = new();
    private CancellationTokenSource? _lifetime;
    private Task? _refreshLoop;
    private CancellationTokenSource? _debounce;

    public MdnsHostedService(AppSettings settings, PrinterRegistry registry, RuntimeState state,
        ILogger<MdnsHostedService> log, ILoggerFactory loggerFactory)
    {
        _settings = settings;
        _registry = registry;
        _state = state;
        _log = log;
        _loggerFactory = loggerFactory;
    }

    public async Task StartAsync(CancellationToken ct)
    {
        _advertiser = MdnsAdvertiserFactory.Create(_settings.Mdns, _loggerFactory.CreateLogger("Mdns"));
        await AdvertiseAsync(ct);

        _registry.Changed += OnChanged;
        _state.Changed += OnChanged;
        // An IP change (DHCP renew, Wi-Fi roam, sleep/wake) or a NIC coming up/down silently
        // invalidates the pinned A-records — react to it instead of waiting for the periodic tick.
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;

        _lifetime = new CancellationTokenSource();
        _refreshLoop = Task.Run(() => RefreshLoopAsync(_lifetime.Token));
    }

    /// <summary>Full (re)advertise: tears down and rebinds the responder with current addresses.</summary>
    private async Task AdvertiseAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try { await AdvertiseCoreAsync(ct); }
        finally { _gate.Release(); }
    }

    private async Task AdvertiseCoreAsync(CancellationToken ct)
    {
        IEnumerable<PrinterShare> printers = _state.Running ? _registry.Shared : Array.Empty<PrinterShare>();
        var ads = printers.Select(p => new AdvertisedPrinter(
            InstanceName: string.IsNullOrWhiteSpace(p.ShareName) ? p.Name : p.ShareName,
            Port: _settings.Port,
            Txt: AirPrintTxtBuilder.Build(p, _settings, host: null, port: _settings.Port))).ToList();

        _lastLan = CurrentLan();
        await _advertiser!.AdvertiseAsync(ads, ct);
        _log.LogInformation("[mDNS] advertising {Count} printer(s) on port {Port} via {Mechanism}",
            ads.Count, _settings.Port, _settings.Mdns);
    }

    /// <summary>Periodic keep-alive: re-advertise if our LAN addresses changed, else cheap re-announce.</summary>
    private async Task ReconcileAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var current = CurrentLan();
            if (!current.SetEquals(_lastLan))
            {
                _log.LogInformation("[mDNS] LAN addresses changed [{Old}] -> [{New}]; re-advertising",
                    Join(_lastLan), Join(current));
                await AdvertiseCoreAsync(ct);
            }
            else if (_advertiser is not null)
            {
                await _advertiser.RefreshAsync(ct);
            }
        }
        finally { _gate.Release(); }
    }

    private async Task RefreshLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(RefreshInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                try { await ReconcileAsync(ct); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { _log.LogWarning(ex, "[mDNS] periodic refresh failed"); }
            }
        }
        catch (OperationCanceledException) { /* shutting down */ }
    }

    private static HashSet<string> CurrentLan() =>
        new(NetworkInfo.LanIPv4Addresses().Select(a => a.ToString()));

    private static string Join(IEnumerable<string> addrs)
    {
        var s = string.Join(",", addrs);
        return s.Length == 0 ? "(none)" : s;
    }

    private void OnChanged() => TriggerReadvertise("printers/state changed");

    private void OnNetworkChanged(object? sender, EventArgs e) => TriggerReadvertise("network address changed");

    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e) =>
        TriggerReadvertise(e.IsAvailable ? "network available" : "network unavailable");

    private void TriggerReadvertise(string reason)
    {
        // Re-advertising rebinds the responder sockets — debounce so bursts (typing a share name,
        // an adapter renegotiating its address) collapse into a single re-advertise.
        _debounce?.Cancel();
        var cts = _debounce = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1200, cts.Token);
                await AdvertiseAsync(CancellationToken.None);
                _log.LogInformation("[mDNS] re-advertised ({Reason})", reason);
            }
            catch (OperationCanceledException) { /* superseded by a newer change */ }
            catch (Exception ex) { _log.LogError(ex, "[mDNS] re-advertise failed ({Reason})", reason); }
        });
    }

    public async Task StopAsync(CancellationToken ct)
    {
        _registry.Changed -= OnChanged;
        _state.Changed -= OnChanged;
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;

        _debounce?.Cancel();
        _lifetime?.Cancel();
        if (_refreshLoop is not null)
        {
            try { await _refreshLoop; } catch { /* best effort on shutdown */ }
        }

        if (_advertiser is not null)
        {
            await _advertiser.StopAsync(ct);
            await _advertiser.DisposeAsync();
        }
        _lifetime?.Dispose();
        _gate.Dispose();
    }
}
