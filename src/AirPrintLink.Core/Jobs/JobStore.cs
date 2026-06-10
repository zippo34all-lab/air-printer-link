using System.Collections.Concurrent;
using AirPrintLink.Core.Models;
using Microsoft.Extensions.Logging;

namespace AirPrintLink.Core.Jobs;

/// <summary>In-memory job registry that persists incoming documents and drives them through the processor.</summary>
public sealed class JobStore
{
    private readonly IPrintProcessor _processor;
    private readonly ILogger? _log;
    private readonly string _jobsDir;
    private readonly ConcurrentDictionary<int, PrintJobInfo> _jobs = new();
    private readonly ConcurrentDictionary<int, PrinterShare> _jobPrinters = new();
    private readonly ConcurrentDictionary<int, string> _docPaths = new();
    private int _nextId = 1000;

    /// <summary>Raised on any job state change (for UI push).</summary>
    public event Action? Changed;

    public JobStore(IPrintProcessor processor, string? jobsDir = null, ILogger? log = null)
    {
        _processor = processor;
        _log = log;
        _jobsDir = jobsDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AirPrintLink", "jobs");
        Directory.CreateDirectory(_jobsDir);
    }

    public IReadOnlyList<PrintJobInfo> List() => _jobs.Values.OrderByDescending(j => j.CreatedAt).ToList();

    public PrintJobInfo? Get(int id) => _jobs.TryGetValue(id, out var j) ? j : null;

    public PrintJobInfo Create(PrinterShare printer, string jobName, string source, string type)
    {
        var id = Interlocked.Increment(ref _nextId);
        var job = new PrintJobInfo
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(jobName) ? "Document" : jobName,
            Printer = printer.Name,
            Source = source,
            Type = type,
            State = JobState.Pending,
        };
        _jobs[id] = job;
        _jobPrinters[id] = printer;
        Changed?.Invoke();
        _log?.LogInformation("[IPP] job #{Id} created: {Name} -> {Printer}", id, job.Name, printer.Name);
        return job;
    }

    public async Task AddDocumentAsync(int jobId, ReadOnlyMemory<byte> document, CancellationToken ct)
    {
        var dir = Path.Combine(_jobsDir, jobId.ToString());
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "document.bin");
        await File.WriteAllBytesAsync(path, document.ToArray(), ct);
        _docPaths[jobId] = path;
        _log?.LogInformation("[IPP] job #{Id} document received ({Bytes} bytes)", jobId, document.Length);
    }

    /// <summary>Marks the job ready and runs the processor (fire-and-forget friendly).</summary>
    public async Task CloseJobAsync(int jobId, string documentFormat, CancellationToken ct)
    {
        if (!_jobs.TryGetValue(jobId, out var job))
            return;
        if (!_docPaths.TryGetValue(jobId, out var path))
        {
            Fail(job, "no document received");
            return;
        }

        var printer = _jobPrinters.TryGetValue(jobId, out var pr) ? pr : new PrinterShare { Name = job.Printer };

        job.State = JobState.Processing;
        job.Progress = 0;
        Changed?.Invoke();

        try
        {
            await _processor.ProcessAsync(job, path, documentFormat, printer, _ => Changed?.Invoke(), ct);
            job.State = JobState.Done;
            job.Progress = 100;
            _log?.LogInformation("[spool] job #{Id} completed", jobId);
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            Fail(job, ex.Message);
            _log?.LogError(ex, "[spool] job #{Id} failed", jobId);
        }
    }

    public void Fail(int jobId, string error)
    {
        if (_jobs.TryGetValue(jobId, out var job))
        {
            Fail(job, error);
            _log?.LogWarning("[IPP] job #{Id} failed: {Error}", jobId, error);
        }
    }

    public void Cancel(int jobId)
    {
        if (_jobs.TryGetValue(jobId, out var job) && job.State is JobState.Pending or JobState.Processing)
        {
            Fail(job, "canceled");
        }
    }

    private void Fail(PrintJobInfo job, string error)
    {
        job.State = JobState.Failed;
        job.Error = error;
        Changed?.Invoke();
    }
}
