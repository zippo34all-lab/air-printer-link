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
}
