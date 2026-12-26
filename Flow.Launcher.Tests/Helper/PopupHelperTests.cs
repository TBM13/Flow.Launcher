using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Flow.Launcher.Helper;
using Flow.Launcher.Interop;
using Flow.Launcher.Tests.TestUtilities;

namespace Flow.Launcher.Tests.Helper;

[Collection(WpfUiCollection.Name)]
public class PopupHelperTests
{
    [Fact]
    public void UseSystemBackdrop_DoesNotDisableAllowsTransparency_ForToolTipPopup()
    {
        StaThreadHelper.Run(() =>
        {
            Style popupStyle = new(typeof(Popup));
            popupStyle.Setters.Add(new Setter(Popup.PopupAnimationProperty, PopupAnimation.None));
            popupStyle.Setters.Add(new Setter(PopupHelper.UseSystemBackdropProperty, true));

            Border target = new() { Width = 100, Height = 30 };
            Window window = new()
            {
                Width = 200,
                Height = 200,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Content = target
            };
            window.Resources.Add(typeof(Popup), popupStyle);

            ToolTip toolTip = new()
            {
                Content = "Sample tooltip",
                PlacementTarget = target
            };

            try
            {
                window.Show();
                toolTip.IsOpen = true;

                Popup? parentPopup = Assert.IsType<Popup>(toolTip.Parent);
                Assert.True(PopupHelper.GetUseSystemBackdrop(parentPopup));
                Assert.True(parentPopup.AllowsTransparency);
            }
            finally
            {
                toolTip.IsOpen = false;
                window.Close();
            }
        });
    }

    [Fact]
    public void UseSystemBackdrop_ConfiguresBorderChildPopup_WhenChildAssignedAfterAttachedProperty()
    {
        Assert.SkipUnless(WindowHelper.SupportsAcrylicPopup, "Acrylic popup backdrop is not supported on this OS version.");

        StaThreadHelper.Run(() =>
        {
            Border border = new()
            {
                Background = Brushes.White,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Margin = new Thickness(4),
                Effect = new DropShadowEffect()
            };

            Popup popup = new()
            {
                AllowsTransparency = true
            };

            PopupHelper.SetUseSystemBackdrop(popup, true);
            Assert.True(popup.AllowsTransparency);

            popup.Child = border;
            popup.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent, popup));

            Assert.False(popup.AllowsTransparency);
            Assert.Same(Brushes.Transparent, border.Background);
            Assert.Equal(new Thickness(0), border.BorderThickness);
            Assert.Equal(new CornerRadius(0), border.CornerRadius);
            Assert.Equal(new Thickness(0), border.Margin);
            Assert.Null(border.Effect);
        });
    }

    [Fact]
    public void UseSystemBackdrop_ConfiguresGridWrappedSubmenuBorder()
    {
        Assert.SkipUnless(WindowHelper.SupportsAcrylicPopup, "Acrylic popup backdrop is not supported on this OS version.");

        StaThreadHelper.Run(() =>
        {
            Border submenuBorder = new()
            {
                Background = Brushes.White,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(12, 10, 12, 18),
                Effect = new DropShadowEffect()
            };

            Grid wrapper = new();
            wrapper.Children.Add(submenuBorder);

            Popup popup = new()
            {
                AllowsTransparency = true,
                Child = wrapper
            };

            PopupHelper.SetUseSystemBackdrop(popup, true);

            Assert.False(popup.AllowsTransparency);
            Assert.Same(Brushes.Transparent, submenuBorder.Background);
            Assert.Equal(new Thickness(0), submenuBorder.BorderThickness);
            Assert.Equal(new CornerRadius(0), submenuBorder.CornerRadius);
            Assert.Equal(new Thickness(0), submenuBorder.Margin);
            Assert.Null(submenuBorder.Effect);
        });
    }
}
