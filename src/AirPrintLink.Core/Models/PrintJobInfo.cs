namespace AirPrintLink.Core.Models;

public readonly record struct PrintPageRange(int First, int Last);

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

    /// <summary>IPP media keyword, when supplied (for example iso_a4_210x297mm).</summary>
    public string Media { get; set; } = "iso_a4_210x297mm";

    /// <summary>Requested physical sheet dimensions in hundredths of a millimetre.</summary>
    public int MediaWidth { get; set; } = 21000;
    public int MediaHeight { get; set; } = 29700;
    public bool MediaSpecified { get; set; }

    /// <summary>IPP print-scaling keyword. "none" means Actual Size.</summary>
    public string PrintScaling { get; set; } = "none";

    /// <summary>IPP orientation-requested value (3 portrait, 4 landscape, 5/6 reverse).</summary>
    public int OrientationRequested { get; set; } = 3;

    /// <summary>One-based inclusive page ranges requested by IPP; empty means every page.</summary>
    public List<PrintPageRange> PageRanges { get; set; } = new();

    public int Pages { get; set; }
    public JobState State { get; set; } = JobState.Pending;

    /// <summary>0–100 processing progress.</summary>
    public int Progress { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public string? Error { get; set; }
}
