using System.Diagnostics;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Logging;
using ZLogger;
using ZLogger.Formatters;

namespace PowerLauncher.App;

/// <summary>
/// Manages per-session log files and enforces session retention limits.
/// </summary>
public static class LogFileManager
{
    public const int DefaultMaxSessions = 3;
    public const int DefaultBackgroundBufferCapacity = 4096;

    private const string LogExtension = ".log";
    private const string TimestampFormat = "yyyy-MM-dd_HH-mm-ss";

    /// <summary>
    /// Ensures the logs directory exists, prunes old session log files so that at most
    /// <paramref name="maxSessions"/> files exist once the new session file is created,
    /// and returns the path for the new session log file.
    /// </summary>
    public static string PrepareSessionLogFile(
        string logsDirectory,
        int maxSessions = DefaultMaxSessions,
        DateTimeOffset? timestamp = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logsDirectory);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxSessions, 1);

        Directory.CreateDirectory(logsDirectory);
        PruneOldLogs(logsDirectory, maxSessions - 1);

        return GetUniqueLogFilePath(logsDirectory, timestamp ?? DateTimeOffset.Now);
    }

    /// <summary>
    /// Prepares a session log file and registers ZLogger file logging on <paramref name="logging"/>.
    /// Returns the created session log path, or <see langword="null"/> if file logging could not be initialized.
    /// </summary>
    public static string? TryAddSessionFileLogger(
        ILoggingBuilder logging,
        string logsDirectory,
        int maxSessions = DefaultMaxSessions,
        DateTimeOffset? timestamp = null)
    {
        try
        {
            string logFilePath = PrepareSessionLogFile(logsDirectory, maxSessions, timestamp);
            logging.AddZLoggerFile(logFilePath, ConfigureZLoggerOptions);
            return logFilePath;
        }
        catch (Exception ex)
        {
            string message = $"Failed to initialize file logging in '{logsDirectory}': {ex}";
            Trace.WriteLine(message);
            Console.Error.WriteLine(message);
            return null;
        }
    }

    /// <summary>
    /// Configures ZLogger formatting, bounded background buffering, and internal error reporting.
    /// </summary>
    public static void ConfigureZLoggerOptions(ZLoggerOptions options)
    {
        options.FullMode = BackgroundBufferFullMode.Drop;
        options.BackgroundBufferCapacity = DefaultBackgroundBufferCapacity;
        options.UsePlainTextFormatter(formatter =>
        {
            formatter.SetPrefixFormatter(
                $"{0:local-longdate} [{1:short}] [{2}] ",
                static (in MessageTemplate template, in LogInfo info) =>
                    template.Format(info.Timestamp, info.LogLevel, info.Category));
        });
        options.InternalErrorLogger = static ex =>
            Trace.WriteLine($"ZLogger internal error: {ex}");
    }

    private static void PruneOldLogs(string logsDirectory, int filesToKeep)
    {
        IEnumerable<FileInfo> existingLogs = new DirectoryInfo(logsDirectory)
            .EnumerateFiles($"*{LogExtension}", SearchOption.TopDirectoryOnly)
            .OrderByDescending(static file => file.LastWriteTimeUtc)
            .ThenByDescending(static file => file.CreationTimeUtc)
            .ThenByDescending(static file => file.Name, StringComparer.Ordinal);

        foreach (FileInfo oldLog in existingLogs.Skip(filesToKeep))
        {
            try
            {
                oldLog.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Trace.WriteLine($"Failed to delete old log file '{oldLog.FullName}': {ex.Message}");
            }
        }
    }

    private static string GetUniqueLogFilePath(string logsDirectory, DateTimeOffset timestamp)
    {
        string baseName = timestamp.LocalDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture);
        string candidate = Path.Combine(logsDirectory, baseName + LogExtension);
        if (!File.Exists(candidate))
            return candidate;

        int suffix = 1;
        do
        {
            candidate = Path.Combine(logsDirectory, $"{baseName}_{suffix}{LogExtension}");
            suffix++;
        }
        while (File.Exists(candidate));

        return candidate;
    }
}
