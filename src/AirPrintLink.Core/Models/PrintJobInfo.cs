namespace AirPrintLink.Core.Models;

/// <summary>Lifecycle state of a print job (maps to UI badges pend/proc/done/fail).</summary>
public enum JobState
{
    Pending,
    Processing,
    Done,
    Failed,
}

/// <summary>A print job received over IPP and pushed through the render→spool pipeline.</summary>
public sealed class PrintJobInfo
{
    public int Id { get; set; }

    /// <summary>Document name (IPP job-name / document-name).</summary>
    public string Name { get; set; } = "";

    /// <summary>"pdf" or "photo" — drives the icon in the Jobs view.</summary>
    public string Type { get; set; } = "pdf";

    /// <summary>Originating app, if reported (Safari, Почта, Фото, …).</summary>
    public string Source { get; set; } = "";

    /// <summary>Target Windows printer name.</summary>
    public string Printer { get; set; } = "";

    /// <summary>Number of copies requested through the IPP job template.</summary>
    public int Copies { get; set; } = 1;

    public int Pages { get; set; }
    public JobState State { get; set; } = JobState.Pending;

    /// <summary>0–100 processing progress.</summary>
    public int Progress { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public string? Error { get; set; }
}
