using System.Collections.Concurrent;
using AirPrintLink.Core.Models;
using Microsoft.Extensions.Logging;

namespace AirPrintLink.Core.Jobs;

/// <summary>In-memory job registry that persists incoming documents and drives them through the processor.</summary>
public sealed class JobStore
{
    private const int MaxRetainedJobs = 100;
    private const int MaxPendingJobs = 100;
    private static readonly TimeSpan PendingJobRetention = TimeSpan.FromHours(24);

    private readonly IPrintProcessor _processor;
    private readonly ILogger? _log;
    private readonly string _jobsDir;
    private readonly ConcurrentDictionary<int, PrintJobInfo> _jobs = new();
    private readonly ConcurrentDictionary<int, PrinterShare> _jobPrinters = new();
    private readonly ConcurrentDictionary<int, string> _docPaths = new();
    private readonly ConcurrentDictionary<int, byte> _processingJobs = new();
    private readonly ConcurrentDictionary<int, object> _jobLocks = new();
    private readonly ConcurrentDictionary<int, CancellationTokenSource> _jobCancellations = new();
    private readonly ConcurrentDictionary<int, byte> _documentWrites = new();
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
        CleanupOrphanedJobDirectories();
    }

    public IReadOnlyList<PrintJobInfo> List() => _jobs.Values.OrderByDescending(j => j.CreatedAt).ToList();

    public PrintJobInfo? Get(int id) => _jobs.TryGetValue(id, out var j) ? j : null;

    public PrintJobInfo Create(
        PrinterShare printer,
        string jobName,
        string source,
        string type,
        int copies = 1,
        string media = "iso_a4_210x297mm",
        int mediaWidth = 21000,
        int mediaHeight = 29700,
        string printScaling = "none",
        int orientationRequested = 3,
        bool mediaSpecified = false,
        IEnumerable<PrintPageRange>? pageRanges = null)
    {
        PruneTerminalJobs();
        var id = Interlocked.Increment(ref _nextId);
        var job = new PrintJobInfo
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(jobName) ? "Document" : jobName,
            Printer = printer.Name,
            Source = source,
            Type = type,
            State = JobState.Pending,
            Copies = Math.Clamp(copies, 1, 99),
            Media = media,
            MediaWidth = mediaWidth,
            MediaHeight = mediaHeight,
            PrintScaling = printScaling,
            OrientationRequested = orientationRequested,
            MediaSpecified = mediaSpecified,
            PageRanges = pageRanges?.ToList() ?? new List<PrintPageRange>(),
        };
        _jobs[id] = job;
        _jobPrinters[id] = printer;
        _jobLocks[id] = new object();
        PruneTerminalJobs();
        Changed?.Invoke();
        _log?.LogInformation(
            "[IPP] job #{Id} created: {Name} -> {Printer}, copies={Copies}",
            id,
            job.Name,
            printer.Name,
            job.Copies);
        return job;
    }

    public async Task AddDocumentAsync(int jobId, ReadOnlyMemory<byte> document, CancellationToken ct)
    {
        var sync = _jobLocks.GetOrAdd(jobId, _ => new object());
        lock (sync)
        {
            if (!_jobs.TryGetValue(jobId, out var job) || job.State != JobState.Pending)
                throw new InvalidOperationException($"Job #{jobId} is not accepting documents.");
            if (!_documentWrites.TryAdd(jobId, 0))
                throw new InvalidOperationException($"Job #{jobId} is already receiving a document.");
        }

        var dir = Path.Combine(_jobsDir, jobId.ToString());
        var path = Path.Combine(dir, "document.bin");
        try
        {
            Directory.CreateDirectory(dir);
            await using (var output = new FileStream(
                             path,
                             FileMode.Create,
                             FileAccess.Write,
                             FileShare.None,
                             bufferSize: 64 * 1024,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await output.WriteAsync(document, ct);
            }
            _docPaths[jobId] = path;
            if (_jobs.TryGetValue(jobId, out var job) && job.State == JobState.Failed)
                CleanupTerminalDocument(jobId);
            _log?.LogInformation("[IPP] job #{Id} document received ({Bytes} bytes)", jobId, document.Length);
        }
        finally
        {
            _documentWrites.TryRemove(jobId, out _);
            if (!_jobs.TryGetValue(jobId, out var current) || current.State == JobState.Failed)
                TryDeleteJobDirectory(jobId);
        }
    }

    /// <summary>Marks the job ready and runs the processor (fire-and-forget friendly).</summary>
    public async Task CloseJobAsync(int jobId, string documentFormat, CancellationToken ct)
    {
        // Some IPP clients send last-document=true and then Close-Job as well. Only one caller may
        // render/spool a job; duplicate closures used to multiply both memory and printed output.
        if (!_jobs.ContainsKey(jobId))
            return;
        var sync = _jobLocks.GetOrAdd(jobId, _ => new object());
        CancellationTokenSource processingCts;
        lock (sync)
        {
            // The marker and existence check share the same per-job lock as pruning, so an expired
            // pending job cannot be removed between admission and its state transition.
            if (!_jobs.ContainsKey(jobId) || !_processingJobs.TryAdd(jobId, 0))
                return;
            processingCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _jobCancellations[jobId] = processingCts;
        }

        try
        {
            await CloseJobCoreAsync(jobId, documentFormat, processingCts.Token);
        }
        finally
        {
            _jobCancellations.TryRemove(jobId, out _);
            processingCts.Dispose();
            _processingJobs.TryRemove(jobId, out _);
            CleanupTerminalDocument(jobId);
            PruneTerminalJobs();
        }
    }

    private async Task CloseJobCoreAsync(int jobId, string documentFormat, CancellationToken ct)
    {
        if (!_jobs.TryGetValue(jobId, out var job))
            return;
        var sync = _jobLocks.GetOrAdd(jobId, _ => new object());
        string? path;
        lock (sync)
        {
            if (job.State is JobState.Processing or JobState.Done or JobState.Failed)
                return;
            if (!_docPaths.TryGetValue(jobId, out path))
            {
                SetFailed(job, "no document received");
            }
            else
            {
                job.State = JobState.Processing;
                job.Progress = 0;
            }
        }
        Changed?.Invoke();
        if (path is null)
            return;

        var printer = _jobPrinters.TryGetValue(jobId, out var pr) ? pr : new PrinterShare { Name = job.Printer };

        try
        {
            await _processor.ProcessAsync(job, path, documentFormat, printer, _ => Changed?.Invoke(), ct);
            var completed = false;
            lock (sync)
            {
                if (job.State != JobState.Failed)
                {
                    job.State = JobState.Done;
                    job.Progress = 100;
                    completed = true;
                }
            }
            if (completed)
            {
                _log?.LogInformation("[spool] job #{Id} completed", jobId);
                Changed?.Invoke();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            var changed = false;
            lock (sync)
            {
                if (job.State != JobState.Failed)
                {
                    SetFailed(job, "canceled");
                    changed = true;
                }
            }
            if (changed)
                Changed?.Invoke();
            _log?.LogInformation("[spool] job #{Id} canceled", jobId);
        }
        catch (Exception ex)
        {
            lock (sync)
            {
                if (job.State != JobState.Failed)
                    SetFailed(job, ex.Message);
            }
            Changed?.Invoke();
            _log?.LogError(ex, "[spool] job #{Id} failed", jobId);
        }
    }

    public void Fail(int jobId, string error)
    {
        if (_jobs.TryGetValue(jobId, out var job))
        {
            var sync = _jobLocks.GetOrAdd(jobId, _ => new object());
            lock (sync)
            {
                if (job.State == JobState.Done)
                    return;
                SetFailed(job, error);
            }
            Changed?.Invoke();
            _log?.LogWarning("[IPP] job #{Id} failed: {Error}", jobId, error);
            if (_jobCancellations.TryGetValue(jobId, out var cancellation))
                SafeCancel(cancellation);
            if (!_processingJobs.ContainsKey(jobId))
            {
                CleanupTerminalDocument(jobId);
                PruneTerminalJobs();
            }
        }
    }

    public void Cancel(int jobId)
    {
        if (!_jobs.TryGetValue(jobId, out var job))
            return;

        var changed = false;
        var sync = _jobLocks.GetOrAdd(jobId, _ => new object());
        lock (sync)
        {
            if (job.State is JobState.Pending or JobState.Processing)
            {
                SetFailed(job, "canceled");
                changed = true;
            }
        }
        if (changed)
        {
            Changed?.Invoke();
            if (_jobCancellations.TryGetValue(jobId, out var cancellation))
                SafeCancel(cancellation);
            if (!_processingJobs.ContainsKey(jobId))
            {
                CleanupTerminalDocument(jobId);
                PruneTerminalJobs();
            }
        }
    }

    private static void SetFailed(PrintJobInfo job, string error)
    {
        job.State = JobState.Failed;
        job.Error = error;
    }

    private static void SafeCancel(CancellationTokenSource cancellation)
    {
        try { cancellation.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private void CleanupTerminalDocument(int jobId)
    {
        if (_processingJobs.ContainsKey(jobId))
            return;
        if (!_jobs.TryGetValue(jobId, out var job) ||
            job.State is not (JobState.Done or JobState.Failed))
            return;

        _jobPrinters.TryRemove(jobId, out _);
        if (!_docPaths.TryRemove(jobId, out var path))
            return;

        try
        {
            File.Delete(path);
            var dir = Path.GetDirectoryName(path);
            if (dir is not null && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);
        }
        catch (Exception ex)
        {
            _log?.LogDebug(ex, "[jobs] failed to remove completed job document {Path}", path);
        }
    }

    private void PruneTerminalJobs()
    {
        var terminal = _jobs.Values
            .Where(job => (job.State is JobState.Done or JobState.Failed) &&
                          !_processingJobs.ContainsKey(job.Id))
            .OrderByDescending(job => job.CreatedAt)
            .Skip(MaxRetainedJobs)
            .Select(job => job.Id)
            .ToList();
        var pendingCutoff = DateTimeOffset.Now - PendingJobRetention;
        var pendingCandidates = _jobs.Values
            .Where(job => job.State == JobState.Pending &&
                          !_processingJobs.ContainsKey(job.Id) &&
                          !_documentWrites.ContainsKey(job.Id))
            .OrderByDescending(job => job.CreatedAt)
            .ToList();
        var abandoned = pendingCandidates
            .Where(job => job.CreatedAt < pendingCutoff)
            .Concat(pendingCandidates.Skip(MaxPendingJobs))
            .Select(job => job.Id);
        var expired = terminal.Concat(abandoned).Distinct().ToList();

        foreach (var id in expired)
        {
            var sync = _jobLocks.GetOrAdd(id, _ => new object());
            lock (sync)
            {
                if (_processingJobs.ContainsKey(id) ||
                    _documentWrites.ContainsKey(id) ||
                    !_jobs.TryRemove(id, out _))
                    continue;
            }
            _jobPrinters.TryRemove(id, out _);
            _docPaths.TryRemove(id, out _);
            if (_jobCancellations.TryRemove(id, out var cancellation))
                cancellation.Dispose();
            TryDeleteJobDirectory(id);
            _jobLocks.TryRemove(id, out _);
        }
    }

    private void TryDeleteJobDirectory(int jobId)
    {
        var path = Path.Combine(_jobsDir, jobId.ToString());
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception ex)
        {
            _log?.LogDebug(ex, "[jobs] failed to prune job directory {Path}", path);
        }
    }

    private void CleanupOrphanedJobDirectories()
    {
        // Job metadata is intentionally process-local, so numeric job folders from an earlier
        // service instance can never become active again (IDs restart at 1001).
        try
        {
            foreach (var path in Directory.EnumerateDirectories(_jobsDir))
            {
                if (!int.TryParse(Path.GetFileName(path), out var jobId))
                    continue;
                TryDeleteJobDirectory(jobId);
            }
        }
        catch (Exception ex)
        {
            _log?.LogDebug(ex, "[jobs] failed to enumerate orphaned job directories");
        }
    }
}
