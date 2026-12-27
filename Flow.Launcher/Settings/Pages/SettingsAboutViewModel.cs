using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Flow.Launcher.Core;
using Flow.Launcher.Core.UserSettings;
using Flow.Launcher.Interop.Shell;
using Flow.Launcher.PluginSDK.Logging;

namespace Flow.Launcher.Settings.Pages;

public partial class SettingsAboutViewModel(Logger<SettingsAboutViewModel> logger) : BaseSettingsPageViewModel
{
    private static readonly string[] SizeSuffixes = ["B", "KB", "MB", "GB", "TB", "PB"];
    private bool _sizeLoaded;

    public override string Title => "About";

    [ObservableProperty]
    public partial string CacheFolderSize { get; private set; } = "Clear Caches (...)";

    public static string Version => Constant.Version;

    public override void OnNavigatedTo()
    {
        if (_sizeLoaded)
            return;

        _sizeLoaded = true;
        _ = RefreshCacheFolderSizeAsync();
    }

    [RelayCommand]
    private async Task AskClearCacheFolderConfirmationAsync()
    {
        MessageBoxResult res = MessageBox.Show(
            "Are you sure you want to delete all caches?",
            "Clear Caches",
            MessageBoxButton.YesNo);

        if (res == MessageBoxResult.Yes)
        {
            bool cleared = await Task.Run(ClearCacheFolder);
            await RefreshCacheFolderSizeAsync();
            if (!cleared)
                MessageBox.Show("Failed to clear one or more files/folders. Check the log for more info");
        }
    }

    [RelayCommand]
    private void OpenSettingsFolder()
        => OpenFolder(DataLocation.SettingsDirectory);

    [RelayCommand]
    private void OpenCacheFolder()
        => OpenFolder(DataLocation.CacheDirectory);

    [RelayCommand]
    private void OpenLogsFolder()
        => OpenFolder(DataLocation.LogsDirectory);

    private void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            FileExplorerHelper.OpenFolder(path);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, $"Failed to open folder '{path}'");
        }
    }

    private async Task RefreshCacheFolderSizeAsync()
    {
        long size = await Task.Run(() =>
        {
            long total = 0;
            foreach (FileInfo file in EnumerateCacheFiles())
            {
                try
                {
                    total += file.Length;
                }
                catch
                {
                }
            }
            return total;
        });

        CacheFolderSize = $"Clear Caches ({BytesToReadableString(size)})";
    }

    private bool ClearCacheFolder()
    {
        bool success = true;

        foreach (FileInfo file in EnumerateCacheFiles())
        {
            try
            {
                file.Delete();
            }
            catch (Exception e)
            {
                logger.LogError(e, $"Failed to delete cache file: {file.Name}");
                success = false;
            }
        }

        if (Directory.Exists(DataLocation.CacheDirectory))
        {
            DirectoryInfo cacheRoot = new(DataLocation.CacheDirectory);
            foreach (DirectoryInfo dir in cacheRoot.EnumerateDirectories("*", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    dir.Delete(recursive: true);
                }
                catch (Exception e)
                {
                    logger.LogError(e, $"Failed to delete cache directory: {dir.Name}");
                    success = false;
                }
            }
        }

        return success;
    }

    private static IEnumerable<FileInfo> EnumerateCacheFiles()
    {
        if (!Directory.Exists(DataLocation.CacheDirectory))
            return [];

        return new DirectoryInfo(DataLocation.CacheDirectory)
            .EnumerateFiles("*", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true
            });
    }

    private static string BytesToReadableString(long bytes)
    {
        int index = 0;
        double size = bytes;

        while (Math.Abs(size) >= 1024 && index < SizeSuffixes.Length - 1)
        {
            size /= 1024;
            index++;
        }

        return $"{size:0.##} {SizeSuffixes[index]}";
    }
}
