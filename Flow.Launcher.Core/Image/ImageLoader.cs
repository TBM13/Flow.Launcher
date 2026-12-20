using System.Collections.Concurrent;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Flow.Launcher.Interop.Files;
using Flow.Launcher.Interop.Shell;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Logging;

namespace Flow.Launcher.Core.Image;

public class ImageLoader : IImageLoader
{
    private readonly Logger<ImageLoader> _logger;

    private readonly ImageCache<string> _pathCache = new(smallCapacity: 400, fullCapacity: 100, StringComparer.OrdinalIgnoreCase);
    private readonly ImageCache<int> _iconIndexCache = new(smallCapacity: 250, fullCapacity: 100);
    private readonly ConcurrentDictionary<(string Path, bool LoadFullImage), Lazy<Task<ImageSource>>> _inFlightLoads =
        new(PathLoadKeyComparer.Instance);
    private readonly ConcurrentDictionary<(int IconIndex, bool LoadFullImage), Lazy<Task<(ImageSource Image, bool Cacheable)>>> _inFlightIconIndexLoads = new();

    private sealed class PathLoadKeyComparer : IEqualityComparer<(string Path, bool LoadFullImage)>
    {
        public static readonly PathLoadKeyComparer Instance = new();

        public bool Equals((string Path, bool LoadFullImage) x, (string Path, bool LoadFullImage) y)
            => x.LoadFullImage == y.LoadFullImage && StringComparer.OrdinalIgnoreCase.Equals(x.Path, y.Path);

        public int GetHashCode((string Path, bool LoadFullImage) obj)
            => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Path), obj.LoadFullImage);
    }

    // TODO: Consider DPI and/or make this customizable in settings
    public const int SmallIconSize = 64;
    public const int FullIconSize = 128;
    public const int FullImageSize = 384;
    public ImageSource GenericImageIcon { get; }
    public ImageSource GenericProgramIcon { get; }
    public ImageSource LoadingIcon { get; }

    public ImageLoader(Logger<ImageLoader> logger)
    {
        _logger = logger;

        // Load default icons
        // TODO: Maybe integrate them into the app itself?
        GenericImageIcon = LoadFullBitmap(NormalizePath(Constant.ImageIcon));
        GenericProgramIcon = LoadFullBitmap(NormalizePath(Constant.MissingImgIcon));
        LoadingIcon = LoadFullBitmap(NormalizePath(Constant.LoadingImgIcon));
    }

    /// <summary>
    /// Gets the full (absolute) path for the given path, resolving relative paths against Flow's directory.
    /// </summary>
    private static bool TryNormalizePath(string path, out string normalizedPath)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            normalizedPath = string.Empty;
            return false;
        }

        try
        {
            string expanded = path.Contains('%') ? Environment.ExpandEnvironmentVariables(path) : path;
            if (TrySplitIconPath(expanded, out string filePath, out int iconIndex))
            {
                filePath = Path.GetFullPath(filePath, Constant.ProgramDirectory);
                normalizedPath = $"{filePath},{iconIndex}";
                return true;
            }

            normalizedPath = Path.GetFullPath(expanded, Constant.ProgramDirectory);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            normalizedPath = string.Empty;
            return false;
        }
    }

    private static string NormalizePath(string path)
        => TryNormalizePath(path, out string normalizedPath) ? normalizedPath : path;

    private static bool TrySplitIconPath(string path, out string filePath, out int iconIndex)
    {
        int commaIndex = path.LastIndexOf(',');
        if (commaIndex > 0 && int.TryParse(path.AsSpan(commaIndex + 1), out iconIndex))
        {
            ReadOnlySpan<char> fileSpan = path.AsSpan(0, commaIndex).Trim();
            if (Path.HasExtension(fileSpan))
            {
                filePath = fileSpan.ToString();
                return true;
            }
        }

        filePath = string.Empty;
        iconIndex = 0;
        return false;
    }

    /// <inheritdoc/>
    public ValueTask<ImageSource> LoadAsync(
        string path, bool loadFullImage = false)
    {
        if (string.IsNullOrWhiteSpace(path))
            return new(GenericProgramIcon);

        // Fast path: probe cache directly before allocating/normalizing
        if (_pathCache.TryGetValue(path, loadFullImage, out ImageSource? cachedImage))
            return new(cachedImage);

        if (!TryNormalizePath(path, out string normalizedPath))
            return new(GenericProgramIcon);

        bool isAlias = !ReferenceEquals(normalizedPath, path)
            && !string.Equals(normalizedPath, path, StringComparison.OrdinalIgnoreCase);

        if (isAlias && _pathCache.TryGetValue(normalizedPath, loadFullImage, out cachedImage))
        {
            _pathCache[path, loadFullImage] = cachedImage;
            return new(cachedImage);
        }

        return new(LoadFromDiskAsync(path, normalizedPath, isAlias, loadFullImage));
    }

    private Task<ImageSource> LoadFromDiskAsync(string rawPath, string normalizedPath, bool isAlias, bool loadFullImage)
    {
        var key = (normalizedPath, loadFullImage);
        // Create a lazy task that will load the image
        // (or get the existing task if the image is already being loaded)
        var lazyTask = _inFlightLoads.GetOrAdd(
            key,
            static (k, state) => new Lazy<Task<ImageSource>>(async () =>
            {
                try
                {
                    (ImageSource img, bool cacheable) = await state.Self.LoadImageAsync(k.Path, k.LoadFullImage).ConfigureAwait(false);
                    if (cacheable)
                    {
                        state.Self._pathCache[k.Path, k.LoadFullImage] = img;
                        if (state.IsAlias)
                            state.Self._pathCache[state.RawPath, k.LoadFullImage] = img;
                    }
                    return img;
                }
                finally
                {
                    state.Self._inFlightLoads.TryRemove(k, out _);
                }
            }),
            (Self: this, RawPath: rawPath, IsAlias: isAlias));

        // Load image or wait for it to load if it is already being loaded
        return lazyTask.Value;
    }

    private async Task<(ImageSource Image, bool Cacheable)> LoadImageAsync(string normalizedPath, bool loadFullImage = false)
    {
        int iconSize = loadFullImage ? FullIconSize : SmallIconSize;

        if (TrySplitIconPath(normalizedPath, out string iconFilePath, out int customIconIndex))
        {
            try
            {
                BitmapSource? extracted = await Task.Run(
                    () => ShellImageHelper.ExtractIcon(iconFilePath, customIconIndex, iconSize, iconSize)).ConfigureAwait(false);
                if (extracted is not null)
                    return (extracted, true);
            }
            catch (Exception e)
            {
                _logger.LogError(e, $"Failed to extract icon '{normalizedPath}'");
            }

            return (GenericProgramIcon, false);
        }

        ReadOnlySpan<char> extension = Path.GetExtension(normalizedPath);

        // For media files, load the thumbnail directly (avoids full-resolution WPF bitmap RAM spikes)
        if (FileHelper.IsMediaExtension(extension))
        {
            int targetSize = loadFullImage ? FullImageSize : iconSize;
            ShellItemImageFlags flags = loadFullImage ? ShellItemImageFlags.ThumbnailOnly : ShellItemImageFlags.Default;
            try
            {
                ImageSource thumb = await ShellImageHelper.GetThumbnailOrIconAsync(
                    normalizedPath, targetSize, targetSize, flags).ConfigureAwait(false);
                return (thumb, true);
            }
            catch (Exception e)
            {
                _logger.LogError(e, $"Failed to get thumbnail of file '{normalizedPath}'");
                return (GenericImageIcon, false);
            }
        }
        // For other files, load the icon (no thumbnails)
        else
        {
            // For internet shortcut files, try to load its custom icon first
            if (extension.Equals(InternetShortcutHelper.INTERNET_SHORTCUT_EXTENSION, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    BitmapSource? customIcon = await Task.Run(() =>
                    {
                        InternetShortcutInfo info = InternetShortcutHelper.Parse(normalizedPath);
                        return info.IconFile is not null
                            ? InternetShortcutHelper.GetCustomIcon(info, iconSize, iconSize)
                            : null;
                    }).ConfigureAwait(false);

                    if (customIcon is not null)
                        return (customIcon, true);
                }
                catch (Exception e)
                {
                    _logger.LogError(e, $"Failed to get custom icon of internet shortcut '{normalizedPath}'");
                }

                // Fallback to normal icon loading
            }

            // Get the icon index of the file and check if it is cached
            var iconIndexes = await ShellImageHelper.GetIconIndexAsync(normalizedPath).ConfigureAwait(false);
            if (iconIndexes is not (int iconIndex, int _))
            {
                // The path is likely invalid
                _logger.LogError($"Failed to get icon index of file '{normalizedPath}'");
                return (GenericProgramIcon, false);
            }

            // TODO: GetThumbnailOrIcon does not add overlays. Figure out what to do
            // If the base icon is already cached, return it to avoid multiple copies in memory
            if (_iconIndexCache.TryGetValue(iconIndex, loadFullImage, out ImageSource? cachedIcon))
                return (cachedIcon, true);

            var indexKey = (iconIndex, loadFullImage);
            var lazyIconTask = _inFlightIconIndexLoads.GetOrAdd(
                indexKey,
                static (k, state) => new Lazy<Task<(ImageSource Image, bool Cacheable)>>(async () =>
                {
                    try
                    {
                        if (state.Self._iconIndexCache.TryGetValue(k.IconIndex, k.LoadFullImage, out ImageSource? existing))
                            return (existing, true);

                        state.Self._logger.LogDebug($"Obtaining icon of '{state.Path}' (index {k.IconIndex})");
                        ImageSource loaded = await ShellImageHelper.GetThumbnailOrIconAsync(
                            state.Path, state.IconSize, state.IconSize, ShellItemImageFlags.IconOnly).ConfigureAwait(false);

                        state.Self._iconIndexCache[k.IconIndex, k.LoadFullImage] = loaded;
                        return (loaded, true);
                    }
                    catch (Exception e)
                    {
                        state.Self._logger.LogError(e, $"Failed to get icon of '{state.Path}'");
                        return (state.Self.GenericProgramIcon, false);
                    }
                    finally
                    {
                        state.Self._inFlightIconIndexLoads.TryRemove(k, out _);
                    }
                }),
                (Self: this, Path: normalizedPath, IconSize: iconSize));

            return await lazyIconTask.Value.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Loads the given image with its full resolution
    /// (capped by <see cref="FullImageSize"/> to avoid excessive memory usage).
    /// </summary>
    /// <remarks>This function may cause RAM usage spikes.</remarks>
    private ImageSource LoadFullBitmap(string path)
    {
        try
        {
            // Use a stream instead of Uri to avoid WPF internally caching the full image
            // and increasing memory usage
            using FileStream fs = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);

            // Peek at the image dimensions. Contrain the biggest dimension to FullImageSize
            BitmapDecoder decoder = BitmapDecoder.Create(
                fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            BitmapFrame frame = decoder.Frames[0];
            int decodedWidth = 0, decodedHeight = 0;
            if (frame.PixelWidth > FullImageSize || frame.PixelHeight > FullImageSize)
            {
                if (frame.PixelWidth > frame.PixelHeight)
                    decodedWidth = FullImageSize;
                else
                    decodedHeight = FullImageSize;
            }

            fs.Position = 0;

            BitmapImage image = new();
            image.BeginInit();
            image.StreamSource = fs;
            image.CacheOption = BitmapCacheOption.OnLoad;
            // We don't care about color accuracy so skip color profile for performance
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;

            if (decodedWidth > 0)
                image.DecodePixelWidth = decodedWidth;
            else if (decodedHeight > 0)
                image.DecodePixelHeight = decodedHeight;

            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e)
        {
            _logger.LogError(e, $"Failed to load full image '{path}'");
            if (GenericImageIcon is null)
            {
                // GenericImageIcon might be null since this function is called
                // from the constructor
                BitmapSource fallback = BitmapSource.Create(
                    1, 1, 96, 96, PixelFormats.Indexed1, BitmapPalettes.BlackAndWhite, new byte[] { 128 }, 1);

                fallback.Freeze();
                return fallback;
            }

            return GenericImageIcon;
        }
    }
}
