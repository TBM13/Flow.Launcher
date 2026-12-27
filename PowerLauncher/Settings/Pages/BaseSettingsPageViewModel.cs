using CommunityToolkit.Mvvm.ComponentModel;

namespace PowerLauncher.Settings.Pages;

public abstract class BaseSettingsPageViewModel : ObservableObject
{
    public abstract string Title { get; }

    public virtual void OnNavigatedTo()
    {
    }
}
