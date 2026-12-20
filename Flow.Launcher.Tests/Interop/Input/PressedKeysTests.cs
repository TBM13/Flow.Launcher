using System.Windows.Input;
using Flow.Launcher.Interop.Input;
using Flow.Launcher.PluginSDK.Hotkeys;

namespace Flow.Launcher.Tests.Interop.Input;

public class PressedKeysTests
{
    private const uint VkLControl = 0xA2;
    private const uint VkLShift = 0xA0;
    private const uint VkA = 0x41;
    private const uint VkB = 0x42;

    [Fact]
    public void PressAndRelease_AcrossAllFourBitmaskSegments_TrackCountsAccurately()
    {
        PressedKeys keys = default;
        uint[] vks = [1, 63, 64, 127, 128, 191, 192, 255];

        foreach (uint vk in vks)
            keys = keys.PressKey(vk);

        Assert.Equal(vks.Length, keys.PressedCount);
        foreach (uint vk in vks)
            Assert.True(keys.KeyPressed(vk));

        // Out-of-range VKs are ignored safely
        Assert.Equal(keys, keys.PressKey(0));
        Assert.Equal(keys, keys.PressKey(256));

        foreach (uint vk in vks)
            keys = keys.ReleaseKey(vk);

        Assert.Equal(0, keys.PressedCount);
        Assert.Equal(default, keys);
    }

    [Fact]
    public void ToHotkey_HandlesSingleKey_ModifiersWithKey_AndRejectsMultipleNonModifiers()
    {
        PressedKeys ctrlShiftA = default(PressedKeys)
            .PressKey(VkLControl)
            .PressKey(VkLShift)
            .PressKey(VkA);

        Assert.Equal(2, ctrlShiftA.PressedModifiersCount);
        Assert.Equal(3, ctrlShiftA.PressedCount);

        Hotkey parsed = ctrlShiftA.ToHotkey();
        Assert.Equal(new Hotkey(Key.A, ModifierKeys.Control | ModifierKeys.Shift), parsed);

        // Pressing two non-modifier keys simultaneously is not a valid single-key hotkey
        PressedKeys twoMainKeys = ctrlShiftA.PressKey(VkB);
        Assert.Equal(default, twoMainKeys.ToHotkey());
    }
}
