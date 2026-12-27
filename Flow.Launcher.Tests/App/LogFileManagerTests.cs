using System.Text.RegularExpressions;
using Flow.Launcher.App;
using Flow.Launcher.Tests.TestUtilities;
using Microsoft.Extensions.Logging;

namespace Flow.Launcher.Tests.App;

public class LogFileManagerTests
{
    [Fact]
    public void PrepareSessionLogFile_CreatesDirectoryAndUsesTimestampFilename()
    {
        using TempDirectory temp = new("LogFileManager");
        string logsDir = temp.FilePath("Logs");
        DateTimeOffset timestamp = new(2026, 12, 27, 14, 30, 45, TimeSpan.Zero);

        string logFilePath = LogFileManager.PrepareSessionLogFile(logsDir, maxSessions: 3, timestamp);

        Assert.True(Directory.Exists(logsDir));
        string expectedName = $"{timestamp.LocalDateTime:yyyy-MM-dd_HH-mm-ss}.log";
        Assert.Equal(Path.Combine(logsDir, expectedName), logFilePath);
    }

    [Fact]
    public void PrepareSessionLogFile_PrunesOldestLogFilesBeyondMaxSessions_AndIgnoresOtherFiles()
    {
        using TempDirectory temp = new("LogFileManager");
        DateTime baseUtc = new(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);

        string oldest = CreateFileWithWriteTime(temp.FilePath("2026-12-27_10-00-00.log"), baseUtc);
        string secondOldest = CreateFileWithWriteTime(temp.FilePath("2026-12-27_10-01-00.log"), baseUtc.AddMinutes(1));
        string thirdNewest = CreateFileWithWriteTime(temp.FilePath("2026-12-27_10-02-00.log"), baseUtc.AddMinutes(2));
        string newest = CreateFileWithWriteTime(temp.FilePath("2026-12-27_10-03-00.log"), baseUtc.AddMinutes(3));
        string unrelated = CreateFileWithWriteTime(temp.FilePath("notes.txt"), baseUtc.AddHours(-1));

        string nextPath = LogFileManager.PrepareSessionLogFile(
            temp.Path,
            maxSessions: 3,
            timestamp: new DateTimeOffset(baseUtc.AddMinutes(4)));
        File.WriteAllText(nextPath, "session 5");

        Assert.False(File.Exists(oldest));
        Assert.False(File.Exists(secondOldest));
        Assert.True(File.Exists(thirdNewest));
        Assert.True(File.Exists(newest));
        Assert.True(File.Exists(nextPath));
        Assert.True(File.Exists(unrelated));
        Assert.Equal(3, Directory.GetFiles(temp.Path, "*.log").Length);
    }

    [Fact]
    public void PrepareSessionLogFile_AppendsSuffixWhenTimestampCollides()
    {
        using TempDirectory temp = new("LogFileManager");
        DateTimeOffset timestamp = new(2026, 12, 27, 14, 30, 45, TimeSpan.Zero);

        string first = LogFileManager.PrepareSessionLogFile(temp.Path, maxSessions: 3, timestamp);
        File.WriteAllText(first, "first");

        string second = LogFileManager.PrepareSessionLogFile(temp.Path, maxSessions: 3, timestamp);
        File.WriteAllText(second, "second");

        string third = LogFileManager.PrepareSessionLogFile(temp.Path, maxSessions: 3, timestamp);

        string baseName = $"{timestamp.LocalDateTime:yyyy-MM-dd_HH-mm-ss}";
        Assert.Equal(temp.FilePath($"{baseName}.log"), first);
        Assert.Equal(temp.FilePath($"{baseName}_1.log"), second);
        Assert.Equal(temp.FilePath($"{baseName}_2.log"), third);
    }

    [Fact]
    public void PrepareSessionLogFile_SkipsLockedOldLogFileWithoutFailing()
    {
        using TempDirectory temp = new("LogFileManager");
        DateTime baseUtc = new(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);

        string lockedOldest = CreateFileWithWriteTime(temp.FilePath("2026-12-27_10-00-00.log"), baseUtc);
        string deletableOld = CreateFileWithWriteTime(temp.FilePath("2026-12-27_10-01-00.log"), baseUtc.AddMinutes(1));
        string kept1 = CreateFileWithWriteTime(temp.FilePath("2026-12-27_10-02-00.log"), baseUtc.AddMinutes(2));
        string kept2 = CreateFileWithWriteTime(temp.FilePath("2026-12-27_10-03-00.log"), baseUtc.AddMinutes(3));

        using FileStream lockStream = new(lockedOldest, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        string nextPath = LogFileManager.PrepareSessionLogFile(
            temp.Path,
            maxSessions: 3,
            timestamp: new DateTimeOffset(baseUtc.AddMinutes(4)));

        Assert.True(File.Exists(lockedOldest));
        Assert.False(File.Exists(deletableOld));
        Assert.True(File.Exists(kept1));
        Assert.True(File.Exists(kept2));
        Assert.EndsWith(".log", nextPath);
    }

    [Fact]
    public void TryAddSessionFileLogger_WritesFormattedEntriesAndEarlyLogs_AndAllowsLiveReading()
    {
        using TempDirectory temp = new("LogFileManager");
        string? logFilePath = null;

        using EarlyLoggerFactory earlyFactory = new();
        ILogger earlyLogger = earlyFactory.CreateLogger("EarlySettings");
        earlyLogger.Log(
            LogLevel.Warning,
            default,
            "Early message with {braces}",
            null,
            static (s, _) => s);

        using (ILoggerFactory factory = LoggerFactory.Create(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Debug);
            logFilePath = LogFileManager.TryAddSessionFileLogger(builder, temp.Path, maxSessions: 3);
        }))
        {
            Assert.NotNull(logFilePath);
            earlyFactory.FlushAndHandoff(factory);

            PluginSDK.Logging.Logger<LogFileManagerTests> logger = new(factory);
            logger.LogInfo($"Startup completed with {42} items");
            logger.LogError(new InvalidOperationException("boom"), $"Operation failed for {"test"}");

            // Active log file must be readable by external editors while the app is running
            using FileStream readerStream = new(logFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Assert.True(readerStream.CanRead);
        }

        string contents = File.ReadAllText(logFilePath!);

        Assert.Matches(
            new Regex(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} \[WRN\] \[EarlySettings\] Early message with \{braces\}", RegexOptions.Multiline),
            contents);
        Assert.Matches(
            new Regex(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} \[INF\] \[Flow\.Launcher\.Tests\.App\.LogFileManagerTests\] Startup completed with 42 items", RegexOptions.Multiline),
            contents);
        Assert.Matches(
            new Regex(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} \[ERR\] \[Flow\.Launcher\.Tests\.App\.LogFileManagerTests\] Operation failed for test", RegexOptions.Multiline),
            contents);
        Assert.Contains("System.InvalidOperationException: boom", contents);
    }

    [Fact]
    public void ConfigureZLoggerOptions_UsesDropModeWithBoundedBuffer()
    {
        ZLogger.ZLoggerOptions options = new();

        LogFileManager.ConfigureZLoggerOptions(options);

        Assert.Equal(ZLogger.BackgroundBufferFullMode.Drop, options.FullMode);
        Assert.Equal(LogFileManager.DefaultBackgroundBufferCapacity, options.BackgroundBufferCapacity);
    }

    private static string CreateFileWithWriteTime(string path, DateTime utcTime)
    {
        File.WriteAllText(path, "log");
        File.SetCreationTimeUtc(path, utcTime);
        File.SetLastWriteTimeUtc(path, utcTime);
        return path;
    }
}
