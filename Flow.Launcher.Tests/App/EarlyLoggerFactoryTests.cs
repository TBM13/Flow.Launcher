using Flow.Launcher.App;
using Microsoft.Extensions.Logging;

namespace Flow.Launcher.Tests.App;

public class EarlyLoggerFactoryTests
{
    private sealed class RecordingLogger(List<(LogLevel Level, string Message, Exception? Exception)> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            entries.Add((logLevel, formatter(state, exception), exception));
        }
    }

    private sealed class RecordingLoggerFactory : ILoggerFactory
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];
        public void AddProvider(ILoggerProvider provider) { }
        public ILogger CreateLogger(string categoryName) => new RecordingLogger(Entries);
        public void Dispose() { }
    }

    [Fact]
    public void FlushAndHandoff_PreservesMessagesContainingBracesWithoutFormatException()
    {
        using EarlyLoggerFactory earlyFactory = new();
        using RecordingLoggerFactory realFactory = new();

        ILogger logger = earlyFactory.CreateLogger("Settings");
        string messageWithBraces = "Failed to parse JSON: { invalid: [1, 2] }";
        logger.Log(LogLevel.Error, default, messageWithBraces, null, static (s, _) => s);

        earlyFactory.FlushAndHandoff(realFactory);

        var entry = Assert.Single(realFactory.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal(messageWithBraces, entry.Message);

        // Subsequent logs forward directly to the real logger
        logger.Log(LogLevel.Information, default, "after handoff", null, static (s, _) => s);
        Assert.Equal(2, realFactory.Entries.Count);
        Assert.Equal("after handoff", realFactory.Entries[1].Message);
    }
}
