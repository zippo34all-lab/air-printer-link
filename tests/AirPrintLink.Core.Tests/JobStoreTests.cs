using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AirPrintLink.Core;
using AirPrintLink.Core.Diagnostics;
using AirPrintLink.Core.Ipc;
using AirPrintLink.Core.Jobs;
using AirPrintLink.Core.Models;

namespace AirPrintLink.Core.Tests;

public class JobStoreTests
{
    [Fact]
    public async Task Processor_Progress_Callback_Raises_Changed()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aplink_jobs_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new JobStore(new ProgressProcessor(), dir);
            var printer = Printer();
            var job = store.Create(printer, "Progress.pdf", "test", "pdf");
            await store.AddDocumentAsync(job.Id, new byte[] { 1, 2, 3 }, default);

            var sawProgress = false;
            store.Changed += () =>
            {
                if (job.State == JobState.Processing && job.Progress == 37)
                    sawProgress = true;
            };

            await store.CloseJobAsync(job.Id, "application/pdf", default);

            Assert.True(sawProgress);
            Assert.Equal(JobState.Done, job.State);
            Assert.Equal(100, job.Progress);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void JobsList_Includes_Error_Text_For_Failed_Jobs()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aplink_jobs_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new JobStore(new NullPrintProcessor(), dir);
            var printer = Printer();
            var job = store.Create(printer, "Blocked.pdf", "test", "pdf");
            store.Fail(job.Id, "Unsupported or disabled document format: application/pdf");

            var dispatcher = new IpcDispatcher(
                new AppConfig(),
                new PrinterRegistry(new[] { printer }),
                store,
                new LogBus(),
                new RuntimeState());

            var jobs = Assert.IsType<List<UiJob>>(dispatcher.Handle(IpcMethods.JobsList, null));

            var uiJob = Assert.Single(jobs);
            Assert.Equal("fail", uiJob.State);
            Assert.Contains("application/pdf", uiJob.Error);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Completed_Job_Document_Is_Removed_After_Processor_Returns()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aplink_jobs_" + Guid.NewGuid().ToString("N"));
        try
        {
            var processor = new FileObservingProcessor();
            var store = new JobStore(processor, dir);
            var job = store.Create(Printer(), "Cleanup.pdf", "test", "pdf");
            await store.AddDocumentAsync(job.Id, new byte[] { 1, 2, 3, 4 }, default);
            var path = Path.Combine(dir, job.Id.ToString(), "document.bin");

            await store.CloseJobAsync(job.Id, "application/pdf", default);

            Assert.True(processor.SawDocument);
            Assert.False(File.Exists(path));
            Assert.Equal(JobState.Done, job.State);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Duplicate_Close_Processes_Job_Only_Once()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aplink_jobs_" + Guid.NewGuid().ToString("N"));
        try
        {
            var processor = new BlockingProcessor();
            var store = new JobStore(processor, dir);
            var job = store.Create(Printer(), "Once.pdf", "test", "pdf");
            await store.AddDocumentAsync(job.Id, new byte[] { 1 }, default);

            var first = store.CloseJobAsync(job.Id, "application/pdf", default);
            await processor.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
            var duplicate = store.CloseJobAsync(job.Id, "application/pdf", default);
            await duplicate;
            processor.Release.TrySetResult();
            await first;

            Assert.Equal(1, processor.Calls);
            Assert.Equal(JobState.Done, job.State);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Cancel_Stops_Active_Processor_And_Keeps_Failed_State()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aplink_jobs_" + Guid.NewGuid().ToString("N"));
        try
        {
            var processor = new CancellationProcessor();
            var store = new JobStore(processor, dir);
            var job = store.Create(Printer(), "Cancel.pdf", "test", "pdf");
            await store.AddDocumentAsync(job.Id, new byte[] { 1 }, default);

            var processing = store.CloseJobAsync(job.Id, "application/pdf", default);
            await processor.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
            store.Cancel(job.Id);
            await processing.WaitAsync(TimeSpan.FromSeconds(2));

            Assert.True(processor.Canceled);
            Assert.Equal(JobState.Failed, job.State);
            Assert.Equal("canceled", job.Error);
            Assert.False(File.Exists(Path.Combine(dir, job.Id.ToString(), "document.bin")));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Terminal_History_Is_Bounded()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aplink_jobs_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new JobStore(new NullPrintProcessor(), dir);
            for (var i = 0; i < 125; i++)
            {
                var job = store.Create(Printer(), $"Job {i}", "test", "pdf");
                store.Fail(job.Id, "test failure");
            }

            Assert.Equal(100, store.List().Count);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Startup_Removes_Only_Orphaned_Numeric_Job_Directories()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aplink_jobs_" + Guid.NewGuid().ToString("N"));
        var orphan = Path.Combine(dir, "1001");
        var unrelated = Path.Combine(dir, "keep");
        Directory.CreateDirectory(orphan);
        Directory.CreateDirectory(unrelated);
        File.WriteAllBytes(Path.Combine(orphan, "document.bin"), new byte[] { 1 });
        try
        {
            _ = new JobStore(new NullPrintProcessor(), dir);

            Assert.False(Directory.Exists(orphan));
            Assert.True(Directory.Exists(unrelated));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    private static PrinterShare Printer() => new()
    {
        Id = "demo",
        Name = "Demo Printer",
        ShareName = "Demo Printer",
        Uuid = "11112222-3333-4444-5555-666677778888",
        Rp = "ipp/print",
    };

    private sealed class ProgressProcessor : IPrintProcessor
    {
        public Task ProcessAsync(
            PrintJobInfo job,
            string documentPath,
            string documentFormat,
            PrinterShare printer,
            Action<PrintJobInfo> progress,
            CancellationToken ct)
        {
            job.Progress = 37;
            progress(job);
            return Task.CompletedTask;
        }
    }

    private sealed class FileObservingProcessor : IPrintProcessor
    {
        public bool SawDocument { get; private set; }

        public Task ProcessAsync(
            PrintJobInfo job,
            string documentPath,
            string documentFormat,
            PrinterShare printer,
            Action<PrintJobInfo> progress,
            CancellationToken ct)
        {
            SawDocument = File.Exists(documentPath) && File.ReadAllBytes(documentPath).SequenceEqual(new byte[] { 1, 2, 3, 4 });
            return Task.CompletedTask;
        }
    }

    private sealed class BlockingProcessor : IPrintProcessor
    {
        public int Calls;
        public TaskCompletionSource Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task ProcessAsync(
            PrintJobInfo job,
            string documentPath,
            string documentFormat,
            PrinterShare printer,
            Action<PrintJobInfo> progress,
            CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            Started.TrySetResult();
            await Release.Task.WaitAsync(ct);
        }
    }

    private sealed class CancellationProcessor : IPrintProcessor
    {
        public bool Canceled { get; private set; }
        public TaskCompletionSource Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task ProcessAsync(
            PrintJobInfo job,
            string documentPath,
            string documentFormat,
            PrinterShare printer,
            Action<PrintJobInfo> progress,
            CancellationToken ct)
        {
            Started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                Canceled = true;
                throw;
            }
        }
    }
}
