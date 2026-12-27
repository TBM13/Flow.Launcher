namespace PowerLauncher.Interop.Input;

/// <summary>
/// A single parsed contact point from a Windows Precision Touchpad HID report.
/// </summary>
public readonly record struct TouchpadContact(
    uint ContactId,
    double XMm,
    double YMm,
    bool IsDown,
    bool IsConfident);

/// <summary>
/// Reassembles logical multi-contact frames from Windows Precision Touchpad HID input packets.
/// Supports Parallel (all contacts in one packet), Hybrid (contacts split across multiple packets
/// with ContactCount=0 on continuation packets), and Serial reporting modes.
/// </summary>
public sealed class TouchpadReportAssembler
{
    private const int MaxContacts = 16;
    // Allow up to 5ms (50 x 100us ticks) scan-time tolerance for firmware that increments ScanTime across hybrid packets
    private const int MaxContinuationScanTimeDeltaTicks = 50;

    private readonly TouchpadContact[] _buffer = new TouchpadContact[MaxContacts];
    private int _accumulatedContacts;
    private int _accountedSlots;
    private int _expectedSlots;
    private ushort? _pendingScanTime;

    /// <summary>
    /// Number of remaining contact slots expected in continuation packets for the current hybrid/serial frame.
    /// </summary>
    public int PendingCount => _expectedSlots > _accountedSlots ? _expectedSlots - _accountedSlots : 0;

    public void Reset()
    {
        _accumulatedContacts = 0;
        _accountedSlots = 0;
        _expectedSlots = 0;
        _pendingScanTime = null;
    }

    /// <summary>
    /// Feeds one HID input report packet and returns <see langword="true"/> when a complete
    /// logical contact frame has been assembled.
    /// </summary>
    /// <param name="contactCount">The HID Contact Count value from this packet (0 for continuation or idle packets).</param>
    /// <param name="packetSlotCapacity">The maximum number of contact slots carried by a single packet on this device.</param>
    /// <param name="scanTime">Optional HID Scan Time value from this packet.</param>
    /// <param name="activeContacts">The active contacts parsed from this packet.</param>
    public bool TryAddPacket(
        uint contactCount,
        int packetSlotCapacity,
        ushort? scanTime,
        ReadOnlySpan<TouchpadContact> activeContacts,
        out ReadOnlySpan<TouchpadContact> completedFrame)
    {
        if (contactCount > 0)
        {
            // Start a new logical frame (discard any incomplete prior frame if a continuation packet was lost)
            _expectedSlots = (int)Math.Min(contactCount, MaxContacts);
            _accumulatedContacts = 0;
            _accountedSlots = 0;
            _pendingScanTime = scanTime;

            AppendActiveContacts(activeContacts);
            int slotsCovered = packetSlotCapacity > 0
                ? Math.Min(_expectedSlots, packetSlotCapacity)
                : _expectedSlots;
            _accountedSlots = slotsCovered;

            if (_accountedSlots >= _expectedSlots)
            {
                int total = _accumulatedContacts;
                Reset();
                completedFrame = _buffer.AsSpan(0, total);
                return true;
            }

            completedFrame = default;
            return false;
        }

        // contactCount == 0
        if (_expectedSlots > 0)
        {
            if (_pendingScanTime.HasValue && scanTime.HasValue)
            {
                int delta = Math.Abs(unchecked((short)(scanTime.Value - _pendingScanTime.Value)));
                if (delta > MaxContinuationScanTimeDeltaTicks)
                {
                    // Continuation packet belonged to a later idle/empty frame; abandon stale partial frame
                    Reset();
                    completedFrame = ReadOnlySpan<TouchpadContact>.Empty;
                    return true;
                }
            }

            AppendActiveContacts(activeContacts);
            int remaining = _expectedSlots - _accountedSlots;
            int slotsCovered = packetSlotCapacity > 0
                ? Math.Min(remaining, packetSlotCapacity)
                : remaining;
            _accountedSlots += slotsCovered;

            if (_accountedSlots >= _expectedSlots || slotsCovered == 0)
            {
                int total = _accumulatedContacts;
                Reset();
                completedFrame = _buffer.AsSpan(0, total);
                return true;
            }

            completedFrame = default;
            return false;
        }

        // Not expecting continuation packets -> all fingers lifted
        completedFrame = ReadOnlySpan<TouchpadContact>.Empty;
        return true;
    }

    private void AppendActiveContacts(ReadOnlySpan<TouchpadContact> contacts)
    {
        int available = MaxContacts - _accumulatedContacts;
        int toCopy = Math.Min(contacts.Length, available);
        if (toCopy > 0)
        {
            contacts[..toCopy].CopyTo(_buffer.AsSpan(_accumulatedContacts));
            _accumulatedContacts += toCopy;
        }
    }
}
