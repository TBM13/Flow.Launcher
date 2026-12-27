using PowerLauncher.Interop.Input;

namespace PowerLauncher.Tests.Interop.Input;

public class TouchpadReportAssemblerTests
{
    private static TouchpadContact Contact(uint id, double x) =>
        new(id, x, 30.0, IsDown: true, IsConfident: true);

    [Fact]
    public void ParallelMode_SinglePacketCompletesImmediately()
    {
        TouchpadReportAssembler assembler = new();
        TouchpadContact[] active = [Contact(1, 10), Contact(2, 20), Contact(3, 30)];

        bool ready = assembler.TryAddPacket(contactCount: 3, packetSlotCapacity: 5, scanTime: 100, active, out ReadOnlySpan<TouchpadContact> frame);

        Assert.True(ready);
        Assert.Equal(0, assembler.PendingCount);
        Assert.Equal(3, frame.Length);
        Assert.Equal(1u, frame[0].ContactId);
        Assert.Equal(2u, frame[1].ContactId);
        Assert.Equal(3u, frame[2].ContactId);
    }

    [Fact]
    public void HybridMode_CombinesTwoPacketsIntoOneLogicalFrame()
    {
        TouchpadReportAssembler assembler = new();

        // Device reports 2 slots per packet, 4 total contacts
        TouchpadContact[] packet1 = [Contact(1, 10), Contact(2, 20)];
        TouchpadContact[] packet2 = [Contact(3, 30), Contact(4, 40)];

        Assert.False(assembler.TryAddPacket(contactCount: 4, packetSlotCapacity: 2, scanTime: 500, packet1, out _));
        Assert.Equal(2, assembler.PendingCount);

        bool ready = assembler.TryAddPacket(contactCount: 0, packetSlotCapacity: 2, scanTime: 500, packet2, out ReadOnlySpan<TouchpadContact> frame);
        Assert.True(ready);
        Assert.Equal(0, assembler.PendingCount);
        Assert.Equal(4, frame.Length);
        Assert.Equal(1u, frame[0].ContactId);
        Assert.Equal(2u, frame[1].ContactId);
        Assert.Equal(3u, frame[2].ContactId);
        Assert.Equal(4u, frame[3].ContactId);
    }

    [Fact]
    public void HybridMode_WithLiftedContactInFirstPacket_StillCompletesOnSecondPacket()
    {
        TouchpadReportAssembler assembler = new();

        // 4 total contacts reported across 2x2-slot packets, where 1 contact in packet 1 lifted (not active)
        Assert.False(assembler.TryAddPacket(contactCount: 4, packetSlotCapacity: 2, scanTime: 600, [Contact(2, 20)], out _));
        Assert.Equal(2, assembler.PendingCount);

        bool ready = assembler.TryAddPacket(contactCount: 0, packetSlotCapacity: 2, scanTime: 600, [Contact(3, 30), Contact(4, 40)], out ReadOnlySpan<TouchpadContact> frame);
        Assert.True(ready);
        Assert.Equal(3, frame.Length);
        Assert.Equal(2u, frame[0].ContactId);
        Assert.Equal(3u, frame[1].ContactId);
        Assert.Equal(4u, frame[2].ContactId);
    }

    [Fact]
    public void SerialMode_CombinesSingleSlotPackets()
    {
        TouchpadReportAssembler assembler = new();

        Assert.False(assembler.TryAddPacket(3, packetSlotCapacity: 1, 200, [Contact(1, 10)], out _));
        Assert.Equal(2, assembler.PendingCount);
        Assert.False(assembler.TryAddPacket(0, packetSlotCapacity: 1, 200, [Contact(2, 20)], out _));
        Assert.Equal(1, assembler.PendingCount);

        bool ready = assembler.TryAddPacket(0, packetSlotCapacity: 1, 200, [Contact(3, 30)], out ReadOnlySpan<TouchpadContact> frame);
        Assert.True(ready);
        Assert.Equal(0, assembler.PendingCount);
        Assert.Equal(3, frame.Length);
        Assert.Equal(3u, frame[2].ContactId);
    }

    [Fact]
    public void ZeroContactCountWithoutPendingFrame_EmitsEmptyFrame()
    {
        TouchpadReportAssembler assembler = new();

        bool ready = assembler.TryAddPacket(0, packetSlotCapacity: 5, 300, [], out ReadOnlySpan<TouchpadContact> frame);
        Assert.True(ready);
        Assert.True(frame.IsEmpty);
    }

    [Fact]
    public void DroppedContinuationPacket_RecoversOnNextFrameOrLargeScanTimeJump()
    {
        TouchpadReportAssembler assembler = new();

        // Start 4-contact frame with only 2 contacts
        Assert.False(assembler.TryAddPacket(4, packetSlotCapacity: 2, 1000, [Contact(1, 10), Contact(2, 20)], out _));

        // Continuation dropped; next packet starts a new 2-contact frame
        bool ready = assembler.TryAddPacket(2, packetSlotCapacity: 2, 1080, [Contact(5, 50), Contact(6, 60)], out ReadOnlySpan<TouchpadContact> frame);
        Assert.True(ready);
        Assert.Equal(2, frame.Length);
        Assert.Equal(5u, frame[0].ContactId);
        Assert.Equal(6u, frame[1].ContactId);

        // Start another partial frame, then receive a much later ContactCount=0 idle packet
        Assert.False(assembler.TryAddPacket(4, packetSlotCapacity: 2, 2000, [Contact(1, 10), Contact(2, 20)], out _));
        bool idleReady = assembler.TryAddPacket(0, packetSlotCapacity: 2, 2200, [], out ReadOnlySpan<TouchpadContact> emptyFrame);
        Assert.True(idleReady);
        Assert.True(emptyFrame.IsEmpty);
    }
}
