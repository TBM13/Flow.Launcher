using Flow.Launcher.Interop.Input;
using Flow.Launcher.PluginSDK.Hotkeys;

namespace Flow.Launcher.Tests.Interop.Input;

public class TouchpadGestureRecognizerTests
{
    private static TouchpadContact[] CreateFingers(int count, double offsetX = 0, double offsetY = 0, bool confident = true)
    {
        TouchpadContact[] contacts = new TouchpadContact[count];
        for (int i = 0; i < count; i++)
            contacts[i] = new TouchpadContact((uint)(i + 1), 30.0 + i * 15.0 + offsetX, 30.0 + offsetY, IsDown: true, IsConfident: confident);
        return contacts;
    }

    [Theory]
    [InlineData(3, -15.0, 0.0, TouchpadGesture.ThreeFingerSwipeLeft)]
    [InlineData(3, 15.0, 0.0, TouchpadGesture.ThreeFingerSwipeRight)]
    [InlineData(3, 0.0, -12.0, TouchpadGesture.ThreeFingerSwipeUp)]
    [InlineData(3, 0.0, 12.0, TouchpadGesture.ThreeFingerSwipeDown)]
    [InlineData(4, -15.0, 0.0, TouchpadGesture.FourFingerSwipeLeft)]
    [InlineData(4, 15.0, 0.0, TouchpadGesture.FourFingerSwipeRight)]
    [InlineData(4, 0.0, -12.0, TouchpadGesture.FourFingerSwipeUp)]
    [InlineData(4, 0.0, 12.0, TouchpadGesture.FourFingerSwipeDown)]
    public void Swipes_TriggerExpectedGestureOncePerSession(int fingers, double dx, double dy, TouchpadGesture expected)
    {
        TouchpadGestureRecognizer recognizer = new();

        Assert.Null(recognizer.ProcessFrame(CreateFingers(fingers, 0, 0), 1000));
        Assert.Null(recognizer.ProcessFrame(CreateFingers(fingers, dx * 0.4, dy * 0.4), 1030));

        // Fires once settle window + threshold are met
        Assert.Equal(expected, recognizer.ProcessFrame(CreateFingers(fingers, dx, dy), 1070));

        // Continued motion in same touch session does not double-fire
        Assert.Null(recognizer.ProcessFrame(CreateFingers(fingers, dx * 1.5, dy * 1.5), 1100));
        Assert.Null(recognizer.ProcessFrame([], 1130));

        // New touch session can immediately trigger again
        Assert.Null(recognizer.ProcessFrame(CreateFingers(fingers, 0, 0), 1200));
        Assert.Equal(expected, recognizer.ProcessFrame(CreateFingers(fingers, dx, dy), 1270));
    }

    [Theory]
    [InlineData(3, TouchpadGesture.ThreeFingerTap)]
    [InlineData(4, TouchpadGesture.FourFingerTap)]
    public void Taps_WithStaggeredLandingAndLift_TriggerExpectedTap(int fingers, TouchpadGesture expected)
    {
        TouchpadGestureRecognizer recognizer = new();

        // Staggered landing
        Assert.Null(recognizer.ProcessFrame(CreateFingers(1), 1000));
        Assert.Null(recognizer.ProcessFrame(CreateFingers(2), 1010));
        Assert.Null(recognizer.ProcessFrame(CreateFingers(3), 1020));
        if (fingers == 4)
            Assert.Null(recognizer.ProcessFrame(CreateFingers(4), 1035));

        // Slight natural jitter (< 3.5mm)
        Assert.Null(recognizer.ProcessFrame(CreateFingers(fingers, 1.0, -0.8), 1080));

        // Staggered lift (must NOT misclassify 4->3 as 3-finger gesture)
        Assert.Null(recognizer.ProcessFrame(CreateFingers(fingers - 1, 1.0, -0.8), 1110));
        Assert.Null(recognizer.ProcessFrame(CreateFingers(1, 1.0, -0.8), 1125));

        // All lifted within tap duration
        Assert.Equal(expected, recognizer.ProcessFrame([], 1140));
    }

    [Fact]
    public void FourFingerSwipe_WhenFourthFingerLandsAfterThird_DoesNotMisfireThreeFingerSwipe()
    {
        TouchpadGestureRecognizer recognizer = new();

        // 3 fingers land first and shift slightly while 4th finger is landing
        Assert.Null(recognizer.ProcessFrame(CreateFingers(3, 0, 0), 1000));
        Assert.Null(recognizer.ProcessFrame(CreateFingers(3, -3.0, 0), 1025));

        // 4th finger lands at t+35ms (inside 3-finger settle window)
        Assert.Null(recognizer.ProcessFrame(CreateFingers(4, -3.0, 0), 1035));

        // All 4 fingers swipe left 14mm from re-anchored position
        Assert.Equal(TouchpadGesture.FourFingerSwipeLeft, recognizer.ProcessFrame(CreateFingers(4, -17.0, 0), 1080));
    }

    [Fact]
    public void FastThreeFingerFlick_LiftedBeforeSettleWindow_TriggersOnLift()
    {
        TouchpadGestureRecognizer recognizer = new();

        Assert.Null(recognizer.ProcessFrame(CreateFingers(3, 0, 0), 1000));
        // Exceeds threshold at t+30ms (< 55ms settle window), stored as pending lift swipe
        Assert.Null(recognizer.ProcessFrame(CreateFingers(3, -15.0, 0), 1030));

        // Fires as soon as fingers start lifting
        Assert.Equal(TouchpadGesture.ThreeFingerSwipeLeft, recognizer.ProcessFrame(CreateFingers(2, -16.0, 0), 1040));
        Assert.Null(recognizer.ProcessFrame([], 1050));
    }

    [Fact]
    public void FastThreeFingerFlick_AllLiftedSimultaneously_TriggersOnEmptyFrame()
    {
        TouchpadGestureRecognizer recognizer = new();

        Assert.Null(recognizer.ProcessFrame(CreateFingers(3, 0, 0), 1000));
        Assert.Null(recognizer.ProcessFrame(CreateFingers(3, 0, -13.0), 1030));
        Assert.Equal(TouchpadGesture.ThreeFingerSwipeUp, recognizer.ProcessFrame([], 1040));
    }

    [Fact]
    public void DiagonalSwipe_IsRejected()
    {
        TouchpadGestureRecognizer recognizer = new();

        Assert.Null(recognizer.ProcessFrame(CreateFingers(3, 0, 0), 1000));
        Assert.Null(recognizer.ProcessFrame(CreateFingers(3, 15.0, 14.0), 1080));
        Assert.Null(recognizer.ProcessFrame([], 1120));
    }

    [Fact]
    public void RestingThumbWithTwoMovingFingers_IsRejectedByCoherenceCheck()
    {
        TouchpadGestureRecognizer recognizer = new();

        TouchpadContact[] start =
        [
            new(1, 20, 50, IsDown: true, IsConfident: true), // resting thumb
            new(2, 40, 30, IsDown: true, IsConfident: true),
            new(3, 55, 30, IsDown: true, IsConfident: true)
        ];
        TouchpadContact[] moved =
        [
            new(1, 20.5, 50, IsDown: true, IsConfident: true), // thumb barely moved
            new(2, 65, 30, IsDown: true, IsConfident: true),
            new(3, 80, 30, IsDown: true, IsConfident: true)
        ];

        Assert.Null(recognizer.ProcessFrame(start, 1000));
        Assert.Null(recognizer.ProcessFrame(moved, 1080));
        Assert.Null(recognizer.ProcessFrame([], 1120));
    }

    [Fact]
    public void TwoFingerScrollThenAccidentalThirdFinger_DoesNotTriggerGesture()
    {
        TouchpadGestureRecognizer recognizer = new();

        // 2 fingers scroll 20mm over 250ms
        Assert.Null(recognizer.ProcessFrame(CreateFingers(2, 0, 0), 1000));
        Assert.Null(recognizer.ProcessFrame(CreateFingers(2, 0, 20.0), 1250));

        // 3rd finger brushes down and keeps moving
        Assert.Null(recognizer.ProcessFrame(CreateFingers(3, 0, 20.0), 1260));
        Assert.Null(recognizer.ProcessFrame(CreateFingers(3, 0, 35.0), 1350));
        Assert.Null(recognizer.ProcessFrame([], 1380));
    }

    [Fact]
    public void LongThreeFingerHold_DoesNotTriggerTap()
    {
        TouchpadGestureRecognizer recognizer = new();

        Assert.Null(recognizer.ProcessFrame(CreateFingers(3), 1000));
        Assert.Null(recognizer.ProcessFrame(CreateFingers(3), 1350));
        Assert.Null(recognizer.ProcessFrame([], 1380));
    }

    [Fact]
    public void FiveFingerTouch_InvalidatesSession()
    {
        TouchpadGestureRecognizer recognizer = new();

        Assert.Null(recognizer.ProcessFrame(CreateFingers(5), 1000));
        Assert.Null(recognizer.ProcessFrame(CreateFingers(4, -20.0, 0), 1080));
        Assert.Null(recognizer.ProcessFrame([], 1100));
    }

    [Fact]
    public void NonConfidentPalmContact_IsIgnoredAndInvalidatesSessionIfTracked()
    {
        TouchpadGestureRecognizer recognizer = new();

        // 2 confident fingers + 1 palm contact -> should not trigger 3-finger tap
        TouchpadContact[] withPalm =
        [
            new(1, 30, 30, IsDown: true, IsConfident: true),
            new(2, 45, 30, IsDown: true, IsConfident: true),
            new(3, 60, 50, IsDown: true, IsConfident: false)
        ];

        Assert.Null(recognizer.ProcessFrame(withPalm, 1000));
        Assert.Null(recognizer.ProcessFrame([], 1080));

        // 3 confident fingers where one turns into palm mid-touch -> invalidated
        Assert.Null(recognizer.ProcessFrame(CreateFingers(3), 2000));
        Assert.Null(recognizer.ProcessFrame(withPalm, 2030));
        Assert.Null(recognizer.ProcessFrame([], 2080));
    }

    [Fact]
    public void StaleSessionTimeout_ResetsStateCleanly()
    {
        TouchpadGestureRecognizer recognizer = new();

        // Interrupted touch session with no lift frame
        Assert.Null(recognizer.ProcessFrame(CreateFingers(2, 0, 0), 1000));
        Assert.Null(recognizer.ProcessFrame(CreateFingers(2, 25.0, 0), 1200));

        // 1 second later, fresh 3-finger tap works cleanly
        Assert.Null(recognizer.ProcessFrame(CreateFingers(3), 2200));
        Assert.Equal(TouchpadGesture.ThreeFingerTap, recognizer.ProcessFrame([], 2290));
    }
}
