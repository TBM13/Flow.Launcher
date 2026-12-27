using Flow.Launcher.Interop.Input;

namespace Flow.Launcher.Tests.Interop.Input;

public class TouchpadGestureManagerTests
{
    [Fact]
    public void SetEnabled_ToggleAndDispose_CompletesWithoutDeadlock()
    {
        using TouchpadGestureManager manager = new();

        // Calling SetEnabled(false) before starting is a no-op
        manager.SetEnabled(false);

        // Start, toggle off, toggle on, and dispose
        manager.SetEnabled(true);
        manager.SetEnabled(true);
        manager.SetEnabled(false);
        manager.SetEnabled(true);
        manager.SetEnabled(false);
    }

    [Fact]
    public void SequentialInstances_CreateEnableAndDisposeCleanly()
    {
        for (int i = 0; i < 3; i++)
        {
            using TouchpadGestureManager instance = new();
            instance.SetEnabled(true);
            instance.SetEnabled(false);
            instance.SetEnabled(true);
        }
    }

    [Fact]
    public void Dispose_ThrowsOnSubsequentSetEnabledAndIsIdempotent()
    {
        TouchpadGestureManager manager = new();
        manager.SetEnabled(true);
        manager.Dispose();
        manager.Dispose();

        Assert.Throws<ObjectDisposedException>(() => manager.SetEnabled(true));
    }
}
