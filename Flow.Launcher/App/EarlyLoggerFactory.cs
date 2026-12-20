using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Flow.Launcher.App;

public record EarlyLogEntry(string Category, LogLevel LogLevel, EventId EventId, Exception? Exception, string Message);

/// <summary>
/// Used for logging before the real logger is initialized.
/// </summary>
public class EarlyLoggerFactory : ILoggerFactory
{
    private readonly ConcurrentQueue<EarlyLogEntry> _logBuffer = new();
    private readonly Dictionary<string, EarlyLogger> _loggers = new(StringComparer.Ordinal);

    private volatile ILoggerFactory? _realFactory;
    private readonly Lock _syncLock = new();

    public ILogger CreateLogger(string categoryName)
    {
        ILoggerFactory? realFactory = _realFactory;
        if (realFactory is not null)
            return realFactory.CreateLogger(categoryName);

        lock (_syncLock)
        {
            if (_realFactory is not null)
                return _realFactory.CreateLogger(categoryName);

            if (!_loggers.TryGetValue(categoryName, out EarlyLogger? logger))
            {
                logger = new EarlyLogger(categoryName, _logBuffer);
                _loggers[categoryName] = logger;
            }

            return logger;
        }
    }

    public void AddProvider(ILoggerProvider provider)
    {
        throw new NotSupportedException("Early loggers do not support providers");
    }

    /// <summary>
    /// Redirects all existing loggers to the actual loggers built using the provided logger factory,
    /// and flushes the buffered log entries to them.
    /// </summary>
    /// <exception cref="InvalidOperationException"/>
    public void FlushAndHandoff(ILoggerFactory realLoggerFactory)
    {
        lock (_syncLock)
        {
            if (_realFactory is not null)
                throw new InvalidOperationException($"{nameof(FlushAndHandoff)} can only be called once.");

            _realFactory = realLoggerFactory;
            foreach (EarlyLogger logger in _loggers.Values)
            {
                ILogger realLogger = realLoggerFactory.CreateLogger(logger.Category);
                logger.SetRealLogger(realLogger);
            }

            while (_logBuffer.TryDequeue(out EarlyLogEntry? entry))
            {
                ILogger realLogger = realLoggerFactory.CreateLogger(entry.Category);
                realLogger.Log(entry.LogLevel, entry.EventId, entry.Message, entry.Exception, static (msg, _) => msg);
            }
        }
    }

    public void Dispose()
    {
        lock (_syncLock)
        {
            _loggers.Clear();
            _realFactory = null;
        }
    }
}
