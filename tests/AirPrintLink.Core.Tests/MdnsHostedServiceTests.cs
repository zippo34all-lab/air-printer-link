using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using AirPrintLink.Core.Mdns;
using AirPrintLink.Core.Models;
using AirPrintLink.Service;
using Makaretu.Dns;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AirPrintLink.Core.Tests;

public sealed class MdnsHostedServiceTests
{
    [Fact]
    public async Task ReconcilePeriodicallyReplacesResponder()
    {
        var advertisers = new List<RecordingAdvertiser>();
        var service = CreateService(advertisers, restartEveryRefreshes: 2);

        await service.StartAsync(CancellationToken.None);
        await service.ReconcileOnceAsync();

        var first = Assert.Single(advertisers);
        Assert.Equal(1, first.AdvertiseCalls);
        Assert.Equal(1, first.RefreshCalls);

        await service.ReconcileOnceAsync();

        Assert.Equal(2, advertisers.Count);
        Assert.Equal(1, first.StopCalls);
        Assert.Equal(1, first.DisposeCalls);
        Assert.Equal(1, advertisers[1].AdvertiseCalls);
        Assert.Single(advertisers[1].LastPrinters);

        await service.StopAsync(CancellationToken.None);
        Assert.Equal(1, advertisers[1].StopCalls);
        Assert.Equal(1, advertisers[1].DisposeCalls);
    }

    [Fact]
    public async Task RefreshFailureImmediatelyReplacesResponder()
    {
        var advertisers = new List<RecordingAdvertiser>();
        var service = CreateService(advertisers, restartEveryRefreshes: 10,
            configure: (advertiser, index) => advertiser.ThrowOnRefresh = index == 0);

        await service.StartAsync(CancellationToken.None);
        await service.ReconcileOnceAsync();

        Assert.Equal(2, advertisers.Count);
        Assert.Equal(1, advertisers[0].RefreshCalls);
        Assert.Equal(1, advertisers[0].StopCalls);
        Assert.Equal(1, advertisers[0].DisposeCalls);
        Assert.Equal(1, advertisers[1].AdvertiseCalls);

        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task BonjourUsesProcessHealthCheckWithoutPeriodicChurn()
    {
        var advertisers = new List<RecordingAdvertiser>();
        var service = CreateService(advertisers, restartEveryRefreshes: 1,
            mechanism: MdnsAdvertiserFactory.Bonjour);

        await service.StartAsync(CancellationToken.None);
        await service.ReconcileOnceAsync();
        await service.ReconcileOnceAsync();

        var advertiser = Assert.Single(advertisers);
        Assert.Equal(2, advertiser.RefreshCalls);
        Assert.Equal(0, advertiser.StopCalls);

        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task AdvertiseFailureIsRetriedWithFreshResponder()
    {
        var advertisers = new List<RecordingAdvertiser>();
        var service = CreateService(advertisers, restartEveryRefreshes: 10,
            configure: (advertiser, index) => advertiser.ThrowOnAdvertise = index == 0);

        await service.StartAsync(CancellationToken.None);

        Assert.Equal(2, advertisers.Count);
        Assert.Equal(1, advertisers[0].AdvertiseCalls);
        Assert.Equal(1, advertisers[0].StopCalls);
        Assert.Equal(1, advertisers[0].DisposeCalls);
        Assert.Equal(1, advertisers[1].AdvertiseCalls);

        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task StopCancelsPendingDebounceAndPreventsLaterAdvertise()
    {
        var advertisers = new List<RecordingAdvertiser>();
        var registry = new PrinterRegistry(new[] { DemoData.DemoPrinter() });
        var service = CreateService(advertisers, restartEveryRefreshes: 10, registry: registry,
            debounceInterval: TimeSpan.FromMilliseconds(100));

        await service.StartAsync(CancellationToken.None);
        registry.Replace(new[] { DemoData.DemoPrinter() });

        await service.StopAsync(CancellationToken.None);
        await Task.Delay(150);
        registry.Replace(new[] { DemoData.DemoPrinter() });
        await Task.Delay(150);

        var advertiser = Assert.Single(advertisers);
        Assert.Equal(1, advertiser.AdvertiseCalls);
        Assert.Equal(1, advertiser.StopCalls);
        Assert.Equal(1, advertiser.DisposeCalls);
    }

    [Fact]
    public async Task StopAwaitsSupersededDebounceAlreadyInsideAdvertiser()
    {
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var advertisers = new List<RecordingAdvertiser>();
        var registry = new PrinterRegistry(new[] { DemoData.DemoPrinter() });
        var service = CreateService(advertisers, restartEveryRefreshes: 10, registry: registry,
            debounceInterval: TimeSpan.Zero,
            configure: (advertiser, _) => advertiser.AdvertiseBehavior = async (call, _) =>
            {
                if (call != 2)
                    return;
                entered.TrySetResult(true);
                await release.Task;
            });

        await service.StartAsync(CancellationToken.None);
        registry.Replace(new[] { DemoData.DemoPrinter() });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(1));

        // Supersede the already-running debounce. Stop must still track and await the old task,
        // even though it is no longer the current debounce generation.
        registry.Replace(new[] { DemoData.DemoPrinter() });
        var stop = service.StopAsync(CancellationToken.None);
        await Task.Delay(50);
        Assert.False(stop.IsCompleted);

        release.TrySetResult(true);
        await stop.WaitAsync(TimeSpan.FromSeconds(1));

        var advertiser = Assert.Single(advertisers);
        Assert.Equal(2, advertiser.AdvertiseCalls);
        Assert.Equal(1, advertiser.StopCalls);
        Assert.Equal(1, advertiser.DisposeCalls);
    }

    [Fact]
    public void MakaretuPrivateResourcesCanBeDetachedAndDisposed()
    {
        var weak = SubscribeDetachAndReleaseMakaretu();

        for (var i = 0; i < 5 && weak.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        Assert.False(weak.IsAlive);
    }

    private static MdnsHostedService CreateService(
        List<RecordingAdvertiser> advertisers,
        int restartEveryRefreshes,
        Action<RecordingAdvertiser, int>? configure = null,
        PrinterRegistry? registry = null,
        TimeSpan? debounceInterval = null,
        string mechanism = MdnsAdvertiserFactory.Managed)
    {
        IMdnsAdvertiser Factory(string _, ILogger? __)
        {
            var advertiser = new RecordingAdvertiser();
            configure?.Invoke(advertiser, advertisers.Count);
            advertisers.Add(advertiser);
            return advertiser;
        }

        return new MdnsHostedService(
            new AppSettings { Port = 631, Mdns = mechanism },
            registry ?? new PrinterRegistry(new[] { DemoData.DemoPrinter() }),
            new RuntimeState(),
            NullLogger<MdnsHostedService>.Instance,
            NullLoggerFactory.Instance,
            Factory,
            static () => new HashSet<string> { "192.168.1.10" },
            TimeSpan.FromDays(1),
            debounceInterval ?? TimeSpan.FromMilliseconds(10),
            restartEveryRefreshes);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference SubscribeDetachAndReleaseMakaretu()
    {
        var mdns = new MulticastService();
        var method = typeof(MulticastService).GetMethod(
            "OnNetworkAddressChanged", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);

        var handler = (NetworkAddressChangedEventHandler)method.CreateDelegate(
            typeof(NetworkAddressChangedEventHandler), mdns);
        NetworkChange.NetworkAddressChanged += handler;

        Assert.True(MakaretuMdnsAdvertiser.TryDetachMakaretuNetworkChangeHandler(
            mdns, out var failure), failure?.ToString());

        var unicastClients = new[] { "unicastClientIp4", "unicastClientIp6" }
            .Select(name => typeof(MulticastService)
                .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(mdns))
            .OfType<UdpClient>()
            .ToArray();
        Assert.Equal(2, unicastClients.Length);
        Assert.True(MakaretuMdnsAdvertiser.TryDisposeMakaretuUnicastClients(
            mdns, out failure), failure?.ToString());
        Assert.All(unicastClients, client => Assert.Null(client.Client));

        var weak = new WeakReference(mdns);
        mdns.Dispose();
        return weak;
    }

    private sealed class RecordingAdvertiser : IMdnsAdvertiser
    {
        public int AdvertiseCalls { get; private set; }
        public int RefreshCalls { get; private set; }
        public int StopCalls { get; private set; }
        public int DisposeCalls { get; private set; }
        public bool ThrowOnAdvertise { get; set; }
        public bool ThrowOnRefresh { get; set; }
        public Func<int, CancellationToken, Task>? AdvertiseBehavior { get; set; }
        public IReadOnlyList<AdvertisedPrinter> LastPrinters { get; private set; } =
            Array.Empty<AdvertisedPrinter>();

        public async Task AdvertiseAsync(
            IReadOnlyList<AdvertisedPrinter> printers, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            AdvertiseCalls++;
            if (ThrowOnAdvertise)
                throw new IOException("simulated advertise failure");

            LastPrinters = printers.ToArray();
            if (AdvertiseBehavior is not null)
                await AdvertiseBehavior(AdvertiseCalls, ct);
        }

        public Task RefreshAsync(CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            RefreshCalls++;
            if (ThrowOnRefresh)
                throw new IOException("simulated refresh failure");
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            StopCalls++;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            DisposeCalls++;
            return ValueTask.CompletedTask;
        }
    }
}
