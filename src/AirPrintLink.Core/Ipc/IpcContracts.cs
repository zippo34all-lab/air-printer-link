using System.Text.Json;

namespace AirPrintLink.Core.Ipc;

/// <summary>Named-pipe channel shared by the service (server) and tray app (client).</summary>
public static class IpcChannel
{
    /// <summary>Local pipe name; full path is \\.\pipe\AirPrintLink.</summary>
    public const string PipeName = "AirPrintLink";
}

/// <summary>Method names for UI → service requests (mirror the design data contract).</summary>
public static class IpcMethods
{
    public const string PrintersList = "printers.list";
    public const string PrintersUpdate = "printers.update";
    public const string PrintersRefresh = "printers.refresh";
    public const string JobsList = "jobs.list";
    public const string SettingsGet = "settings.get";
    public const string SettingsSet = "settings.set";
    public const string StatusGet = "status.get";
    public const string ServiceStart = "service.start";
    public const string ServiceStop = "service.stop";
}

/// <summary>Event names for service → UI pushes.</summary>
public static class IpcEvents
{
    public const string Jobs = "jobs";
    public const string Status = "status";
    public const string Log = "log";
}

/// <summary>A UI → service request envelope (one JSON line per message).</summary>
public sealed class IpcRequest
{
    public int Id { get; set; }
    public string Method { get; set; } = "";
    public JsonElement? Params { get; set; }
}

/// <summary>A service → UI response envelope, correlated by <see cref="Id"/>.</summary>
public sealed class IpcResponse
{
    public int Id { get; set; }
    public bool Ok { get; set; } = true;
    public object? Result { get; set; }
    public string? Error { get; set; }
}

/// <summary>An unsolicited service → UI event push (Id = 0).</summary>
public sealed class IpcEvent
{
    public string Event { get; set; } = "";
    public object? Data { get; set; }
}
