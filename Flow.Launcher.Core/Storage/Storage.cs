using System.Globalization;
using Microsoft.Extensions.Logging;

namespace Flow.Launcher.Core.Storage;

/// <summary>
/// Serialize and deserialize an object to and from a file.
/// </summary>
/// <param name="enableBackup">Not recommended for big files.</param>
public abstract class Storage<T>(ILoggerFactory loggerFactory, string filePath, bool enableBackup)
    : IStorage<T> where T : class, new()
{
    private volatile T? _data;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    private readonly string _filePath = filePath;
    private readonly string _backupPath = filePath + ".bak";
    private readonly string _dirPath = Path.GetDirectoryName(filePath)
        ?? throw new ArgumentException(null, nameof(filePath));
    private readonly bool _enableBackup = enableBackup;
    private readonly PluginSDK.Logging.Logger<Storage<T>> _logger = new(loggerFactory);

    /// <summary>
    /// Reads the file and deserializes it.
    /// <para/>
    /// When something goes wrong, creates a new instance.
    /// </summary>
    /// <remarks>If this was already called, returns the existing instance.</remarks>
    public T TryLoad()
    {
        if (_data is { } cached)
            return cached;

        _ioLock.Wait();
        try
        {
            if (_data is { } alreadyLoaded)
                return alreadyLoaded;

            T? loaded = TryLoad(_filePath);
            if (_enableBackup) loaded ??= TryLoad(_backupPath);
            if (loaded is null)
            {
                // We couldn't deserialize and there's no backup or it's invalid
                // Since we are returning a new instance, the file will likely be overwritten with it later.
                // Lets make an extra backup of it in case the user wants to recover it
                BackupFile();
                loaded = new();
            }

            _data = loaded;
            return loaded;
        }
        finally
        {
            _ioLock.Release();
        }
    }
    private T? TryLoad(string path)
    {
        _logger.LogDebug($"Attempting to load and deserialize '{path}'");
        try
        {
            using FileStream stream = File.OpenRead(path);
            return Deserialize(stream);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            _logger.LogWarn(ex, $"File '{path}' not found");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, $"Failed to read '{path}'");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Failed to deserialize '{path}'");
        }

        return null;
    }
    protected abstract T? Deserialize(Stream stream);

    /// <summary>
    /// Reads the file and deserializes it.
    /// <para/>
    /// When something goes wrong, creates a new instance.
    /// </summary>
    /// <remarks>If this was already called, returns the existing instance.</remarks>
    public async ValueTask<T> TryLoadAsync()
    {
        if (_data is { } cached)
            return cached;

        await _ioLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_data is { } alreadyLoaded)
                return alreadyLoaded;

            T? loaded = await TryLoadAsync(_filePath).ConfigureAwait(false);
            if (_enableBackup) loaded ??= await TryLoadAsync(_backupPath).ConfigureAwait(false);
            if (loaded is null)
            {
                // We couldn't deserialize and there's no backup or it's invalid
                // Since we are returning a new instance, the file will likely be overwritten with it later.
                // Lets make an extra backup of it in case the user wants to recover it
                BackupFile();
                loaded = new();
            }

            _data = loaded;
            return loaded;
        }
        finally
        {
            _ioLock.Release();
        }
    }
    private async Task<T?> TryLoadAsync(string path)
    {
        _logger.LogDebug($"Attempting to load and deserialize '{path}'");
        try
        {
            await using FileStream stream = new(
                path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
            return await DeserializeAsync(stream).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            _logger.LogWarn(ex, $"File '{path}' not found");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, $"Failed to read '{path}'");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Failed to deserialize '{path}'");
        }

        return null;
    }
    protected abstract ValueTask<T?> DeserializeAsync(Stream stream);

    /// <summary>
    /// Creates a backup of the file if it exists.
    /// </summary>
    private void BackupFile()
    {
        if (File.Exists(_filePath))
        {
            string timestamp = DateTime.Now.ToString("yyyy-MM-dd-HH-mm-ss-fffffff", CultureInfo.InvariantCulture);
            string originalName = Path.GetFileNameWithoutExtension(_filePath);
            string originalExt = Path.GetExtension(_filePath);
            string backupName = $"{originalName}-backup-{timestamp}{originalExt}";
            string backupPath = Path.Combine(_dirPath, backupName);

            try
            {
                File.Copy(_filePath, backupPath, false);
                _logger.LogInfo($"Backuped '{_filePath}' to '{backupPath}'");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, $"Failed to backup '{_filePath}' to '{backupPath}'");
            }
        }
    }

    /// <summary>
    /// Tries to serialize the existing instance of <typeparamref name="T"/>
    /// and save it to the file.
    /// </summary>
    /// <returns>True if the operation succeeded.</returns>
    /// <exception cref="InvalidOperationException"/>
    public bool TrySave() => TrySaveCore(throwIfUnloaded: true);

    /// <summary>
    /// Tries to save if data has already been loaded; returns <see langword="false"/> without throwing if unloaded.
    /// </summary>
    public bool TrySaveIfLoaded() => TrySaveCore(throwIfUnloaded: false);

    private bool TrySaveCore(bool throwIfUnloaded)
    {
        _logger.LogDebug($"Attempting to serialize to '{_filePath}'");

        _ioLock.Wait();
        try
        {
            if (_data is not { } data)
            {
                if (throwIfUnloaded)
                    throw new InvalidOperationException("Load must be called before Save()");
                return false;
            }

            try
            {
                Directory.CreateDirectory(_dirPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, $"Failed to create directory '{_dirPath}'");
                return false;
            }

            string tempPath = Path.Combine(_dirPath, $"{Guid.NewGuid()}.tmp");
            bool replaced = false;
            try
            {
                using (FileStream stream = new(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    Serialize(stream, data);

                // Atomically replace the old file
                if (_enableBackup && File.Exists(_filePath))
                    File.Replace(tempPath, _filePath, destinationBackupFileName: _backupPath);
                else
                    File.Move(tempPath, _filePath, overwrite: true);

                replaced = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, $"Failed to write '{_filePath}'");
                return false;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Failed to serialize object to '{_filePath}'");
                return false;
            }
            finally
            {
                if (!replaced && File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch { }
                }
            }

            return true;
        }
        finally
        {
            _ioLock.Release();
        }
    }
    protected abstract void Serialize(Stream stream, T data);
}
