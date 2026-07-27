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
    private IReadOnlyList<AdvertisedPrinter> _lastPrinters = Array.Empty<AdvertisedPrinter>();

    public BonjourMdnsAdvertiser(ILogger? log = null) => _log = log;

    public Task AdvertiseAsync(IReadOnlyList<AdvertisedPrinter> printers, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var snapshot = printers.ToArray();
        StopInternal();
        _lastPrinters = snapshot;

        foreach (var p in snapshot)
        {
            ct.ThrowIfCancellationRequested();
            StartRegistration(p, "_ipp._tcp,_universal,_print", p.Port);
            // IPP Everywhere legacy flagship service. Port 0 means LPD is intentionally unsupported.
            StartRegistration(p, "_printer._tcp", 0);
        }

        return Task.CompletedTask;
    }

    public Task RefreshAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        // dns-sd keeps its registration alive for the lifetime of the child process, so normally
        // there is nothing to refresh. But if a process died (crash, network reset), the printer
        // stops being advertised — re-register the whole set in that case.
        var expectedProcesses = _lastPrinters.Count * 2;
        if (_lastPrinters.Count > 0 &&
            (_procs.Count != expectedProcesses || _procs.Any(SafeHasExited)))
        {
            _log?.LogInformation(
                "[mDNS/Bonjour] registration set unhealthy ({Running}/{Expected}) — re-registering",
                _procs.Count(p => !SafeHasExited(p)), expectedProcesses);
            return AdvertiseAsync(_lastPrinters, ct);
        }
        return Task.CompletedTask;
    }

    private static bool SafeHasExited(Process p)
    {
        try { return p.HasExited; }
        catch { return true; }
    }

    public Task StopAsync(CancellationToken ct = default)
    {
        StopInternal();
        return Task.CompletedTask;
    }

    private void StopInternal()
    {
        _lastPrinters = Array.Empty<AdvertisedPrinter>();
        foreach (var proc in _procs)
        {
            try
            {
                if (!proc.HasExited) proc.Kill(entireProcessTree: true);
            }
            catch { /* best effort */ }
            finally
            {
                try { proc.Dispose(); } catch { /* best effort */ }
            }
        }
        _procs.Clear();
    }

    public ValueTask DisposeAsync()
    {
        StopInternal();
        return ValueTask.CompletedTask;
    }

    private void StartRegistration(AdvertisedPrinter p, string regType, int port)
    {
        var psi = new ProcessStartInfo("dns-sd")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        // dns-sd -R <name> <regtype> . <port> key=val ...
        psi.ArgumentList.Add("-R");
        psi.ArgumentList.Add(p.InstanceName);
        psi.ArgumentList.Add(regType);
        psi.ArgumentList.Add(".");
        psi.ArgumentList.Add(port.ToString());
        foreach (var kv in p.Txt)
            psi.ArgumentList.Add($"{kv.Key}={kv.Value}");

        try
        {
            var proc = Process.Start(psi);
            if (proc is not null)
            {
                // A redirected stream that is never consumed eventually fills its pipe and blocks
                // dns-sd. Drain both streams for the entire child lifetime.
                try
                {
                    proc.OutputDataReceived += static (_, _) => { };
                    proc.ErrorDataReceived += static (_, _) => { };
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();
                }
                catch
                {
                    try
                    {
                        if (!proc.HasExited) proc.Kill(entireProcessTree: true);
                    }
                    catch { /* best effort */ }
                    proc.Dispose();
                    throw;
                }

                _procs.Add(proc);
                _log?.LogInformation("[mDNS/Bonjour] dns-sd -R {Name} {RegType} :{Port}",
                    p.InstanceName, regType, port);
            }
        }
        catch (Exception ex)
        {
            _log?.LogError(ex, "[mDNS/Bonjour] failed to start dns-sd for {Name} {RegType}",
                p.InstanceName, regType);
        }
    }
}
