using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AirPrintLink.Core.Diagnostics;
using AirPrintLink.Core.Ipc;
using AirPrintLink.Core.Jobs;
using AirPrintLink.Core;

namespace AirPrintLink.Service;

/// <summary>
/// Hosts the named-pipe IPC server. Accepts UI clients, dispatches their requests, and pushes
/// live events (jobs / status / log) so the UI stays in sync. One newline-delimited JSON message
/// per request/response/event.
/// </summary>
public sealed class IpcServerHostedService : IHostedService
{
    private readonly IpcDispatcher _dispatcher;
    private readonly JobStore _jobs;
    private readonly RuntimeState _state;
    private readonly LogBus _log;
    private readonly PrinterRegistry _registry;
    private readonly ILogger<IpcServerHostedService> _logger;

    private readonly List<ClientConn> _clients = new();
    private readonly object _clientsLock = new();
    private CancellationTokenSource? _cts;
    private Task? _accept;

    private static readonly JsonSerializerOptions JsonOut = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public IpcServerHostedService(IpcDispatcher dispatcher, JobStore jobs, RuntimeState state, LogBus log,
        PrinterRegistry registry, ILogger<IpcServerHostedService> logger)
    {
        _dispatcher = dispatcher;
        _jobs = jobs;
        _state = state;
        _log = log;
        _registry = registry;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _cts = new CancellationTokenSource();
        _accept = Task.Run(() => AcceptLoopAsync(_cts.Token));
        _jobs.Changed += OnJobsChanged;
        _state.Changed += OnStateChanged;
        _registry.Changed += OnStateChanged; // status push keeps the shared-printers counter live
        _log.OnLog += OnLogLine;
        _logger.LogInformation("[ipc] named-pipe server listening on \\\\.\\pipe\\{Pipe}", IpcChannel.PipeName);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _jobs.Changed -= OnJobsChanged;
        _state.Changed -= OnStateChanged;
        _registry.Changed -= OnStateChanged;
        _log.OnLog -= OnLogLine;
        _cts?.Cancel();
        lock (_clientsLock)
        {
            foreach (var c in _clients) c.Dispose();
            _clients.Clear();
        }
        if (_accept is not null)
            try { await _accept; } catch { /* ignore */ }
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var pipe = CreatePipe();
            try
            {
                await pipe.WaitForConnectionAsync(ct);
            }
            catch (OperationCanceledException)
            {
                await pipe.DisposeAsync();
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[ipc] accept failed");
                await pipe.DisposeAsync();
                continue;
            }

            var conn = new ClientConn(pipe);
            lock (_clientsLock) _clients.Add(conn);
            _logger.LogInformation("[ipc] client connected");
            _ = HandleClientAsync(conn, ct);
        }
    }

    /// <summary>
    /// Creates the pipe with an ACL that lets the user-session UI connect even when the service
    /// runs as LocalSystem in session 0 (authenticated users get read/write).
    /// </summary>
    private static NamedPipeServerStream CreatePipe()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(
            IpcChannel.PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, inBufferSize: 0, outBufferSize: 0, security);
    }

    private async Task HandleClientAsync(ClientConn conn, CancellationToken ct)
    {
        try
        {
            using var reader = new StreamReader(conn.Stream, new UTF8Encoding(false), false, 4096, leaveOpen: true);
            bool first = true;
            while (!ct.IsCancellationRequested && conn.Stream.IsConnected)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line is null) break;
                if (string.IsNullOrWhiteSpace(line)) continue;

                IpcResponse resp;
                int id = 0;
                try
                {
                    var req = JsonSerializer.Deserialize<IpcRequest>(line, JsonOut) ?? throw new InvalidOperationException("empty request");
                    id = req.Id;
                    if (first) { first = false; _logger.LogInformation("[ipc] UI active — first request: {Method}", req.Method); }
                    var result = _dispatcher.Handle(req.Method, req.Params);
                    resp = new IpcResponse { Id = id, Ok = true, Result = result };
                }
                catch (Exception ex)
                {
                    resp = new IpcResponse { Id = id, Ok = false, Error = ex.Message };
                }

                await conn.SendAsync(JsonSerializer.Serialize<object>(resp, JsonOut));
            }
        }
        catch { /* client dropped */ }
        finally
        {
            lock (_clientsLock) _clients.Remove(conn);
            conn.Dispose();
        }
    }

    private void OnJobsChanged()
    {
        Broadcast(IpcEvents.Jobs, _dispatcher.Handle(IpcMethods.JobsList, null));
        Broadcast(IpcEvents.Status, _dispatcher.Handle(IpcMethods.StatusGet, null));
    }

    private void OnStateChanged() => Broadcast(IpcEvents.Status, _dispatcher.Handle(IpcMethods.StatusGet, null));

    private void OnLogLine(LogLine l) => Broadcast(IpcEvents.Log, new UiLogLine
    {
        Time = l.Time.ToLocalTime().ToString("HH:mm:ss"),
        Level = l.Level,
        Message = l.Message,
    });

    private void Broadcast(string ev, object? data)
    {
        string json;
        try { json = JsonSerializer.Serialize<object>(new IpcEvent { Event = ev, Data = data }, JsonOut); }
        catch { return; }

        List<ClientConn> snapshot;
        lock (_clientsLock) snapshot = _clients.ToList();
        foreach (var c in snapshot)
            c.QueueEvent(ev, json);
    }

    private sealed class ClientConn : IDisposable
    {
        public NamedPipeServerStream Stream { get; }
        private readonly StreamWriter _writer;
        private readonly SemaphoreSlim _lock = new(1, 1);
        private readonly object _eventsLock = new();
        private readonly Dictionary<string, string> _pendingEvents = new(StringComparer.Ordinal);
        private bool _drainingEvents;
        private int _disposed;

        public ClientConn(NamedPipeServerStream stream)
        {
            Stream = stream;
            _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
        }

        public async Task SendAsync(string line)
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;

            try { await _lock.WaitAsync(); }
            catch (ObjectDisposedException) { return; }
            try
            {
                if (Volatile.Read(ref _disposed) == 0)
                    await _writer.WriteLineAsync(line);
            }
            catch { /* drop on broken pipe */ }
            finally { _lock.Release(); }
        }

        /// <summary>
        /// Coalesces unsolicited events by type while a slow UI client is not reading. Responses
        /// still use <see cref="SendAsync"/> directly and are never dropped.
        /// </summary>
        public void QueueEvent(string eventName, string line)
        {
            var startDrain = false;
            lock (_eventsLock)
            {
                if (_disposed != 0)
                    return;
                if (!_pendingEvents.ContainsKey(eventName) && _pendingEvents.Count >= 3)
                    _pendingEvents.Remove(_pendingEvents.First().Key);
                _pendingEvents[eventName] = line; // at most jobs/status/log
                if (!_drainingEvents)
                {
                    _drainingEvents = true;
                    startDrain = true;
                }
            }

            if (startDrain)
                _ = DrainEventsAsync();
        }

        private async Task DrainEventsAsync()
        {
            while (true)
            {
                string? line;
                lock (_eventsLock)
                {
                    if (_disposed != 0 || _pendingEvents.Count == 0)
                    {
                        _pendingEvents.Clear();
                        _drainingEvents = false;
                        return;
                    }

                    var next = _pendingEvents.First();
                    _pendingEvents.Remove(next.Key);
                    line = next.Value;
                }

                await SendAsync(line);
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            lock (_eventsLock)
                _pendingEvents.Clear();
            try { _writer.Dispose(); } catch { }
            try { Stream.Dispose(); } catch { }
            // Do not dispose _lock: an in-flight response/event may still release it after the
            // broken pipe write unwinds. The connection object and semaphore are then collectible.
        }
    }
}
