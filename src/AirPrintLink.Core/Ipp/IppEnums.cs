namespace AirPrintLink.Core.Ipp;

/// <summary>IPP tags (RFC 8010). Values &lt; 0x10 are delimiter tags; the rest are value tags.</summary>
public enum IppTag : byte
{
    // Delimiter tags
    OperationAttributes = 0x01,
    JobAttributes = 0x02,
    EndOfAttributes = 0x03,
    PrinterAttributes = 0x04,
    UnsupportedAttributes = 0x05,

    // Out-of-band value tags
    Unsupported = 0x10,
    Unknown = 0x12,
    NoValue = 0x13,

    // Integer value tags
    Integer = 0x21,
    Boolean = 0x22,
    Enum = 0x23,

    // Octet-string value tags
    OctetString = 0x30,
    DateTime = 0x31,
    Resolution = 0x32,
    RangeOfInteger = 0x33,
    BegCollection = 0x34,
    TextWithLanguage = 0x35,
    NameWithLanguage = 0x36,
    EndCollection = 0x37,

    // Character-string value tags
    TextWithoutLanguage = 0x41,
    NameWithoutLanguage = 0x42,
    Keyword = 0x44,
    Uri = 0x45,
    UriScheme = 0x46,
    Charset = 0x47,
    NaturalLanguage = 0x48,
    MimeMediaType = 0x49,
    MemberAttrName = 0x4A,
}

/// <summary>IPP operation ids (the subset AirPrint/iOS uses).</summary>
public enum IppOperation : short
{
    PrintJob = 0x0002,
    PrintUri = 0x0003,
    ValidateJob = 0x0004,
    CreateJob = 0x0005,
    SendDocument = 0x0006,
    CancelJob = 0x0008,
    GetJobAttributes = 0x0009,
    GetJobs = 0x000A,
    GetPrinterAttributes = 0x000B,
    CancelMyJobs = 0x0039,
    CloseJob = 0x003B,
    IdentifyPrinter = 0x003C,
}

/// <summary>IPP status codes (the subset we emit).</summary>
public enum IppStatus : short
{
    SuccessfulOk = 0x0000,
    ClientErrorBadRequest = 0x0400,
    ClientErrorNotFound = 0x0406,
    ClientErrorNotPossible = 0x0407,
    ClientErrorDocumentFormatNotSupported = 0x040A,
    ServerErrorInternalError = 0x0500,
    ServerErrorOperationNotSupported = 0x0501,
}

/// <summary>IPP job-state enum values (RFC 8011).</summary>
public enum IppJobState
{
    Pending = 3,
    PendingHeld = 4,
    Processing = 5,
    ProcessingStopped = 6,
    Canceled = 7,
    Aborted = 8,
    Completed = 9,
}

/// <summary>IPP printer-state enum values.</summary>
public enum IppPrinterState
{
    Idle = 3,
    Processing = 4,
    Stopped = 5,
}
