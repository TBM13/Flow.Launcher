using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;

namespace Flow.Launcher.Interop;

/// <summary>
/// Fast, reusable GDI screen pixel and region sampler using a cached 32bpp DIB section.
/// </summary>
public sealed class ScreenColorSampler : IDisposable
{
    private HDC _memoryDc;
    private HBITMAP _dibBitmap;
    private HGDIOBJ _oldObject;
    private nint _dibBits;
    private int _dibWidth;
    private int _dibHeight;
    private bool _disposed;

    /// <summary>
    /// Gets the current cursor position in physical virtual-screen coordinates.
    /// </summary>
    public static (int X, int Y) GetCursorPosition()
    {
        if (PInvoke.GetCursorPos(out System.Drawing.Point pt))
            return (pt.X, pt.Y);

        return (0, 0);
    }

    /// <summary>
    /// Moves the cursor to the specified physical virtual-screen coordinates.
    /// </summary>
    public static bool SetCursorPosition(int x, int y)
    {
        return PInvoke.SetCursorPos(x, y);
    }

    /// <summary>
    /// Samples the RGB color of the single screen pixel at physical coordinates (<paramref name="x"/>, <paramref name="y"/>).
    /// </summary>
    public unsafe (byte R, byte G, byte B) GetPixelColor(int x, int y)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!EnsureDib(1, 1))
            return (0, 0, 0);

        HDC screenDc = PInvoke.GetDC(HWND.Null);
        if (screenDc.IsNull)
            return (0, 0, 0);

        try
        {
            *(uint*)_dibBits = 0;

            if (!PInvoke.BitBlt(_memoryDc, 0, 0, 1, 1, screenDc, x, y, ROP_CODE.SRCCOPY))
                return (0, 0, 0);

            PInvoke.GdiFlush();

            // 32bpp DIB is BGRA
            byte* pixel = (byte*)_dibBits;
            return (pixel[2], pixel[1], pixel[0]);
        }
        finally
        {
            _ = PInvoke.ReleaseDC(HWND.Null, screenDc);
        }
    }

    /// <summary>
    /// Captures a square/rectangular region centered at (<paramref name="centerX"/>, <paramref name="centerY"/>)
    /// into <paramref name="destinationBgra"/> (32bpp BGRA, top-down, stride = width * 4).
    /// </summary>
    public bool CaptureCenteredRegion(
        int centerX,
        int centerY,
        int width,
        int height,
        Span<byte> destinationBgra)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        int left = centerX - (width / 2);
        int top = centerY - (height / 2);
        return CaptureRegionTopLeft(left, top, width, height, destinationBgra);
    }

    /// <summary>
    /// Captures a screen region starting at physical top-left (<paramref name="left"/>, <paramref name="top"/>)
    /// into <paramref name="destinationBgra"/> (32bpp BGRA, top-down, stride = width * 4).
    /// </summary>
    public unsafe bool CaptureRegionTopLeft(
        int left,
        int top,
        int width,
        int height,
        Span<byte> destinationBgra)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        int requiredBytes = width * height * 4;
        if (width <= 0 || height <= 0 || destinationBgra.Length < requiredBytes)
            return false;

        if (!EnsureDib(width, height))
            return false;

        HDC screenDc = PInvoke.GetDC(HWND.Null);
        if (screenDc.IsNull)
            return false;

        try
        {
            // Clear buffer first so out-of-bounds pixels outside monitor area render cleanly as black
            new Span<byte>((void*)_dibBits, requiredBytes).Clear();

            // Plain SRCCOPY (without CAPTUREBLT) naturally skips WS_EX_LAYERED overlay/tooltip windows
            if (!PInvoke.BitBlt(_memoryDc, 0, 0, width, height, screenDc, left, top, ROP_CODE.SRCCOPY))
                return false;

            PInvoke.GdiFlush();

            var src = new ReadOnlySpan<byte>((void*)_dibBits, requiredBytes);
            src.CopyTo(destinationBgra);

            // Ensure alpha channel is 255 for WPF Bgra32 rendering (uint-stride for auto-vectorization)
            Span<uint> pixels = MemoryMarshal.Cast<byte, uint>(destinationBgra[..requiredBytes]);
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] |= 0xFF00_0000u;

            return true;
        }
        finally
        {
            _ = PInvoke.ReleaseDC(HWND.Null, screenDc);
        }
    }

    private unsafe bool EnsureDib(int width, int height)
    {
        if (!_dibBitmap.IsNull && _dibWidth == width && _dibHeight == height)
            return true;

        ReleaseDib();

        HDC screenDc = PInvoke.GetDC(HWND.Null);
        if (screenDc.IsNull)
            return false;

        try
        {
            _memoryDc = PInvoke.CreateCompatibleDC(screenDc);
            if (_memoryDc.IsNull)
                return false;

            BITMAPINFO bmi = default;
            bmi.bmiHeader.biSize = (uint)sizeof(BITMAPINFOHEADER);
            bmi.bmiHeader.biWidth = width;
            bmi.bmiHeader.biHeight = -height; // Top-down DIB
            bmi.bmiHeader.biPlanes = 1;
            bmi.bmiHeader.biBitCount = 32;
            bmi.bmiHeader.biCompression = (uint)BI_COMPRESSION.BI_RGB;

            void* bits = null;
            _dibBitmap = PInvoke.CreateDIBSection(_memoryDc, &bmi, DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0);
            if (_dibBitmap.IsNull || bits is null)
            {
                ReleaseDib();
                return false;
            }

            _oldObject = PInvoke.SelectObject(_memoryDc, new HGDIOBJ(_dibBitmap.Value));
            _dibBits = (nint)bits;
            _dibWidth = width;
            _dibHeight = height;
            return true;
        }
        finally
        {
            _ = PInvoke.ReleaseDC(HWND.Null, screenDc);
        }
    }

    private unsafe void ReleaseDib()
    {
        if (!_memoryDc.IsNull && !_oldObject.IsNull)
        {
            _ = PInvoke.SelectObject(_memoryDc, _oldObject);
            _oldObject = default;
        }

        if (!_dibBitmap.IsNull)
        {
            _ = PInvoke.DeleteObject(new HGDIOBJ(_dibBitmap.Value));
            _dibBitmap = default;
        }

        if (!_memoryDc.IsNull)
        {
            _ = PInvoke.DeleteDC(_memoryDc);
            _memoryDc = default;
        }

        _dibBits = 0;
        _dibWidth = 0;
        _dibHeight = 0;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        ReleaseDib();
    }
}
