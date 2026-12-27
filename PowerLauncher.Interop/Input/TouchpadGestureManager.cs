using System.Buffers;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using PowerLauncher.PluginSDK.Hotkeys;
using Windows.Win32;
using Windows.Win32.Devices.HumanInterfaceDevice;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input;
using Windows.Win32.UI.WindowsAndMessaging;

namespace PowerLauncher.Interop.Input;

/// <summary>
/// Listens for global Windows Precision Touchpad Raw Input (HID Digitizer / Touch Pad)
/// on a dedicated background thread and raises <see cref="OnGesture"/> when a 3- or 4-finger
/// swipe or tap gesture is recognized.
/// </summary>
/// <remarks>
/// Only one instance of this class can be active at a time. Raw Input registration is managed
/// lazily via <see cref="SetEnabled"/> so no background thread or Raw Input sink is active
/// until needed.
/// </remarks>
public sealed class TouchpadGestureManager : IDisposable
{
    private const ushort HidUsagePageGenericDesktop = 0x01;
    private const ushort HidUsageX = 0x30;
    private const ushort HidUsageY = 0x31;

    private const ushort HidUsagePageDigitizer = 0x0D;
    private const ushort HidUsageTouchPad = 0x05;
    private const ushort HidUsageTipSwitch = 0x42;
    private const ushort HidUsageConfidence = 0x47;
    private const ushort HidUsageContactIdentifier = 0x51;
    private const ushort HidUsageContactCount = 0x54;
    private const ushort HidUsageScanTime = 0x56;

    private const uint WmAppSetEnabled = PInvoke.WM_APP + 1;
    private const string WindowClassName = "PowerLauncherTouchpadSink";

    /// <summary>
    /// Invoked on the background message-loop thread when a multi-finger touchpad gesture is recognized.
    /// </summary>
    public event Action<TouchpadGesture>? OnGesture;

    private static TouchpadGestureManager? _activeInstance;
    private static int _windowClassCounter;

    private readonly Lock _stateLock = new();
    private readonly Dictionary<nint, TouchpadDevice?> _devices = [];

    private Thread? _messageLoopThread;
    private Exception? _threadInitException;
    private nint _hwndValue;
    private bool _threadStarted;
    private volatile bool _enabled;
    private bool _rawInputRegistered;
    private volatile bool _disposed;

    public TouchpadGestureManager()
    {
        if (Interlocked.CompareExchange(ref _activeInstance, this, null) is not null)
            throw new InvalidOperationException(
                $"Only one instance of {nameof(TouchpadGestureManager)} can be active at a time");
    }

    /// <summary>
    /// Enables or disables global Precision Touchpad Raw Input listening.
    /// </summary>
    public void SetEnabled(bool enabled)
    {
        Thread? threadToStart = null;
        ManualResetEventSlim? initSignal = null;
        HWND targetHwnd = HWND.Null;

        lock (_stateLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_enabled == enabled)
                return;

            _enabled = enabled;

            if (!enabled && !_threadStarted)
                return;

            if (!_threadStarted)
            {
                _threadStarted = true;
                _threadInitException = null;
                initSignal = new ManualResetEventSlim(false);
                ManualResetEventSlim capturedSignal = initSignal;
                threadToStart = new Thread(() => MessageLoopThreadProc(capturedSignal))
                {
                    Name = "TouchpadGestureHookThread",
                    IsBackground = true
                };
                _messageLoopThread = threadToStart;
            }
            else
            {
                targetHwnd = new HWND(Volatile.Read(ref _hwndValue));
            }
        }

        if (threadToStart is not null && initSignal is not null)
        {
            using (initSignal)
            {
                threadToStart.Start();

                // Wait outside _stateLock so MessageLoopThreadProc can never deadlock with callers
                initSignal.Wait();
            }

            if (_threadInitException is not null)
            {
                lock (_stateLock)
                {
                    _threadStarted = false;
                    _enabled = false;
                    _messageLoopThread = null;
                }

                throw _threadInitException;
            }

            // Re-sync in case SetEnabled or Dispose was called while the thread was starting
            targetHwnd = new HWND(Volatile.Read(ref _hwndValue));
            if (!targetHwnd.IsNull)
            {
                if (_disposed)
                    PInvoke.PostMessage(targetHwnd, PInvoke.WM_CLOSE, default, default);
                else
                    PInvoke.PostMessage(targetHwnd, WmAppSetEnabled, new WPARAM((nuint)(_enabled ? 1 : 0)), default);
            }

            return;
        }

        if (!targetHwnd.IsNull)
            PInvoke.PostMessage(targetHwnd, WmAppSetEnabled, new WPARAM((nuint)(enabled ? 1 : 0)), default);
    }

    private unsafe void MessageLoopThreadProc(ManualResetEventSlim initSignal)
    {
        HMODULE moduleHandle = PInvoke.GetModuleHandle((PCWSTR)null);
        string className = $"{WindowClassName}_{Interlocked.Increment(ref _windowClassCounter)}";
        HWND hwnd = HWND.Null;
        ushort classAtom = 0;

        try
        {
            fixed (char* classNamePtr = className)
            {
                WNDCLASSEXW wndClass = new()
                {
                    cbSize = (uint)sizeof(WNDCLASSEXW),
                    lpfnWndProc = &StaticWndProc,
                    hInstance = (HINSTANCE)moduleHandle.Value,
                    lpszClassName = classNamePtr
                };

                classAtom = PInvoke.RegisterClassEx(in wndClass);
                if (classAtom == 0)
                    throw new Win32Exception(Marshal.GetLastPInvokeError());

                hwnd = PInvoke.CreateWindowEx(
                    default,
                    classNamePtr,
                    null,
                    default,
                    0, 0, 0, 0,
                    HWND.HWND_MESSAGE,
                    default,
                    (HINSTANCE)moduleHandle.Value,
                    null);

                if (hwnd.IsNull)
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            Volatile.Write(ref _hwndValue, (nint)hwnd.Value);

            if (_enabled && !_disposed)
                UpdateRawInputRegistration(hwnd, enabled: true);
        }
        catch (Exception ex)
        {
            if (!hwnd.IsNull)
                PInvoke.DestroyWindow(hwnd);
            if (classAtom != 0)
            {
                fixed (char* classNamePtr = className)
                {
                    PInvoke.UnregisterClass(classNamePtr, (HINSTANCE)moduleHandle.Value);
                }
            }

            Volatile.Write(ref _hwndValue, 0);
            _threadInitException = ex;
            return;
        }
        finally
        {
            initSignal.Set();
        }

        try
        {
            if (_disposed)
            {
                PInvoke.DestroyWindow(hwnd);
                return;
            }

            while (PInvoke.GetMessage(out MSG msg, HWND.Null, 0, 0).Value > 0)
            {
                PInvoke.TranslateMessage(in msg);
                PInvoke.DispatchMessage(in msg);
            }
        }
        finally
        {
            if (_rawInputRegistered)
                UpdateRawInputRegistration(HWND.Null, enabled: false);

            ClearDevices();

            if (!hwnd.IsNull && PInvoke.IsWindow(hwnd))
                PInvoke.DestroyWindow(hwnd);

            Volatile.Write(ref _hwndValue, 0);

            if (classAtom != 0)
            {
                fixed (char* classNamePtr = className)
                {
                    PInvoke.UnregisterClass(classNamePtr, (HINSTANCE)moduleHandle.Value);
                }
            }
        }
    }

    private unsafe bool OwnsWindow(HWND hwnd) => (nint)hwnd.Value == Volatile.Read(ref _hwndValue);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static LRESULT StaticWndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        // Always handle window teardown directly even if Dispose() has already cleared _activeInstance
        if (msg == PInvoke.WM_CLOSE)
        {
            PInvoke.DestroyWindow(hwnd);
            return default;
        }

        if (msg == PInvoke.WM_DESTROY)
        {
            PInvoke.PostThreadMessage(PInvoke.GetCurrentThreadId(), PInvoke.WM_QUIT, default, default);
            return default;
        }

        if (Volatile.Read(ref _activeInstance) is { } instance && instance.OwnsWindow(hwnd))
        {
            try
            {
                return instance.WndProc(hwnd, msg, wParam, lParam);
            }
            catch
            {
                // Never let managed exceptions cross native WndProc boundary
            }
        }

        return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private LRESULT WndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        switch (msg)
        {
            case PInvoke.WM_INPUT:
                HandleRawInput(new HRAWINPUT(lParam.Value));
                return default;

            case PInvoke.WM_INPUT_DEVICE_CHANGE:
                if (wParam.Value is PInvoke.GIDC_REMOVAL or PInvoke.GIDC_ARRIVAL)
                    RemoveDevice(lParam.Value);
                return default;

            case WmAppSetEnabled:
                UpdateRawInputRegistration(hwnd, enabled: wParam.Value != 0);
                return default;

            default:
                return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
        }
    }

    private unsafe void UpdateRawInputRegistration(HWND hwnd, bool enabled)
    {
        if (enabled == _rawInputRegistered)
            return;

        RAWINPUTDEVICE device = new()
        {
            usUsagePage = HidUsagePageDigitizer,
            usUsage = HidUsageTouchPad,
            dwFlags = enabled
                ? RAWINPUTDEVICE_FLAGS.RIDEV_INPUTSINK | RAWINPUTDEVICE_FLAGS.RIDEV_DEVNOTIFY
                : RAWINPUTDEVICE_FLAGS.RIDEV_REMOVE,
            hwndTarget = enabled ? hwnd : HWND.Null
        };

        if (PInvoke.RegisterRawInputDevices(&device, 1, (uint)sizeof(RAWINPUTDEVICE)))
        {
            _rawInputRegistered = enabled;
        }

        if (!enabled)
        {
            // Release all cached unmanaged HID preparsed buffers while listening is disabled
            ClearDevices();
        }
    }

    private unsafe void HandleRawInput(HRAWINPUT hRawInput)
    {
        uint size = 0;
        uint headerSize = (uint)sizeof(RAWINPUTHEADER);
        if (PInvoke.GetRawInputData(hRawInput, RAW_INPUT_DATA_COMMAND_FLAGS.RID_INPUT, null, &size, headerSize) != 0
            || size < headerSize)
        {
            return;
        }

        byte[]? rented = null;
        try
        {
            Span<byte> buffer = size <= 512
                ? stackalloc byte[(int)size]
                : (rented = ArrayPool<byte>.Shared.Rent((int)size)).AsSpan(0, (int)size);

            fixed (byte* bufferPtr = buffer)
            {
                uint bytesCopied = PInvoke.GetRawInputData(
                    hRawInput,
                    RAW_INPUT_DATA_COMMAND_FLAGS.RID_INPUT,
                    bufferPtr,
                    &size,
                    headerSize);

                if (bytesCopied == uint.MaxValue || bytesCopied < headerSize)
                    return;

                RAWINPUT* raw = (RAWINPUT*)bufferPtr;
                if (raw->header.dwType != (uint)RID_DEVICE_INFO_TYPE.RIM_TYPEHID)
                    return;

                uint dwSizeHid = raw->data.hid.dwSizeHid;
                uint dwCount = raw->data.hid.dwCount;
                if (dwSizeHid == 0 || dwCount == 0)
                    return;

                byte* rawDataStart = (byte*)&raw->data.hid.bRawData;
                nuint dataOffset = (nuint)(rawDataStart - bufferPtr);
                if (dataOffset > bytesCopied || (ulong)dwSizeHid * dwCount > bytesCopied - dataOffset)
                    return;

                TouchpadDevice? device = GetOrCreateDevice(raw->header.hDevice);
                if (device is null)
                    return;

                long nowMs = Environment.TickCount64;
                Span<TouchpadContact> slotContacts = stackalloc TouchpadContact[Math.Min(device.SlotCount, 16)];

                for (uint i = 0; i < dwCount; i++)
                {
                    byte* reportPtr = rawDataStart + (i * dwSizeHid);
                    if (!device.TryParseReport(
                            reportPtr,
                            dwSizeHid,
                            device.Assembler.PendingCount,
                            slotContacts,
                            out uint contactCount,
                            out ushort? scanTime,
                            out int parsedCount))
                    {
                        continue;
                    }

                    if (device.Assembler.TryAddPacket(
                            contactCount,
                            device.SlotCount,
                            scanTime,
                            slotContacts[..parsedCount],
                            out ReadOnlySpan<TouchpadContact> frame))
                    {
                        TouchpadGesture? gesture = device.Recognizer.ProcessFrame(frame, nowMs);
                        if (gesture is { } recognized)
                            OnGesture?.Invoke(recognized);
                    }
                }
            }
        }
        finally
        {
            if (rented is not null)
                ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private unsafe TouchpadDevice? GetOrCreateDevice(HANDLE hDevice)
    {
        nint key = (nint)hDevice.Value;
        if (_devices.TryGetValue(key, out TouchpadDevice? cached))
            return cached;

        TouchpadDevice? created = TouchpadDevice.TryCreate(hDevice);
        _devices[key] = created;
        return created;
    }

    private void RemoveDevice(nint deviceHandle)
    {
        if (_devices.Remove(deviceHandle, out TouchpadDevice? device))
            device?.Dispose();
    }

    private void ClearDevices()
    {
        foreach (TouchpadDevice? device in _devices.Values)
            device?.Dispose();
        _devices.Clear();
    }

    public void Dispose()
    {
        HWND targetHwnd;
        Thread? thread;
        lock (_stateLock)
        {
            if (_disposed)
                return;

            _disposed = true;
            _enabled = false;
            targetHwnd = new HWND(Volatile.Read(ref _hwndValue));
            thread = _messageLoopThread;
            _messageLoopThread = null;
        }

        try
        {
            if (!targetHwnd.IsNull)
                PInvoke.PostMessage(targetHwnd, PInvoke.WM_CLOSE, default, default);

            if (thread is not null && Environment.CurrentManagedThreadId != thread.ManagedThreadId)
                thread.Join(TimeSpan.FromSeconds(2));
        }
        finally
        {
            // Release singleton slot only after the hook thread has finished unregistering Raw Input
            Interlocked.CompareExchange(ref _activeInstance, null, this);
        }
    }

    private sealed unsafe class TouchpadDevice : IDisposable
    {
        private readonly struct ContactSlot(
            ushort linkCollection,
            int xLogicalMin,
            double xScaleToMm,
            int yLogicalMin,
            double yScaleToMm,
            bool hasConfidence)
        {
            public ushort LinkCollection { get; } = linkCollection;
            public int XLogicalMin { get; } = xLogicalMin;
            public double XScaleToMm { get; } = xScaleToMm;
            public int YLogicalMin { get; } = yLogicalMin;
            public double YScaleToMm { get; } = yScaleToMm;
            public bool HasConfidence { get; } = hasConfidence;
        }

        private void* _preparsedData;
        private readonly byte _contactReportId;
        private readonly ushort _contactCountLinkCollection;
        private readonly bool _hasScanTime;
        private readonly ushort _scanTimeLinkCollection;
        private readonly ContactSlot[] _slots;

        public int SlotCount => _slots.Length;
        public TouchpadReportAssembler Assembler { get; } = new();
        public TouchpadGestureRecognizer Recognizer { get; } = new();

        private TouchpadDevice(
            void* preparsedData,
            byte contactReportId,
            ushort contactCountLinkCollection,
            bool hasScanTime,
            ushort scanTimeLinkCollection,
            ContactSlot[] slots)
        {
            _preparsedData = preparsedData;
            _contactReportId = contactReportId;
            _contactCountLinkCollection = contactCountLinkCollection;
            _hasScanTime = hasScanTime;
            _scanTimeLinkCollection = scanTimeLinkCollection;
            _slots = slots;
        }

        public static TouchpadDevice? TryCreate(HANDLE hDevice)
        {
            uint preparsedSize = 0;
            if (PInvoke.GetRawInputDeviceInfo(
                    hDevice,
                    RAW_INPUT_DEVICE_INFO_COMMAND.RIDI_PREPARSEDDATA,
                    null,
                    &preparsedSize) != 0
                || preparsedSize == 0)
            {
                return null;
            }

            void* preparsedBuffer = NativeMemory.Alloc(preparsedSize);
            try
            {
                uint copied = PInvoke.GetRawInputDeviceInfo(
                    hDevice,
                    RAW_INPUT_DEVICE_INFO_COMMAND.RIDI_PREPARSEDDATA,
                    preparsedBuffer,
                    &preparsedSize);

                if (copied == uint.MaxValue)
                {
                    NativeMemory.Free(preparsedBuffer);
                    return null;
                }

                PHIDP_PREPARSED_DATA preparsedData = new((nint)preparsedBuffer);
                if (PInvoke.HidP_GetCaps(preparsedData, out HIDP_CAPS caps) != NTSTATUS.HIDP_STATUS_SUCCESS)
                {
                    NativeMemory.Free(preparsedBuffer);
                    return null;
                }

                if (caps.UsagePage != HidUsagePageDigitizer || caps.Usage != HidUsageTouchPad)
                {
                    NativeMemory.Free(preparsedBuffer);
                    return null;
                }

                if (caps.NumberInputValueCaps == 0)
                {
                    NativeMemory.Free(preparsedBuffer);
                    return null;
                }

                HIDP_VALUE_CAPS[] valueCaps = new HIDP_VALUE_CAPS[caps.NumberInputValueCaps];
                ushort valueCapsLength = caps.NumberInputValueCaps;
                fixed (HIDP_VALUE_CAPS* valueCapsPtr = valueCaps)
                {
                    if (PInvoke.HidP_GetValueCaps(
                            HIDP_REPORT_TYPE.HidP_Input,
                            valueCapsPtr,
                            &valueCapsLength,
                            preparsedData) != NTSTATUS.HIDP_STATUS_SUCCESS)
                    {
                        NativeMemory.Free(preparsedBuffer);
                        return null;
                    }
                }

                HIDP_BUTTON_CAPS[] buttonCaps = caps.NumberInputButtonCaps > 0
                    ? new HIDP_BUTTON_CAPS[caps.NumberInputButtonCaps]
                    : [];
                ushort buttonCapsLength = caps.NumberInputButtonCaps;
                if (buttonCapsLength > 0)
                {
                    fixed (HIDP_BUTTON_CAPS* buttonCapsPtr = buttonCaps)
                    {
                        if (PInvoke.HidP_GetButtonCaps(
                                HIDP_REPORT_TYPE.HidP_Input,
                                buttonCapsPtr,
                                &buttonCapsLength,
                                preparsedData) != NTSTATUS.HIDP_STATUS_SUCCESS)
                        {
                            buttonCapsLength = 0;
                        }
                    }
                }

                bool foundContactCount = false;
                byte contactReportId = 0;
                ushort contactCountLinkCollection = 0;
                bool hasScanTime = false;
                ushort scanTimeLinkCollection = 0;

                for (int i = 0; i < valueCapsLength; i++)
                {
                    ref readonly HIDP_VALUE_CAPS cap = ref valueCaps[i];
                    if (MatchesUsage(in cap, HidUsagePageDigitizer, HidUsageContactCount))
                    {
                        foundContactCount = true;
                        contactReportId = cap.ReportID;
                        contactCountLinkCollection = cap.LinkCollection;
                        break;
                    }
                }

                if (!foundContactCount)
                {
                    NativeMemory.Free(preparsedBuffer);
                    return null;
                }

                Dictionary<ushort, (bool HasId, HIDP_VALUE_CAPS? XCap, HIDP_VALUE_CAPS? YCap)> rawSlots = [];

                for (int i = 0; i < valueCapsLength; i++)
                {
                    ref readonly HIDP_VALUE_CAPS cap = ref valueCaps[i];
                    if (cap.ReportID != contactReportId)
                        continue;

                    if (MatchesUsage(in cap, HidUsagePageDigitizer, HidUsageScanTime))
                    {
                        hasScanTime = true;
                        scanTimeLinkCollection = cap.LinkCollection;
                        continue;
                    }

                    if (cap.LinkCollection == 0)
                        continue;

                    if (MatchesUsage(in cap, HidUsagePageDigitizer, HidUsageContactIdentifier))
                    {
                        rawSlots.TryGetValue(cap.LinkCollection, out var slot);
                        rawSlots[cap.LinkCollection] = (true, slot.XCap, slot.YCap);
                    }
                    else if (MatchesUsage(in cap, HidUsagePageGenericDesktop, HidUsageX))
                    {
                        rawSlots.TryGetValue(cap.LinkCollection, out var slot);
                        rawSlots[cap.LinkCollection] = (slot.HasId, cap, slot.YCap);
                    }
                    else if (MatchesUsage(in cap, HidUsagePageGenericDesktop, HidUsageY))
                    {
                        rawSlots.TryGetValue(cap.LinkCollection, out var slot);
                        rawSlots[cap.LinkCollection] = (slot.HasId, slot.XCap, cap);
                    }
                }

                if (rawSlots.Count == 0)
                {
                    NativeMemory.Free(preparsedBuffer);
                    return null;
                }

                HashSet<ushort> tipSwitchCollections = [];
                HashSet<ushort> confidenceCollections = [];
                for (int i = 0; i < buttonCapsLength; i++)
                {
                    ref readonly HIDP_BUTTON_CAPS cap = ref buttonCaps[i];
                    if (cap.ReportID != contactReportId || cap.LinkCollection == 0)
                        continue;

                    if (MatchesUsage(in cap, HidUsagePageDigitizer, HidUsageTipSwitch))
                        tipSwitchCollections.Add(cap.LinkCollection);
                    if (MatchesUsage(in cap, HidUsagePageDigitizer, HidUsageConfidence))
                        confidenceCollections.Add(cap.LinkCollection);
                }

                List<ContactSlot> slots = new(rawSlots.Count);
                foreach (var (linkCollection, info) in rawSlots)
                {
                    if (!info.HasId || info.XCap is not { } xCap || info.YCap is not { } yCap)
                        continue;

                    if (!tipSwitchCollections.Contains(linkCollection))
                        continue;

                    double xScale = ComputeScaleToMm(in xCap, fallbackSpanMm: 100.0);
                    double yScale = ComputeScaleToMm(in yCap, fallbackSpanMm: 65.0);

                    slots.Add(new ContactSlot(
                        linkCollection,
                        xCap.LogicalMin,
                        xScale,
                        yCap.LogicalMin,
                        yScale,
                        confidenceCollections.Contains(linkCollection)));
                }

                if (slots.Count == 0)
                {
                    NativeMemory.Free(preparsedBuffer);
                    return null;
                }

                slots.Sort(static (a, b) => a.LinkCollection.CompareTo(b.LinkCollection));

                return new TouchpadDevice(
                    preparsedBuffer,
                    contactReportId,
                    contactCountLinkCollection,
                    hasScanTime,
                    scanTimeLinkCollection,
                    [.. slots]);
            }
            catch
            {
                NativeMemory.Free(preparsedBuffer);
                return null;
            }
        }

        public bool TryParseReport(
            byte* reportPtr,
            uint reportLength,
            int pendingContactsFromPriorPacket,
            Span<TouchpadContact> destination,
            out uint contactCount,
            out ushort? scanTime,
            out int parsedSlotCount)
        {
            contactCount = 0;
            scanTime = null;
            parsedSlotCount = 0;

            if (_preparsedData is null || reportLength == 0)
                return false;

            if (_contactReportId != 0 && reportPtr[0] != _contactReportId)
                return false;

            PHIDP_PREPARSED_DATA preparsedData = new((nint)_preparsedData);
            PSTR report = new(reportPtr);

            if (PInvoke.HidP_GetUsageValue(
                    HIDP_REPORT_TYPE.HidP_Input,
                    HidUsagePageDigitizer,
                    _contactCountLinkCollection,
                    HidUsageContactCount,
                    out contactCount,
                    preparsedData,
                    report,
                    reportLength) != NTSTATUS.HIDP_STATUS_SUCCESS)
            {
                return false;
            }

            if (_hasScanTime
                && PInvoke.HidP_GetUsageValue(
                    HIDP_REPORT_TYPE.HidP_Input,
                    HidUsagePageDigitizer,
                    _scanTimeLinkCollection,
                    HidUsageScanTime,
                    out uint rawScanTime,
                    preparsedData,
                    report,
                    reportLength) == NTSTATUS.HIDP_STATUS_SUCCESS)
            {
                scanTime = (ushort)rawScanTime;
            }

            // Skip all slot reads on idle/lift packets with no pending continuation
            int expectedActive = contactCount > 0 ? (int)contactCount : pendingContactsFromPriorPacket;
            if (expectedActive <= 0)
                return true;

            Span<ushort> activeUsages = stackalloc ushort[16];
            int maxSlots = _slots.Length;
            int maxContacts = Math.Min(expectedActive, destination.Length);

            for (int i = 0; i < maxSlots && parsedSlotCount < maxContacts; i++)
            {
                ref readonly ContactSlot slot = ref _slots[i];

                uint usageLength = (uint)activeUsages.Length;
                bool tipSwitch = false;
                bool confidence = !slot.HasConfidence;

                if (PInvoke.HidP_GetUsages(
                        HIDP_REPORT_TYPE.HidP_Input,
                        HidUsagePageDigitizer,
                        slot.LinkCollection,
                        activeUsages,
                        ref usageLength,
                        preparsedData,
                        report,
                        reportLength) == NTSTATUS.HIDP_STATUS_SUCCESS)
                {
                    int len = (int)Math.Min(usageLength, (uint)activeUsages.Length);
                    for (int u = 0; u < len; u++)
                    {
                        if (activeUsages[u] == HidUsageTipSwitch)
                            tipSwitch = true;
                        else if (activeUsages[u] == HidUsageConfidence)
                            confidence = true;
                    }
                }

                // Skip coordinate/ID reads for lifted or empty slots
                if (!tipSwitch)
                    continue;

                if (PInvoke.HidP_GetUsageValue(
                        HIDP_REPORT_TYPE.HidP_Input,
                        HidUsagePageDigitizer,
                        slot.LinkCollection,
                        HidUsageContactIdentifier,
                        out uint contactId,
                        preparsedData,
                        report,
                        reportLength) != NTSTATUS.HIDP_STATUS_SUCCESS)
                {
                    continue;
                }

                if (!TryReadAxisMm(preparsedData, report, reportLength, slot.LinkCollection, HidUsageX, slot.XLogicalMin, slot.XScaleToMm, out double xMm)
                    || !TryReadAxisMm(preparsedData, report, reportLength, slot.LinkCollection, HidUsageY, slot.YLogicalMin, slot.YScaleToMm, out double yMm))
                {
                    continue;
                }

                destination[parsedSlotCount++] = new TouchpadContact(contactId, xMm, yMm, tipSwitch, confidence);
            }

            return true;
        }

        private static bool TryReadAxisMm(
            PHIDP_PREPARSED_DATA preparsedData,
            PSTR report,
            uint reportLength,
            ushort linkCollection,
            ushort usage,
            int logicalMin,
            double scaleToMm,
            out double mm)
        {
            if (logicalMin < 0)
            {
                if (PInvoke.HidP_GetScaledUsageValue(
                        HIDP_REPORT_TYPE.HidP_Input,
                        HidUsagePageGenericDesktop,
                        linkCollection,
                        usage,
                        out int scaled,
                        preparsedData,
                        report,
                        reportLength) != NTSTATUS.HIDP_STATUS_SUCCESS)
                {
                    mm = 0;
                    return false;
                }

                mm = (scaled - logicalMin) * scaleToMm;
                return true;
            }

            if (PInvoke.HidP_GetUsageValue(
                    HIDP_REPORT_TYPE.HidP_Input,
                    HidUsagePageGenericDesktop,
                    linkCollection,
                    usage,
                    out uint raw,
                    preparsedData,
                    report,
                    reportLength) != NTSTATUS.HIDP_STATUS_SUCCESS)
            {
                mm = 0;
                return false;
            }

            mm = ((double)raw - logicalMin) * scaleToMm;
            return true;
        }

        private static double ComputeScaleToMm(in HIDP_VALUE_CAPS cap, double fallbackSpanMm)
        {
            double logicalSpan = (double)cap.LogicalMax - cap.LogicalMin;
            if (logicalSpan <= 0)
                return 1.0;

            int physicalSpan = cap.PhysicalMax - cap.PhysicalMin;
            uint system = cap.Units & 0xFu;
            uint lengthExp = (cap.Units >> 4) & 0xFu;
            if (physicalSpan > 0 && system is 1 or 3 && lengthExp == 1)
            {
                int expNibble = (int)(cap.UnitsExp & 0xFu);
                int exp = expNibble >= 8 ? expNibble - 16 : expNibble;
                double unitToMm = system == 1 ? 10.0 : 25.4;
                double physicalMm = physicalSpan * Math.Pow(10.0, exp) * unitToMm;
                if (physicalMm is >= 20.0 and <= 400.0)
                    return physicalMm / logicalSpan;
            }

            return fallbackSpanMm / logicalSpan;
        }

        private static bool MatchesUsage(in HIDP_VALUE_CAPS cap, ushort usagePage, ushort usage)
        {
            if (cap.UsagePage != usagePage)
                return false;

            return cap.IsRange
                ? usage >= cap.Range.UsageMin && usage <= cap.Range.UsageMax
                : cap.NotRange.Usage == usage;
        }

        private static bool MatchesUsage(in HIDP_BUTTON_CAPS cap, ushort usagePage, ushort usage)
        {
            if (cap.UsagePage != usagePage)
                return false;

            return cap.IsRange
                ? usage >= cap.Range.UsageMin && usage <= cap.Range.UsageMax
                : cap.NotRange.Usage == usage;
        }

        public void Dispose()
        {
            if (_preparsedData is not null)
            {
                NativeMemory.Free(_preparsedData);
                _preparsedData = null;
            }
        }
    }
}
