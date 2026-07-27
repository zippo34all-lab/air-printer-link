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
    private static readonly TimeSpan DebounceInterval = TimeSpan.FromMilliseconds(1200);
    private const int ResponderRestartEveryRefreshes = 10;

    private readonly AppSettings _settings;
    private readonly PrinterRegistry _registry;
    private readonly RuntimeState _state;
    private readonly ILogger<MdnsHostedService> _log;
    private readonly ILoggerFactory _loggerFactory;
    private readonly Func<string, ILogger?, IMdnsAdvertiser> _advertiserFactory;
    private readonly Func<HashSet<string>> _currentLan;
    private readonly TimeSpan _refreshInterval;
    private readonly TimeSpan _debounceInterval;
    private readonly int _restartEveryRefreshes;
    private IMdnsAdvertiser? _advertiser;

    // Serializes advertise/refresh so periodic ticks, network events and UI changes don't race on
    // the responder sockets.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _lifecycleGate = new();
    // Snapshot of the LAN IPv4 set we last advertised; a change means our A-records went stale.
    private HashSet<string> _lastLan = new();
    private int _advertisedCount;
    private int _refreshesSinceRestart;
    private CancellationTokenSource? _lifetime;
    private Task? _refreshLoop;
    private CancellationTokenSource? _debounce;
    private readonly HashSet<Task> _debounceTasks = new();
    private bool _stopping;

    public MdnsHostedService(AppSettings settings, PrinterRegistry registry, RuntimeState state,
        ILogger<MdnsHostedService> log, ILoggerFactory loggerFactory)
        : this(settings, registry, state, log, loggerFactory,
            static (mechanism, mdnsLog) => MdnsAdvertiserFactory.Create(mechanism, mdnsLog),
            CurrentLan, RefreshInterval, DebounceInterval, ResponderRestartEveryRefreshes)
    {
    }

    internal MdnsHostedService(AppSettings settings, PrinterRegistry registry, RuntimeState state,
        ILogger<MdnsHostedService> log, ILoggerFactory loggerFactory,
        Func<string, ILogger?, IMdnsAdvertiser> advertiserFactory,
        Func<HashSet<string>> currentLan,
        TimeSpan refreshInterval,
        TimeSpan debounceInterval,
        int restartEveryRefreshes)
    {
        _settings = settings;
        _registry = registry;
        _state = state;
        _log = log;
        _loggerFactory = loggerFactory;
        _advertiserFactory = advertiserFactory;
        _currentLan = currentLan;
        _refreshInterval = refreshInterval > TimeSpan.Zero
            ? refreshInterval
            : throw new ArgumentOutOfRangeException(nameof(refreshInterval));
        _debounceInterval = debounceInterval >= TimeSpan.Zero
            ? debounceInterval
            : throw new ArgumentOutOfRangeException(nameof(debounceInterval));
        _restartEveryRefreshes = restartEveryRefreshes > 0
            ? restartEveryRefreshes
            : throw new ArgumentOutOfRangeException(nameof(restartEveryRefreshes));
    }

    public async Task StartAsync(CancellationToken ct)
    {
        lock (_lifecycleGate)
        {
            _stopping = false;
            _lifetime = new CancellationTokenSource();
        }

        try
        {
            _advertiser = CreateAdvertiser();
            await AdvertiseAsync(ct);
        }
        catch
        {
            if (_advertiser is not null)
            {
                try { await StopAndDisposeAsync(_advertiser, CancellationToken.None); }
                catch (Exception ex) { _log.LogWarning(ex, "[mDNS] failed to clean up after startup failure"); }
                _advertiser = null;
            }
            _lifetime.Dispose();
            _lifetime = null;
            throw;
        }

        _registry.Changed += OnChanged;
        _state.Changed += OnChanged;
        // An IP change (DHCP renew, Wi-Fi roam, sleep/wake) or a NIC coming up/down silently
        // invalidates the pinned A-records — react to it instead of waiting for the periodic tick.
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;

        var lifetime = _lifetime;
        _refreshLoop = Task.Run(() => RefreshLoopAsync(lifetime.Token));
    }

    /// <summary>Full (re)advertise: tears down and rebinds the responder with current addresses.</summary>
    private async Task AdvertiseAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try { await AdvertiseWithRecoveryCoreAsync(ct); }
        finally { _gate.Release(); }
    }

    private async Task AdvertiseWithRecoveryCoreAsync(CancellationToken ct)
    {
        try
        {
            await AdvertiseCoreAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "[mDNS] advertise failed; recreating responder");
            await ReplaceAdvertiserCoreAsync(ct);
        }
    }

    private async Task AdvertiseCoreAsync(CancellationToken ct)
    {
        IEnumerable<PrinterShare> printers = _state.Running ? _registry.Shared : Array.Empty<PrinterShare>();
        var ads = printers.Select(p => new AdvertisedPrinter(
            InstanceName: string.IsNullOrWhiteSpace(p.ShareName) ? p.Name : p.ShareName,
            Port: _settings.Port,
            Txt: AirPrintTxtBuilder.Build(p, _settings, host: null, port: _settings.Port))).ToList();

        var currentLan = _currentLan();
        var advertiser = _advertiser
            ?? throw new InvalidOperationException("The mDNS advertiser has not been created.");
        await advertiser.AdvertiseAsync(ads, ct);

        // Only publish the snapshot after AdvertiseAsync succeeds. Otherwise the next reconcile
        // must still see the responder as unhealthy and retry a full replacement.
        _lastLan = currentLan;
        _advertisedCount = ads.Count;
        _refreshesSinceRestart = 0;
        _log.LogInformation("[mDNS] advertising {Count} printer(s) on port {Port} via {Mechanism}",
            ads.Count, _settings.Port, _settings.Mdns);
    }

    /// <summary>
    /// Periodic keep-alive. A lightweight announce refreshes client caches; a bounded full restart
    /// also repairs a Makaretu receive loop that can die silently after a transient socket error.
    /// </summary>
    private async Task ReconcileAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var current = _currentLan();
            if (_advertiser is null)
            {
                _log.LogWarning("[mDNS] advertiser is unavailable; recreating");
                await ReplaceAdvertiserCoreAsync(ct);
                return;
            }

            if (!current.SetEquals(_lastLan))
            {
                _log.LogInformation("[mDNS] LAN addresses changed [{Old}] -> [{New}]; re-advertising",
                    Join(_lastLan), Join(current));
                await AdvertiseWithRecoveryCoreAsync(ct);
            }
            else if (UsesManagedResponder &&
                _advertisedCount > 0 &&
                ++_refreshesSinceRestart >= _restartEveryRefreshes)
            {
                _log.LogInformation(
                    "[mDNS] periodically recycling responder after {Refreshes} refresh interval(s)",
                    _refreshesSinceRestart);
                await ReplaceAdvertiserCoreAsync(ct);
            }
            else
            {
                try
                {
                    await _advertiser.RefreshAsync(ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _log.LogWarning(ex, "[mDNS] refresh failed; recreating responder");
                    await ReplaceAdvertiserCoreAsync(ct);
                }
            }
        }
        finally { _gate.Release(); }
    }

    internal Task ReconcileOnceAsync(CancellationToken ct = default) => ReconcileAsync(ct);

    private async Task ReplaceAdvertiserCoreAsync(CancellationToken ct)
    {
        var previous = _advertiser;
        _advertiser = null;
        if (previous is not null)
        {
            try { await StopAndDisposeAsync(previous, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { _log.LogWarning(ex, "[mDNS] failed to dispose old responder"); }
        }

        var replacement = CreateAdvertiser();
        _advertiser = replacement;
        try
        {
            await AdvertiseCoreAsync(ct);
        }
        catch
        {
            _advertiser = null;
            try { await StopAndDisposeAsync(replacement, CancellationToken.None); }
            catch (Exception ex) { _log.LogWarning(ex, "[mDNS] failed to dispose replacement responder"); }
            throw;
        }
    }

    private IMdnsAdvertiser CreateAdvertiser() =>
        _advertiserFactory(_settings.Mdns, _loggerFactory.CreateLogger("Mdns"));

    private bool UsesManagedResponder =>
        !string.Equals(_settings.Mdns, MdnsAdvertiserFactory.Bonjour, StringComparison.OrdinalIgnoreCase);

    private async Task RefreshLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(_refreshInterval);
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
        CancellationTokenSource? previous;
        CancellationTokenSource cts;
        lock (_lifecycleGate)
        {
            if (_stopping || _lifetime is null)
                return;

            previous = _debounce;
            cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            _debounce = cts;
            var task = RunDebouncedReadvertiseAsync(reason, cts);
            _debounceTasks.Add(task);
            _ = task.ContinueWith(completed =>
            {
                lock (_lifecycleGate)
                    _debounceTasks.Remove(completed);
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        try { previous?.Cancel(); }
        catch (ObjectDisposedException) { /* its task completed between the lock and cancellation */ }
    }

    private async Task RunDebouncedReadvertiseAsync(string reason, CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(_debounceInterval, cts.Token);
            await AdvertiseAsync(cts.Token);
            _log.LogInformation("[mDNS] re-advertised ({Reason})", reason);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            /* superseded by a newer change or shutting down */
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "[mDNS] re-advertise failed ({Reason})", reason);
        }
        finally
        {
            lock (_lifecycleGate)
            {
                if (ReferenceEquals(_debounce, cts))
                    _debounce = null;
            }
            cts.Dispose();
        }
    }

    public async Task StopAsync(CancellationToken ct)
    {
        lock (_lifecycleGate)
            _stopping = true;

        _registry.Changed -= OnChanged;
        _state.Changed -= OnChanged;
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;

        CancellationTokenSource? debounce;
        CancellationTokenSource? lifetime;
        Task[] debounceTasks;
        Task? refreshLoop;
        lock (_lifecycleGate)
        {
            debounce = _debounce;
            debounceTasks = _debounceTasks.ToArray();
            lifetime = _lifetime;
            refreshLoop = _refreshLoop;
        }

        try { debounce?.Cancel(); } catch (ObjectDisposedException) { /* already completed */ }
        lifetime?.Cancel();

        if (debounceTasks.Length > 0)
        {
            try { await Task.WhenAll(debounceTasks); } catch { /* best effort on shutdown */ }
        }
        if (refreshLoop is not null)
        {
            try { await refreshLoop; } catch { /* best effort on shutdown */ }
        }

        // A debounce task may already have passed its delay when shutdown begins. Waiting above
        // and then taking the same gate guarantees it cannot advertise again after disposal.
        try
        {
            await _gate.WaitAsync(CancellationToken.None);
            try
            {
                var advertiser = _advertiser;
                _advertiser = null;
                if (advertiser is not null)
                    await StopAndDisposeAsync(advertiser, ct);
            }
            finally
            {
                _gate.Release();
            }
        }
        finally
        {
            lifetime?.Dispose();
            lock (_lifecycleGate)
            {
                _lifetime = null;
                _refreshLoop = null;
                _debounce = null;
                _debounceTasks.Clear();
            }
        }
    }

    private static async Task StopAndDisposeAsync(IMdnsAdvertiser advertiser, CancellationToken ct)
    {
        try
        {
            await advertiser.StopAsync(ct);
        }
        finally
        {
            await advertiser.DisposeAsync();
        }
    }
}
