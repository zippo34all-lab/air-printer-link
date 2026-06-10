using AirPrintLink.Core.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace AirPrintLink.Service;

/// <summary>Forwards our own log messages into the <see cref="LogBus"/> so they appear in the UI's event log.</summary>
public sealed class LogBusLoggerProvider : ILoggerProvider
{
    private readonly LogBus _bus;

    public LogBusLoggerProvider(LogBus bus) => _bus = bus;

    public ILogger CreateLogger(string categoryName)
    {
        // Only surface our own categories — keep framework/Kestrel noise out of the UI log.
        bool ours = categoryName.StartsWith("AirPrintLink", StringComparison.Ordinal)
            || categoryName is "Mdns" or "Ipp" or "Jobs" or "Print";
        return ours ? new BusLogger(_bus) : NullLogger.Instance;
    }

    public void Dispose() { }

    private sealed class BusLogger : ILogger
    {
        private readonly LogBus _bus;
        public BusLogger(LogBus bus) => _bus = bus;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            _bus.Add(logLevel.ToString().ToLowerInvariant(), formatter(state, exception));
        }
    }
}
