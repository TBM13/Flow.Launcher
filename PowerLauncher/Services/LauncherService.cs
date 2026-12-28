using System.Windows;
using CommunityToolkit.Mvvm.DependencyInjection;
using PowerLauncher.Core.Settings;
using PowerLauncher.Core.Storage;
using PowerLauncher.PluginSDK.API;
using PowerLauncher.Settings;
using PowerLauncher.ViewModel;
using Microsoft.Extensions.DependencyInjection;

namespace PowerLauncher.Services;

/// <summary>
/// Implements <see cref="ILauncherAPI"/> to control the launcher window, query state, settings window, and app lifecycle.
/// </summary>
public sealed class LauncherService(
    MainViewModel mainVM,
    ISettingsAPI settings,
    PluginStorageService pluginStorage) : ILauncherAPI, IDisposable
{
    private readonly Lock _saveSettingsLock = new();
    private Window? _settingWindow;
    private bool _disposed;

    public bool IsLauncherWindowVisible => mainVM.MainWindowVisibilityStatus;

    public bool IsPluginActiveInCurrentQuery(string pluginId) => mainVM.IsPluginActiveInCurrentQuery(pluginId);

    public void ShowLauncherWindow() => mainVM.Show();

    public void HideLauncherWindow() => mainVM.Hide();

    public void ChangeQuery(string query, bool requery = false) => mainVM.ChangeQueryText(query, requery);

    public void ReQuery(bool reselect = true) => mainVM.ReQuery(reselect);

    public void OpenSettings()
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            if (_settingWindow is null)
            {
                IServiceScope scope = Ioc.Default.CreateScope();
                try
                {
                    _settingWindow = scope.ServiceProvider.GetRequiredService<SettingWindow>();

                    EventHandler closedHandler = null!;
                    closedHandler = (_, _) =>
                    {
                        _settingWindow.Closed -= closedHandler;
                        _settingWindow = null;
                        scope.Dispose();
                    };

                    _settingWindow.Closed += closedHandler;
                    _settingWindow.Show();
                    return;
                }
                catch
                {
                    _settingWindow = null;
                    scope.Dispose();
                    throw;
                }
            }

            if (_settingWindow.WindowState == WindowState.Minimized)
                _settingWindow.WindowState = settings.SettingWindowMaximized ? WindowState.Maximized : WindowState.Normal;
            _settingWindow.Activate();
            _settingWindow.Focus();
        });
    }

    public void SaveAllSettings()
    {
        lock (_saveSettingsLock)
        {
            settings.Save();
            pluginStorage.SaveAllSettings();
            pluginStorage.SaveAllCaches();
            mainVM.TrySave();
        }
    }

    public void RestartApp()
    {
        mainVM.Hide();
        App.App.RestartApp();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, true))
            return;

        SaveAllSettings();
    }
}
