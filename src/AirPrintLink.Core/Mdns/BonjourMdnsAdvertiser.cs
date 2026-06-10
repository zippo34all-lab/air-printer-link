using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace AirPrintLink.Core.Mdns;

/// <summary>
/// Fallback advertiser backed by Apple Bonjour: spawns one long-lived <c>dns-sd -R</c> process
/// per printer. The registration lives as long as the child process; killing it deregisters.
/// </summary>
public sealed class BonjourMdnsAdvertiser : IMdnsAdvertiser
{
    private readonly ILogger? _log;
    private readonly List<Process> _procs = new();

    public BonjourMdnsAdvertiser(ILogger? log = null) => _log = log;

    public Task AdvertiseAsync(IReadOnlyList<AdvertisedPrinter> printers, CancellationToken ct = default)
    {
        StopInternal();

        foreach (var p in printers)
        {
            var psi = new ProcessStartInfo("dns-sd")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            // dns-sd -R <name> "_ipp._tcp,_universal" . <port> key=val ...
            psi.ArgumentList.Add("-R");
            psi.ArgumentList.Add(p.InstanceName);
            psi.ArgumentList.Add("_ipp._tcp,_universal");
            psi.ArgumentList.Add(".");
            psi.ArgumentList.Add(p.Port.ToString());
            foreach (var kv in p.Txt)
                psi.ArgumentList.Add($"{kv.Key}={kv.Value}");

            try
            {
                var proc = Process.Start(psi);
                if (proc is not null)
                {
                    _procs.Add(proc);
                    _log?.LogInformation("[mDNS/Bonjour] dns-sd -R {Name} _ipp._tcp,_universal :{Port}", p.InstanceName, p.Port);
                }
            }
            catch (Exception ex)
            {
                _log?.LogError(ex, "[mDNS/Bonjour] failed to start dns-sd for {Name}", p.InstanceName);
            }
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
        foreach (var proc in _procs)
        {
            try
            {
                if (!proc.HasExited) proc.Kill(entireProcessTree: true);
                proc.Dispose();
            }
            catch { /* best effort */ }
        }
        _procs.Clear();
    }

    public ValueTask DisposeAsync()
    {
        StopInternal();
        return ValueTask.CompletedTask;
    }
}
