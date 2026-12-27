using System.Globalization;
using System.IO;
using System.IO.Enumeration;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using PowerLauncher.Plugin.Explorer.Search;
using PowerLauncher.PluginSDK.Plugins;
using XamlAnimatedGif;

namespace PowerLauncher.Plugin.Explorer.Views;

[INotifyPropertyChanged]
public partial class PreviewPanel : UserControl
{
    private static readonly EnumerationOptions FolderSizeOptions = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint
    };

    public string FilePath { get; }
    public string FileName { get; }

    [ObservableProperty]
    public partial string FileSize { get; set; } = "Unknown";

    [ObservableProperty]
    public partial string CreatedAt { get; set; } = "";

    [ObservableProperty]
    public partial string LastModifiedAt { get; set; } = "";

    [ObservableProperty]
    public partial ImageSource? PreviewImage { get; set; }

    private readonly Settings _settings;
    private readonly PluginInitContext _context;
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

    public PreviewPanel(Settings settings, PluginInitContext context, string filePath, ResultType type)
    {
        _settings = settings;
        _context = context;
        FilePath = filePath;
        FileName = ResultManager.GetDisplayName(filePath);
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
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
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
                        FileSize = ResultManager.ToReadableSize(info.Length);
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
                _context.Logger.LogError(e, $"Failed to read metadata for file {filePath}");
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
                    _context.Logger.LogError(e, $"Failed to read metadata for folder {filePath}");
                    if (needCreated) CreatedAt = "Unknown";
                    if (needModified) LastModifiedAt = "Unknown";
                }
            }

            if (needSize)
            {
                CancellationTokenSource cts = new(TimeSpan.FromSeconds(3));
                _folderSizeCts = cts;
                _ = LoadFolderSizeAsync(filePath, cts);
            }
        }
    }

    private async Task LoadFolderSizeAsync(string filePath, CancellationTokenSource cts)
    {
        try
        {
            CancellationToken token = cts.Token;
            string sizeText = await Task.Run(() => GetFolderSize(filePath, token));
            if (!token.IsCancellationRequested)
                FileSize = sizeText;
        }
        finally
        {
            Interlocked.CompareExchange(ref _folderSizeCts, null, cts);
            cts.Dispose();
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
            if (!filePath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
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
            PreviewImage = await _context.ImageLoader.LoadAsync(FilePath, true);
        }
        catch (Exception e)
        {
            _context.Logger.LogError(e, $"Failed to load preview image for {FilePath}");
        }
    }

    private string GetFolderSize(string folderPath, CancellationToken token)
    {
        try
        {
            FileSystemEnumerable<long> sizes = new(
                folderPath,
                (ref FileSystemEntry entry) =>
                {
                    token.ThrowIfCancellationRequested();
                    return entry.IsDirectory ? 0L : entry.Length;
                },
                FolderSizeOptions);

            long total = 0;
            foreach (long fileLength in sizes)
                total += fileLength;

            return ResultManager.ToReadableSize(total);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            _context.Logger.LogError($"Folder not found: {folderPath}");
            return "Unknown";
        }
        catch (UnauthorizedAccessException)
        {
            _context.Logger.LogError($"Access denied to folder: {folderPath}");
            return "Unknown";
        }
        catch (OperationCanceledException)
        {
            return "Unknown";
        }
        catch (Exception e)
        {
            _context.Logger.LogError(e, $"Failed to get folder size for {folderPath}");
            return "Unknown";
        }
    }

    private static string GetFileAge(DateTime fileDateTime)
        => GetFileAge(fileDateTime, DateTime.Now);

    internal static string GetFileAge(DateTime fileDateTime, DateTime now)
    {
        TimeSpan difference = now - fileDateTime;

        if (difference.TotalDays < 1)
            return "Today";

        int days = (int)difference.TotalDays;
        if (days < 30)
            return days == 1 ? "1 day ago" : $"{days} days ago";

        int monthsDiff = (now.Year - fileDateTime.Year) * 12 + now.Month - fileDateTime.Month;
        if (now.Day < fileDateTime.Day)
            monthsDiff--;

        if (monthsDiff <= 1)
            return "1 month ago";
        if (monthsDiff < 12)
            return $"{monthsDiff} months ago";

        int yearsDiff = monthsDiff / 12;
        return yearsDiff == 1 ? "1 year ago" : $"{yearsDiff} years ago";
    }
}
