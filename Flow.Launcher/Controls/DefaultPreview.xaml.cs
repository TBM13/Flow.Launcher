using System.Windows.Controls;

namespace Flow.Launcher.Controls;

public partial class DefaultPreview : UserControl
{
    public DefaultPreview()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => PreviewScrollViewer.ScrollToTop();
    }
}
