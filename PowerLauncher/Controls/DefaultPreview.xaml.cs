using System.Windows.Controls;

namespace PowerLauncher.Controls;

public partial class DefaultPreview : UserControl
{
    public DefaultPreview()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => PreviewScrollViewer.ScrollToTop();
    }
}
