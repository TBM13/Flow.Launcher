using System.Diagnostics.CodeAnalysis;
using System.Windows.Input;

namespace PowerLauncher.PluginSDK.Hotkeys;

public readonly record struct Hotkey
{
    /// <summary>
    /// The modifier(s) that need to be held down for the hotkey to be triggered.
    /// </summary>
    /// <remarks>Global hotkeys must contain at least one modifier.</remarks>
    public ModifierKeys Modifiers { get; init; }

    /// <summary>
    /// The main key that needs to be pressed for the hotkey to be triggered.
    /// E.g. K in Ctrl+Alt+K.
    /// </summary>
    /// <remarks>
    /// When set to <see cref="Key.None"/>, pressing the modifier(s) is enough to trigger the hotkey.
    /// </remarks>
    public Key MainKey { get; init; }

    /// <summary>
    /// The touchpad gesture that triggers this hotkey, if this is a touchpad gesture hotkey.
    /// </summary>
    /// <remarks>
    /// Touchpad gesture hotkeys are standalone (no keyboard modifiers or main key) and can only be used as global hotkeys.
    /// </remarks>
    public TouchpadGesture Gesture { get; init; }

    /// <summary>
    /// Whether this hotkey represents a valid touchpad gesture.
    /// </summary>
    public bool IsTouchpadGesture =>
        Gesture != TouchpadGesture.None
        && Enum.IsDefined(Gesture)
        && Modifiers == ModifierKeys.None
        && MainKey == Key.None;

    /// <summary>
    /// Whether this hotkey is valid.
    /// </summary>
    public bool IsValid
    {
        get
        {
            if (Gesture != TouchpadGesture.None)
                return IsTouchpadGesture;

            if (Modifiers == ModifierKeys.None && MainKey == Key.None)
                return false;
            if (!Enum.IsDefined(MainKey))
                return false;
            if (MainKey.IsModifierKey())
                return false;

            return true;
        }
    }

    /// <summary>
    /// Whether this hotkey is valid for use as a global hotkey.
    /// </summary>
    public bool IsValidGlobalHotkey => IsValid && (IsTouchpadGesture || Modifiers != ModifierKeys.None);

    public Hotkey(Key mainKey = Key.None, ModifierKeys modifiers = ModifierKeys.None)
    {
        MainKey = mainKey;
        Modifiers = modifiers;
        Gesture = TouchpadGesture.None;
    }

    public Hotkey(TouchpadGesture gesture)
    {
        MainKey = Key.None;
        Modifiers = ModifierKeys.None;
        Gesture = gesture;
    }

    /// <summary>
    /// Validates whether this hotkey is safe to use as an app or result hotkey without breaking
    /// typing or standard text editing in the query box.
    /// </summary>
    public bool IsSafeForAppOrResultHotkey([NotNullWhen(false)] out string? reason)
    {
        if (!IsValid)
        {
            reason = "Invalid hotkey";
            return false;
        }

        if (IsTouchpadGesture)
        {
            reason = "Touchpad gestures can only be used as global hotkeys.";
            return false;
        }

        if (MainKey == Key.None)
        {
            reason = "App and result hotkeys must include a non-modifier key";
            return false;
        }

        if (NavigationHotkeys.IsReservedPrimaryHotkey(this))
        {
            reason = "This key is reserved for built-in navigation.";
            return false;
        }

        if (Modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            if (Modifiers == ModifierKeys.Shift && MainKey is Key.Left or Key.Home or Key.End)
            {
                reason = "This shortcut is reserved for text selection in the search box.";
                return false;
            }

            if (!IsAllowedWithoutCommandModifier(MainKey))
            {
                reason = "This key is reserved for typing in the search box. Add Ctrl, Alt, or Win.";
                return false;
            }
        }
        else if (Modifiers == ModifierKeys.Control)
        {
            if (MainKey is Key.A or Key.C or Key.V or Key.X or Key.Z or Key.Y or Key.Back or Key.Left or Key.Right)
            {
                reason = "This shortcut is reserved for text editing and navigation in the search box.";
                return false;
            }
        }
        else if (Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (MainKey is Key.Left or Key.Right)
            {
                reason = "This shortcut is reserved for text selection in the search box.";
                return false;
            }
        }

        reason = null;
        return true;
    }

    private static bool IsAllowedWithoutCommandModifier(Key key)
    {
        return key is Key.Escape
            or Key.Tab
            or Key.Return
            or Key.Up
            or Key.Down
            or Key.Left
            or Key.Right
            or Key.PageUp
            or Key.PageDown
            or Key.Home
            or Key.End
            or Key.Insert
            or Key.Delete
            or Key.Apps
            or Key.Pause
            or Key.PrintScreen
            or (>= Key.F1 and <= Key.F24);
    }

    private const string TouchpadPrefix = "Touchpad:";

    /// <summary>
    /// Tries to create a <see cref="Hotkey"/> instance from a string representation.
    /// </summary>
    /// <returns>True if the hotkey is valid.</returns>
    public static bool TryParse(ReadOnlySpan<char> str, out Hotkey hotkey)
    {
        str = str.Trim();
        if (str.StartsWith(TouchpadPrefix, StringComparison.OrdinalIgnoreCase))
        {
            ReadOnlySpan<char> gestureSpan = str[TouchpadPrefix.Length..].Trim();
            if (gestureSpan.Length > 0
                && char.IsAsciiLetter(gestureSpan[0])
                && Enum.TryParse(gestureSpan, ignoreCase: true, out TouchpadGesture gesture)
                && gesture != TouchpadGesture.None
                && Enum.IsDefined(gesture))
            {
                hotkey = new Hotkey(gesture);
                return true;
            }

            hotkey = default;
            return false;
        }

        ModifierKeys modifiers = ModifierKeys.None;
        Key mainKey = Key.None;

        int separatorIndex = str.IndexOf('+');
        while (separatorIndex != -1)
        {
            ReadOnlySpan<char> mod = str[..separatorIndex].Trim();
            ModifierKeys modKey = StringToModifier(mod);
            if (modKey == ModifierKeys.None)
            {
                // Invalid modifier
                hotkey = default;
                return false;
            }

            modifiers |= modKey;
            str = str[(separatorIndex + 1)..];
            separatorIndex = str.IndexOf('+');
        }

        str = str.Trim();
        if (str.Length > 0)
        {
            ModifierKeys modKey = StringToModifier(str);
            if (modKey == ModifierKeys.None
                && (!char.IsAsciiLetter(str[0]) || !Enum.TryParse(str, ignoreCase: true, out mainKey)))
            {
                // Not a valid modifier nor main key
                hotkey = default;
                return false;
            }

            modifiers |= modKey;
        }

        hotkey = new Hotkey()
        {
            Modifiers = modifiers,
            MainKey = mainKey,
        };

        return hotkey.IsValid;
    }

    private static ModifierKeys StringToModifier(ReadOnlySpan<char> str)
    {
        if (str.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("LCtrl", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("LeftCtrl", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("RCtrl", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("RightCtrl", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("Control", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("LControl", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("LeftControl", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("RControl", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("RightControl", StringComparison.OrdinalIgnoreCase))
            return ModifierKeys.Control;
        else if (str.Equals("Alt", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("LAlt", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("LeftAlt", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("RAlt", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("RightAlt", StringComparison.OrdinalIgnoreCase))
            return ModifierKeys.Alt;
        else if (str.Equals("Shift", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("LShift", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("LeftShift", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("RShift", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("RightShift", StringComparison.OrdinalIgnoreCase))
            return ModifierKeys.Shift;
        else if (str.Equals("Win", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("LWin", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("LeftWin", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("RWin", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("RightWin", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("Windows", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("LWindows", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("LeftWindows", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("RWindows", StringComparison.OrdinalIgnoreCase) ||
                str.Equals("RightWindows", StringComparison.OrdinalIgnoreCase))
            return ModifierKeys.Windows;

        return ModifierKeys.None;
    }

    /// <summary>
    /// Returns user-friendly display labels for each key in this hotkey (e.g. ["Ctrl", "Shift", "Enter"]).
    /// </summary>
    public string[] ToDisplayParts()
    {
        if (!IsValid)
            return [];

        if (IsTouchpadGesture)
            return [FormatGestureForDisplay(Gesture)];

        List<string> parts = new(5);
        if (Modifiers.HasFlag(ModifierKeys.Control))
            parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt))
            parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift))
            parts.Add("Shift");
        if (Modifiers.HasFlag(ModifierKeys.Windows))
            parts.Add("Win");

        if (MainKey != Key.None)
            parts.Add(FormatKeyForDisplay(MainKey));

        return [.. parts];
    }

    /// <summary>
    /// Converts the hotkey to a user-friendly display string (e.g. "Ctrl+Shift+Enter").
    /// </summary>
    public string ToDisplayString()
    {
        string[] parts = ToDisplayParts();
        return parts.Length == 0 ? string.Empty : string.Join('+', parts);
    }

    private static string FormatGestureForDisplay(TouchpadGesture gesture) => gesture switch
    {
        TouchpadGesture.ThreeFingerTap => "3-Finger Tap",
        TouchpadGesture.ThreeFingerSwipeUp => "3-Finger Swipe Up",
        TouchpadGesture.ThreeFingerSwipeDown => "3-Finger Swipe Down",
        TouchpadGesture.ThreeFingerSwipeLeft => "3-Finger Swipe Left",
        TouchpadGesture.ThreeFingerSwipeRight => "3-Finger Swipe Right",
        TouchpadGesture.FourFingerTap => "4-Finger Tap",
        TouchpadGesture.FourFingerSwipeUp => "4-Finger Swipe Up",
        TouchpadGesture.FourFingerSwipeDown => "4-Finger Swipe Down",
        TouchpadGesture.FourFingerSwipeLeft => "4-Finger Swipe Left",
        TouchpadGesture.FourFingerSwipeRight => "4-Finger Swipe Right",
        _ => string.Empty
    };

    private static string FormatKeyForDisplay(Key key)
    {
        return key switch
        {
            Key.Return => "Enter",
            Key.Escape => "Esc",
            Key.Back => "Backspace",
            Key.PageUp => "PgUp",
            Key.PageDown => "PgDn",
            Key.Delete => "Del",
            Key.Insert => "Ins",
            Key.OemOpenBrackets => "[",
            Key.OemCloseBrackets => "]",
            Key.OemPlus => "+",
            Key.OemMinus => "-",
            Key.OemComma => ",",
            Key.OemPeriod => ".",
            Key.OemQuestion => "/",
            Key.Oem5 => "\\",
            Key.Oem1 => ";",
            Key.Oem7 => "'",
            Key.Oem3 => "`",
            Key.Add => "Num +",
            Key.Subtract => "Num -",
            Key.Multiply => "Num *",
            Key.Divide => "Num /",
            Key.Decimal => "Num .",
            >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
            >= Key.NumPad0 and <= Key.NumPad9 => $"Num {(int)(key - Key.NumPad0)}",
            _ => key.ToString()
        };
    }

    /// <summary>
    /// Converts the hotkey to a canonical string representation suitable for serialization.
    /// </summary>
    /// <returns>An empty string if the hotkey is not valid.</returns>
    public override string ToString()
    {
        if (!IsValid)
            return string.Empty;

        if (IsTouchpadGesture)
            return $"{TouchpadPrefix}{Gesture}";

        string res = string.Empty;
        if (Modifiers != ModifierKeys.None)
            res += Modifiers.ToString().Replace(", ", "+");

        if (MainKey != Key.None)
        {
            if (res.Length > 0)
                res += "+";
            res += MainKey.ToString();
        }

        return res;
    }
}
