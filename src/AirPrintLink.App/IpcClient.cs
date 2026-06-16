using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;
using AirPrintLink.Core.Ipc;

namespace AirPrintLink.App;

/// <summary>
/// Named-pipe client to the service. Auto-connects (and reconnects), buffers outgoing messages
/// until connected, and raises <see cref="LineReceived"/> for each incoming response/event line.
/// </summary>
public sealed class IpcClient : IDisposable
{
    private readonly ConcurrentQueue<string> _outbox = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly object _gate = new();
    private NamedPipeClientStream? _pipe;
    private StreamWriter? _writer;
    private CancellationTokenSource? _cts;

    public event Action<string>? LineReceived;
    /// <summary>Raised when the pipe connects (true) or drops (false) — lets the UI show whether the service is reachable.</summary>
    public event Action<bool>? ConnectedChanged;

    private bool _connected;
    public bool Connected
    {
        get => _connected;
        private set
        {
            if (_connected == value) return;
            _connected = value;
            try { ConnectedChanged?.Invoke(value); } catch { }
        }
    }

    public void Start()
    {
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => RunAsync(_cts.Token));
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var pipe = new NamedPipeClientStream(".", IpcChannel.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                await pipe.ConnectAsync(2000, ct);
                lock (_gate)
                {
                    _pipe = pipe;
                    _writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
                }
                Connected = true;
                _ = FlushAsync();

                using var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 4096, leaveOpen: true);
                while (!ct.IsCancellationRequested && pipe.IsConnected)
                {
                    var line = await reader.ReadLineAsync(ct);
                    if (line is null) break;
                    if (line.Length > 0) LineReceived?.Invoke(line);
                }
            }
            catch (OperationCanceledException) { break; }
            catch { /* service not up yet, or pipe dropped */ }

            Connected = false;
            lock (_gate) { _writer = null; _pipe?.Dispose(); _pipe = null; }
            try { await Task.Delay(1000, ct); } catch { break; }
        }
    }

    /// <summary>Enqueues a raw JSON line; sent immediately if connected, otherwise on next connect.</summary>
    public Task SendAsync(string line)
    {
        _outbox.Enqueue(line);
        _ = FlushAsync();
        return Task.CompletedTask;
    }

    private async Task FlushAsync()
    {
        StreamWriter? w;
        lock (_gate) w = _writer;
        if (w is null) return;

        await _writeLock.WaitAsync();
        try
        {
            lock (_gate) w = _writer;
            if (w is null) return;
            while (_outbox.TryDequeue(out var line))
                await w.WriteLineAsync(line);
        }
        catch { /* dropped; will reconnect */ }
        finally { _writeLock.Release(); }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        lock (_gate) { _writer?.Dispose(); _pipe?.Dispose(); }
        _writeLock.Dispose();
    }
}
