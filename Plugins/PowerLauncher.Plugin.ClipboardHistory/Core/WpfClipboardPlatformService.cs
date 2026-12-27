using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PowerLauncher.Interop;
using PowerLauncher.PluginSDK.API;
using PowerLauncher.PluginSDK.Logging;

namespace PowerLauncher.Plugin.ClipboardHistory.Core;

internal sealed class WpfClipboardPlatformService(Logger logger, IClipboardAPI clipboard) : IClipboardPlatformService
{
    private const int ThumbnailMaxWidth = 520;
    private const int ThumbnailMaxHeight = 200;
    private const int MaxClipboardRetries = 6;
    private const int RetryDelayMs = 35;

    public uint LastWrittenSequenceNumber { get; private set; }

    public uint GetClipboardSequenceNumber() => ClipboardMonitor.GetSequenceNumber();

    public nint GetForegroundWindow() => WindowHelper.GetForegroundWindow();

    public async Task<ClipboardEntry?> ReadCurrentClipboardAsync(CancellationToken cancellationToken = default)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted)
            return null;

        for (int attempt = 1; attempt <= MaxClipboardRetries; attempt++)
        {
            if (cancellationToken.IsCancellationRequested || dispatcher.HasShutdownStarted)
                return null;

            (bool succeeded, ClipboardEntry? entry) = await dispatcher.InvokeAsync(TryReadClipboardOnUiThread);
            if (succeeded)
                return entry;

            if (attempt < MaxClipboardRetries)
            {
                try
                {
                    await Task.Delay(RetryDelayMs, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return null;
                }
            }
        }

        return null;
    }

    public async Task<bool> WriteEntryAsync(ClipboardEntry entry, CancellationToken cancellationToken = default)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted)
            return false;

        for (int attempt = 1; attempt <= MaxClipboardRetries; attempt++)
        {
            if (cancellationToken.IsCancellationRequested || dispatcher.HasShutdownStarted)
                return false;

            bool succeeded = await dispatcher.InvokeAsync(() => TryWriteEntryOnUiThread(entry));
            if (succeeded)
                return true;

            if (attempt < MaxClipboardRetries)
            {
                try
                {
                    await Task.Delay(RetryDelayMs, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
            }
        }

        return false;
    }

    public async Task PasteToWindowAsync(
        nint targetForegroundHwnd,
        bool waitForMainWindowHide = false,
        Func<bool>? isMainWindowVisible = null)
    {
        if (waitForMainWindowHide && isMainWindowVisible is not null)
        {
            for (int i = 0; i < 15 && isMainWindowVisible(); i++)
                await Task.Delay(15).ConfigureAwait(false);
        }

        if (targetForegroundHwnd != 0 && WindowHelper.GetForegroundWindow() != targetForegroundHwnd)
            WindowHelper.SetForegroundWindow(targetForegroundHwnd);

        // Give Windows a brief moment to settle focus in the target app before simulating Ctrl+V
        await Task.Delay(55).ConfigureAwait(false);

        clipboard.SimulatePaste();
    }

    private (bool Succeeded, ClipboardEntry? Entry) TryReadClipboardOnUiThread()
    {
        try
        {
            // 1. File drop list (copied files/folders from Explorer)
            if (Clipboard.ContainsFileDropList())
            {
                StringCollection files = Clipboard.GetFileDropList();
                if (files is { Count: > 0 })
                {
                    List<string> paths = new(files.Count);
                    foreach (string? file in files)
                    {
                        if (!string.IsNullOrWhiteSpace(file))
                            paths.Add(file);
                    }

                    if (paths.Count > 0)
                        return (true, ClipboardEntry.CreateFiles(paths));
                }
            }

            // 2. Non-whitespace plain text (checked before image so Excel/Word text selections stay text)
            if (Clipboard.ContainsText(TextDataFormat.UnicodeText) || Clipboard.ContainsText())
            {
                string text = Clipboard.ContainsText(TextDataFormat.UnicodeText)
                    ? Clipboard.GetText(TextDataFormat.UnicodeText)
                    : Clipboard.GetText();

                if (!string.IsNullOrWhiteSpace(text))
                    return (true, ClipboardEntry.CreateText(text));
            }

            // 3. Images (prefer PNG stream when present to preserve alpha transparency, fallback to Bitmap/DIB)
            IDataObject? dataObject = Clipboard.GetDataObject();
            if (dataObject is not null && dataObject.GetDataPresent("PNG"))
            {
                object? pngObj = dataObject.GetData("PNG");
                if (pngObj is MemoryStream pngStream && pngStream.Length > 0)
                {
                    byte[] pngBytes;
                    using (pngStream)
                        pngBytes = pngStream.ToArray();

                    if (TryCreateImageEntryFromPng(pngBytes, out ClipboardEntry? pngEntry))
                        return (true, pngEntry);
                }
            }

            if (Clipboard.ContainsImage())
            {
                BitmapSource? bitmap = Clipboard.GetImage();
                if (bitmap is not null && bitmap.PixelWidth > 0 && bitmap.PixelHeight > 0)
                {
                    byte[] pngBytes = EncodeToPngBytes(bitmap);
                    BitmapSource? thumbnail = CreateFrozenThumbnailFromPng(pngBytes, bitmap.PixelWidth, bitmap.PixelHeight);
                    return (true, ClipboardEntry.CreateImage(pngBytes, bitmap.PixelWidth, bitmap.PixelHeight, thumbnail));
                }
            }

            return (true, null);
        }
        catch (Exception ex)
        {
            logger.LogDebug($"Clipboard read attempt failed (likely locked): {ex.Message}");
            return (false, null);
        }
    }

    private bool TryWriteEntryOnUiThread(ClipboardEntry entry)
    {
        try
        {
            switch (entry.Kind)
            {
                case ClipboardEntryKind.Text when entry.Text is not null:
                    Clipboard.SetText(entry.Text, TextDataFormat.UnicodeText);
                    break;

                case ClipboardEntryKind.Files when entry.FilePaths.Count > 0:
                    StringCollection collection = [];
                    foreach (string path in entry.FilePaths)
                        collection.Add(path);
                    Clipboard.SetFileDropList(collection);
                    break;

                case ClipboardEntryKind.Image when entry.ImagePngBytes is { Length: > 0 }:
                    {
                        BitmapSource? decoded = entry.DecodeFullImage();
                        if (decoded is null)
                            return false;

                        DataObject data = new();
                        data.SetImage(decoded);
                        using MemoryStream pngStream = new(entry.ImagePngBytes, writable: false);
                        data.SetData("PNG", pngStream);
                        Clipboard.SetDataObject(data, copy: true);
                        break;
                    }

                default:
                    return false;
            }

            LastWrittenSequenceNumber = ClipboardMonitor.GetSequenceNumber();
            return true;
        }
        catch (Exception ex)
        {
            logger.LogDebug($"Clipboard write attempt failed (likely locked): {ex.Message}");
            return false;
        }
    }

    private static bool TryCreateImageEntryFromPng(byte[] pngBytes, out ClipboardEntry? entry)
    {
        try
        {
            using MemoryStream headerStream = new(pngBytes, writable: false);
            PngBitmapDecoder decoder = new(
                headerStream,
                BitmapCreateOptions.DelayCreation,
                BitmapCacheOption.None);

            if (decoder.Frames.Count == 0)
            {
                entry = null;
                return false;
            }

            int width = decoder.Frames[0].PixelWidth;
            int height = decoder.Frames[0].PixelHeight;
            if (width <= 0 || height <= 0)
            {
                entry = null;
                return false;
            }

            BitmapSource? thumbnail = CreateFrozenThumbnailFromPng(pngBytes, width, height);
            entry = ClipboardEntry.CreateImage(pngBytes, width, height, thumbnail);
            return true;
        }
        catch
        {
            entry = null;
            return false;
        }
    }

    private static byte[] EncodeToPngBytes(BitmapSource source)
    {
        BitmapSource normalized = source;
        if (source.Format != PixelFormats.Bgra32 && source.Format != PixelFormats.Pbgra32)
        {
            FormatConvertedBitmap converted = new();
            converted.BeginInit();
            converted.Source = source;
            converted.DestinationFormat = PixelFormats.Bgra32;
            converted.EndInit();
            converted.Freeze();
            normalized = converted;
        }

        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(normalized));
        using MemoryStream ms = new();
        encoder.Save(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// Decodes a crisp, self-contained frozen thumbnail directly from PNG bytes using WIC high-quality downscaling
    /// without retaining a reference to the uncompressed full-resolution bitmap.
    /// </summary>
    internal static BitmapSource? CreateFrozenThumbnailFromPng(byte[] pngBytes, int pixelWidth, int pixelHeight)
    {
        if (pngBytes.Length == 0 || pixelWidth <= 0 || pixelHeight <= 0)
            return null;

        double scaleX = ThumbnailMaxWidth / (double)pixelWidth;
        double scaleY = ThumbnailMaxHeight / (double)pixelHeight;
        double scale = Math.Min(1.0, Math.Min(scaleX, scaleY));

        using MemoryStream ms = new(pngBytes, writable: false);
        BitmapImage thumbnail = new();
        thumbnail.BeginInit();
        thumbnail.CacheOption = BitmapCacheOption.OnLoad;
        thumbnail.StreamSource = ms;
        if (scale < 1.0)
            thumbnail.DecodePixelWidth = Math.Max(1, (int)Math.Round(pixelWidth * scale));
        thumbnail.EndInit();
        thumbnail.Freeze();
        return thumbnail;
    }
}
