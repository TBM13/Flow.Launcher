using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.IO.Enumeration;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Flow.Launcher.Plugin.Explorer.Search;
using XamlAnimatedGif;

namespace Flow.Launcher.Plugin.Explorer.Views;

[INotifyPropertyChanged]
public partial class PreviewPanel : UserControl
{
    public string FilePath { get; }
    public string FileName { get; }

    [ObservableProperty]
    private string _fileSize = "Unknown";

    [ObservableProperty]
    private string _createdAt = "";

    [ObservableProperty]
    private string _lastModifiedAt = "";

    [ObservableProperty]
    private ImageSource _previewImage = new BitmapImage();

    private readonly Settings _settings;
    private readonly Uri? _gifUri;
    private CancellationTokenSource? _folderSizeCts;
    private bool _hasAnimationError;
    private bool _staticImageLoaded;

    public Visibility FileSizeVisibility => _settings.ShowFileSizeInPreviewPanel
        ? Visibility.Visible
        : Visibility.Collapsed;
    public Visibility CreatedAtVisibility => _settings.ShowCreatedDateInPreviewPanel
        ? Visibility.Visible
        : Visibility.Collapsed;
    public Visibility LastModifiedAtVisibility => _settings.ShowModifiedDateInPreviewPanel
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Visibility FileInfoVisibility =>
        _settings.ShowFileSizeInPreviewPanel ||
        _settings.ShowCreatedDateInPreviewPanel ||
        _settings.ShowModifiedDateInPreviewPanel
        ? Visibility.Visible
        : Visibility.Collapsed;

    public PreviewPanel(Settings settings, string filePath, ResultType type)
    {
        _settings = settings;
        FilePath = filePath;
        FileName = Path.GetFileName(filePath);
        _gifUri = TryResolveGifUri(filePath, type);

        InitializeComponent();

        GifPreviewImage.Loaded += OnGifPreviewImageLoaded;
        GifPreviewImage.Unloaded += OnGifPreviewImageUnloaded;
        GifPreviewImage.IsVisibleChanged += OnGifPreviewImageIsVisibleChanged;
        Unloaded += OnPreviewPanelUnloaded;

        PopulateMetadata(filePath, type);

        if (_gifUri is not null)
        {
            StaticPreviewImage.Visibility = Visibility.Collapsed;
            GifPreviewImage.Visibility = Visibility.Visible;
        }
        else
        {
            _staticImageLoaded = true;
            _ = LoadImageAsync();
        }
    }

    private void OnPreviewPanelUnloaded(object sender, RoutedEventArgs e)
    {
        CancellationTokenSource? cts = Interlocked.Exchange(ref _folderSizeCts, null);
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        }
    }

    private void PopulateMetadata(string filePath, ResultType type)
    {
        bool needSize = _settings.ShowFileSizeInPreviewPanel;
        bool needCreated = _settings.ShowCreatedDateInPreviewPanel;
        bool needModified = _settings.ShowModifiedDateInPreviewPanel;

        if (!needSize && !needCreated && !needModified)
            return;

        if (type == ResultType.File)
        {
            try
            {
                FileInfo info = new(filePath);
                if (info.Exists)
                {
                    if (needSize)
                        FileSize = ResultManager.ToReadableSize(info.Length, 2);
                    if (needCreated)
                        CreatedAt = FormatTimestamp(info.CreationTime);
                    if (needModified)
                        LastModifiedAt = FormatTimestamp(info.LastWriteTime);
                }
                else
                {
                    if (needSize) FileSize = "Unknown";
                    if (needCreated) CreatedAt = "Unknown";
                    if (needModified) LastModifiedAt = "Unknown";
                }
            }
            catch (Exception e)
            {
                Main.Context.Logger.LogError(e, $"Failed to read metadata for file {filePath}");
                if (needSize) FileSize = "Unknown";
                if (needCreated) CreatedAt = "Unknown";
                if (needModified) LastModifiedAt = "Unknown";
            }
        }
        else
        {
            if (needCreated || needModified)
            {
                try
                {
                    DirectoryInfo dirInfo = new(filePath);
                    if (dirInfo.Exists)
                    {
                        if (needCreated)
                            CreatedAt = FormatTimestamp(dirInfo.CreationTime);
                        if (needModified)
                            LastModifiedAt = FormatTimestamp(dirInfo.LastWriteTime);
                    }
                    else
                    {
                        if (needCreated) CreatedAt = "Unknown";
                        if (needModified) LastModifiedAt = "Unknown";
                    }
                }
                catch (Exception e)
                {
                    Main.Context.Logger.LogError(e, $"Failed to read metadata for folder {filePath}");
                    if (needCreated) CreatedAt = "Unknown";
                    if (needModified) LastModifiedAt = "Unknown";
                }
            }

            if (needSize)
            {
                CancellationTokenSource cts = new(TimeSpan.FromSeconds(3));
                _folderSizeCts = cts;
                CancellationToken token = cts.Token;

                _ = Task.Run(() =>
                {
                    string sizeText = GetFolderSize(filePath, token);
                    if (!token.IsCancellationRequested)
                        FileSize = sizeText;
                }, token);
            }
        }
    }

    private string FormatTimestamp(DateTime timestamp)
    {
        string formattedDate = timestamp.ToString(
            $"{_settings.PreviewPanelDateFormat} {_settings.PreviewPanelTimeFormat}",
            CultureInfo.CurrentCulture);
        return _settings.ShowFileAgeInPreviewPanel
            ? $"{GetFileAge(timestamp)} - {formattedDate}"
            : formattedDate;
    }

    private void OnGifPreviewImageLoaded(object sender, RoutedEventArgs e)
    {
        UpdateGifPreview();
    }

    private void OnGifPreviewImageUnloaded(object sender, RoutedEventArgs e)
    {
        ClearGifSource();
    }

    private void OnGifPreviewImageIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if ((bool)e.NewValue)
            UpdateGifPreview();
        else
            ClearGifSource();
    }

    private void GifPreviewImage_OnAnimationError(DependencyObject sender, AnimationErrorEventArgs e)
    {
        if (AnimationBehavior.GetSourceUri(GifPreviewImage) is null)
            return;

        _hasAnimationError = true;
        ClearGifSource();
        GifPreviewImage.Visibility = Visibility.Collapsed;
        StaticPreviewImage.Visibility = Visibility.Visible;

        if (!_staticImageLoaded)
        {
            _staticImageLoaded = true;
            _ = LoadImageAsync();
        }
    }

    private void UpdateGifPreview()
    {
        if (_hasAnimationError || _gifUri is null)
        {
            ClearGifSource();
            return;
        }

        if (GifPreviewImage.IsLoaded && GifPreviewImage.IsVisible)
            SetGifSource(_gifUri);
        else
            ClearGifSource();
    }

    private void SetGifSource(Uri gifUri)
    {
        if (!Equals(AnimationBehavior.GetSourceUri(GifPreviewImage), gifUri))
            AnimationBehavior.SetSourceUri(GifPreviewImage, gifUri);
    }

    private void ClearGifSource()
    {
        if (AnimationBehavior.GetSourceUri(GifPreviewImage) is not null)
            AnimationBehavior.SetSourceUri(GifPreviewImage, null);
    }

    private static Uri? TryResolveGifUri(string filePath, ResultType type)
    {
        if (type != ResultType.File || string.IsNullOrWhiteSpace(filePath))
            return null;

        try
        {
            if (!Path.GetExtension(filePath).Equals(".gif", StringComparison.OrdinalIgnoreCase))
                return null;

            if (!File.Exists(filePath))
                return null;

            return new Uri(filePath, UriKind.Absolute);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task LoadImageAsync()
    {
        try
        {
            PreviewImage = await Main.Context.API.ImageLoader.LoadAsync(FilePath, true).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Main.Context.Logger.LogError(e, $"Failed to load preview image for {FilePath}");
        }
    }

    public string GetFileSize(string filePath)
    {
        try
        {
            var fileInfo = new FileInfo(filePath);
            return ResultManager.ToReadableSize(fileInfo.Length, 2);
        }
        catch (FileNotFoundException)
        {
            Main.Context.Logger.LogError($"File not found: {filePath}");
            return "Unknown";
        }
        catch (UnauthorizedAccessException)
        {
            Main.Context.Logger.LogError($"Access denied to file: {filePath}");
            return "Unknown";
        }
        catch (Exception e)
        {
            Main.Context.Logger.LogError(e, $"Failed to get file size for {filePath}");
            return "Unknown";
        }
    }

    public static string GetFileCreatedAt(string filePath, string previewPanelDateFormat, string previewPanelTimeFormat, bool showFileAgeInPreviewPanel)
    {
        try
        {
            var createdDate = File.GetCreationTime(filePath);
            var formattedDate = createdDate.ToString(
                $"{previewPanelDateFormat} {previewPanelTimeFormat}",
                CultureInfo.CurrentCulture
            );

            var result = formattedDate;
            if (showFileAgeInPreviewPanel) result = $"{GetFileAge(createdDate)} - {formattedDate}";
            return result;
        }
        catch (FileNotFoundException)
        {
            Main.Context.Logger.LogError($"File not found: {filePath}");
            return "Unknown";
        }
        catch (UnauthorizedAccessException)
        {
            Main.Context.Logger.LogError($"Access denied to file: {filePath}");
            return "Unknown";
        }
        catch (Exception e)
        {
            Main.Context.Logger.LogError(e, $"Failed to get file created date for {filePath}");
            return "Unknown";
        }
    }

    public static string GetFileLastModifiedAt(string filePath, string previewPanelDateFormat, string previewPanelTimeFormat, bool showFileAgeInPreviewPanel)
    {
        try
        {
            var lastModifiedDate = File.GetLastWriteTime(filePath);
            var formattedDate = lastModifiedDate.ToString(
                $"{previewPanelDateFormat} {previewPanelTimeFormat}",
                CultureInfo.CurrentCulture
            );

            var result = formattedDate;
            if (showFileAgeInPreviewPanel) result = $"{GetFileAge(lastModifiedDate)} - {formattedDate}";
            return result;
        }
        catch (FileNotFoundException)
        {
            Main.Context.Logger.LogError($"File not found: {filePath}");
            return "Unknown";
        }
        catch (UnauthorizedAccessException)
        {
            Main.Context.Logger.LogError($"Access denied to file: {filePath}");
            return "Unknown";
        }
        catch (Exception e)
        {
            Main.Context.Logger.LogError(e, $"Failed to get file modified date for {filePath}");
            return "Unknown";
        }
    }

    public static string GetFolderSize(string folderPath)
    {
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        return GetFolderSize(folderPath, timeoutCts.Token);
    }

    public static string GetFolderSize(string folderPath, CancellationToken token)
    {
        try
        {
            EnumerationOptions options = new()
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            };

            FileSystemEnumerable<long> sizes = new(
                folderPath,
                (ref FileSystemEntry entry) =>
                {
                    token.ThrowIfCancellationRequested();
                    return entry.IsDirectory ? 0L : entry.Length;
                },
                options);

            long total = 0;
            foreach (long fileLength in sizes)
                total += fileLength;

            return ResultManager.ToReadableSize(total, 2);
        }
        catch (FileNotFoundException)
        {
            Main.Context.Logger.LogError($"Folder not found: {folderPath}");
            return "Unknown";
        }
        catch (DirectoryNotFoundException)
        {
            Main.Context.Logger.LogError($"Folder not found: {folderPath}");
            return "Unknown";
        }
        catch (UnauthorizedAccessException)
        {
            Main.Context.Logger.LogError($"Access denied to folder: {folderPath}");
            return "Unknown";
        }
        catch (OperationCanceledException)
        {
            return "Unknown";
        }
        catch (Exception e)
        {
            Main.Context.Logger.LogError(e, $"Failed to get folder size for {folderPath}");
            return "Unknown";
        }
    }

    public static string GetFolderCreatedAt(string folderPath, string previewPanelDateFormat, string previewPanelTimeFormat, bool showFileAgeInPreviewPanel)
    {
        try
        {
            var createdDate = Directory.GetCreationTime(folderPath);
            var formattedDate = createdDate.ToString(
                $"{previewPanelDateFormat} {previewPanelTimeFormat}",
                CultureInfo.CurrentCulture
            );

            var result = formattedDate;
            if (showFileAgeInPreviewPanel) result = $"{GetFileAge(createdDate)} - {formattedDate}";
            return result;
        }
        catch (FileNotFoundException)
        {
            Main.Context.Logger.LogError($"Folder not found: {folderPath}");
            return "Unknown";
        }
        catch (UnauthorizedAccessException)
        {
            Main.Context.Logger.LogError($"Access denied to folder: {folderPath}");
            return "Unknown";
        }
        catch (Exception e)
        {
            Main.Context.Logger.LogError(e, $"Failed to get folder created date for {folderPath}");
            return "Unknown";
        }
    }

    public static string GetFolderLastModifiedAt(string folderPath, string previewPanelDateFormat, string previewPanelTimeFormat, bool showFileAgeInPreviewPanel)
    {
        try
        {
            var lastModifiedDate = Directory.GetLastWriteTime(folderPath);
            var formattedDate = lastModifiedDate.ToString(
                $"{previewPanelDateFormat} {previewPanelTimeFormat}",
                CultureInfo.CurrentCulture
            );

            var result = formattedDate;
            if (showFileAgeInPreviewPanel) result = $"{GetFileAge(lastModifiedDate)} - {formattedDate}";
            return result;
        }
        catch (FileNotFoundException)
        {
            Main.Context.Logger.LogError($"Folder not found: {folderPath}");
            return "Unknown";
        }
        catch (UnauthorizedAccessException)
        {
            Main.Context.Logger.LogError($"Access denied to folder: {folderPath}");
            return "Unknown";
        }
        catch (Exception e)
        {
            Main.Context.Logger.LogError(e, $"Failed to get folder modified date for {folderPath}");
            return "Unknown";
        }
    }

    private static string GetFileAge(DateTime fileDateTime)
    {
        var now = DateTime.Now;
        var difference = now - fileDateTime;

        if (difference.TotalDays < 1)
            return "Today";
        if (difference.TotalDays < 30)
            return $"{(int)difference.TotalDays} days ago";

        var monthsDiff = (now.Year - fileDateTime.Year) * 12 + now.Month - fileDateTime.Month;
        if (monthsDiff == 1)
            return "1 month ago";
        if (monthsDiff < 12)
            return $"{monthsDiff} months ago";

        var yearsDiff = now.Year - fileDateTime.Year;
        if (now.Month < fileDateTime.Month || (now.Month == fileDateTime.Month && now.Day < fileDateTime.Day))
            yearsDiff--;

        return yearsDiff == 1 ? "1 year ago" : $"{yearsDiff} years ago";
    }
}
