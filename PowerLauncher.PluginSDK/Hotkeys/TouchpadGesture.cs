namespace PowerLauncher.PluginSDK.Hotkeys;

/// <summary>
/// Multi-finger touchpad gestures supported as global hotkeys on Windows Precision Touchpads.
/// </summary>
public enum TouchpadGesture
{
    None = 0,

    ThreeFingerTap = 1,
    ThreeFingerSwipeUp = 2,
    ThreeFingerSwipeDown = 3,
    ThreeFingerSwipeLeft = 4,
    ThreeFingerSwipeRight = 5,

    FourFingerTap = 6,
    FourFingerSwipeUp = 7,
    FourFingerSwipeDown = 8,
    FourFingerSwipeLeft = 9,
    FourFingerSwipeRight = 10
}
