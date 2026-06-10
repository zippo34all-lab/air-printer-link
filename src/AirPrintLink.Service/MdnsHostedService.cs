using AirPrintLink.Core;
using AirPrintLink.Core.AirPrint;
using AirPrintLink.Core.Mdns;
using AirPrintLink.Core.Models;

namespace AirPrintLink.Service;

/// <summary>Advertises the shared printers over mDNS, re-advertising when the set or run-state changes.</summary>
public sealed class MdnsHostedService : IHostedService
{
    private readonly AppSettings _settings;
    private readonly PrinterRegistry _registry;
    private readonly RuntimeState _state;
    private readonly ILogger<MdnsHostedService> _log;
    private readonly ILoggerFactory _loggerFactory;
    private IMdnsAdvertiser? _advertiser;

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
    }

    private async Task AdvertiseAsync(CancellationToken ct)
    {
        IEnumerable<PrinterShare> printers = _state.Running ? _registry.Shared : Array.Empty<PrinterShare>();
        var ads = printers.Select(p => new AdvertisedPrinter(
            InstanceName: string.IsNullOrWhiteSpace(p.ShareName) ? p.Name : p.ShareName,
            Port: _settings.Port,
            Txt: AirPrintTxtBuilder.Build(p, _settings, host: null, port: _settings.Port))).ToList();

        await _advertiser!.AdvertiseAsync(ads, ct);
        _log.LogInformation("[mDNS] advertising {Count} printer(s) on port {Port} via {Mechanism}",
            ads.Count, _settings.Port, _settings.Mdns);
    }

    private CancellationTokenSource? _readvertiseDelay;

    private async void OnChanged()
    {
        // Re-advertising tears down and rebinds the responder sockets — debounce so bursts of
        // changes (e.g. typing a share name in the UI) collapse into one re-advertise.
        _readvertiseDelay?.Cancel();
        var cts = _readvertiseDelay = new CancellationTokenSource();
        try
        {
            await Task.Delay(1200, cts.Token);
            await AdvertiseAsync(CancellationToken.None);
        }
        catch (OperationCanceledException) { /* superseded by a newer change */ }
        catch (Exception ex) { _log.LogError(ex, "[mDNS] re-advertise failed"); }
    }

    public async Task StopAsync(CancellationToken ct)
    {
        _registry.Changed -= OnChanged;
        _state.Changed -= OnChanged;
        if (_advertiser is not null)
        {
            await _advertiser.StopAsync(ct);
            await _advertiser.DisposeAsync();
        }
    }
}
