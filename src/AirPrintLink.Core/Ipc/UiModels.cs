namespace AirPrintLink.Core.Ipc;

/// <summary>A job as shown in the UI's Jobs screen (state uses the badge codes pend/proc/done/fail).</summary>
public sealed class UiJob
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Type { get; set; } = "pdf";
    public string Source { get; set; } = "";
    public string Printer { get; set; } = "";
    public int Pages { get; set; }
    public string State { get; set; } = "pend";
    public int Progress { get; set; }
    public string Error { get; set; } = "";

    /// <summary>Job creation time as Unix epoch milliseconds (UTC). The UI formats "x ago" itself,
    /// localized and re-rendered on a timer — sending a preformatted string froze the value and
    /// could not be translated.</summary>
    public long CreatedAtMs { get; set; }
}

public sealed class UiMetrics
{
    public int DoneToday { get; set; }
    public int Active { get; set; }
    public int Shared { get; set; }
    public int Total { get; set; }
}

public sealed class UiLogLine
{
    public string Time { get; set; } = "";
    public string Level { get; set; } = "info";
    public string Message { get; set; } = "";
}

/// <summary>The Status screen payload.</summary>
public sealed class UiStatus
{
    public bool Running { get; set; }
    public int Port { get; set; }
    public UiMetrics Metrics { get; set; } = new();
    public string Kestrel { get; set; } = "";
    public bool MdnsActive { get; set; }
    public string Firewall { get; set; } = "";
    public string NetInterface { get; set; } = "";
    public List<UiLogLine> Log { get; set; } = new();
}
