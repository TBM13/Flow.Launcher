using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Windows;
using CommunityToolkit.Mvvm.DependencyInjection;
using PowerLauncher.AdminHelper.IPC;
using PowerLauncher.Core;
using PowerLauncher.Core.Hotkeys;
using PowerLauncher.Core.Image;
using PowerLauncher.Core.Plugin;
using PowerLauncher.Core.Settings;
using PowerLauncher.Core.Storage;
using PowerLauncher.Core.Text;
using PowerLauncher.Core.UserSettings;
using PowerLauncher.Helper;
using PowerLauncher.Interop;
using PowerLauncher.PluginSDK.API;
using PowerLauncher.PluginSDK.UI;
using PowerLauncher.Services;
using PowerLauncher.Settings;
using PowerLauncher.Settings.Pages;
using PowerLauncher.ViewModel;
using PowerLauncher.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using ZLogger;

namespace PowerLauncher.App;

public partial class App : Application
{
    private const string StartupRegistryKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupRegistryValueName = "PowerLauncher";
    private const string AutostartArg = "--autostart";
    private const string RestartArg = "--restart";

    public static bool IsAutostart { get; } =
        Environment.GetCommandLineArgs().Skip(1).Contains(AutostartArg, StringComparer.OrdinalIgnoreCase);

    private static Process? _adminHelperProcess;
    private IHost? _host;
    private ResourceDictionary? _customThemeDictionary;
    private bool? _isCustomThemeDark;
    private readonly ISettingsAPI _settings;
    private readonly PluginSDK.Logging.Logger<App>? _logger;
    private readonly bool _initialized;

    public static readonly string RuntimeInfo = "\n\n" +
        $"Version: {Constant.Version}\n" +
        $"IntPtr Length: {IntPtr.Size}\n" +
        $"x64: {Environment.Is64BitOperatingSystem}";

    [STAThread]
    public static int Main()
    {
        if (Environment.IsPrivilegedProcess)
        {
            MessageBox.Show("PowerLauncher must run without administrator privileges.",
                Constant.PowerLauncher, MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }

        bool isRestart = Environment.GetCommandLineArgs().Skip(1).Contains(RestartArg, StringComparer.OrdinalIgnoreCase);

        // Ensure only one instance of the app is running
        if (!SingleInstance.TryAcquire(
            @"Local\PowerLauncher_UniqueAppMutex",
            out var instance, isRestart ? TimeSpan.FromMilliseconds(5000) : TimeSpan.Zero))
        {
            MessageBox.Show("Another instance of PowerLauncher is already running.");
            return 1;
        }

        try
        {
            // Setup early logger (the real one isn't available until after DI is configured)
            EarlyLoggerFactory earlyLoggerFactory = new();

            // Load settings
            ISettingsAPI settings;
            try
            {
                settings = SettingsFactory.LoadSettings(earlyLoggerFactory);
            }
            catch (Exception e)
            {
                MessageBox.Show($"Failed to load settings:\n\n{e}",
                    Constant.PowerLauncher, MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }

            // Start the admin helper so we can connect to it
            try
            {
                StartAdminHelper(settings.StartOnSystemStartup);
            }
            catch (Exception e)
            {
                MessageBox.Show(
                    $"PowerLauncher could not start AdminHelper with administrator privileges." +
                    $" Global hotkeys require AdminHelper.\n\n{e.Message}",
                    Constant.PowerLauncher, MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }

            // Setup DI container
            IHost host;
            try
            {
                host = BuildHost(settings);
                // Handoff early logs to the real logger factory
                earlyLoggerFactory.FlushAndHandoff(Ioc.Default.GetRequiredService<ILoggerFactory>());
            }
            catch (Exception e)
            {
                MessageBox.Show($"Failed to build DI container:\n\n{e}",
                    Constant.PowerLauncher, MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }

            // Create & initialize the app
            App application;
            try
            {
                application = new(host, settings);
                application.InitializeComponent();
            }
            catch (Exception e)
            {
                Ioc.Default.GetService<ILoggerFactory>()?.CreateLogger<App>()
                    .LogCritical(e, "Failed to initialize application");
                host.Dispose();
                MessageBox.Show($"Failed to initialize application:\n\n{e}",
                    Constant.PowerLauncher, MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }

            try
            {
                return application.Run();
            }
            finally
            {
                // Run after WPF shuts down the dispatcher so Dispatcher.HasShutdownStarted is true
                // and plugins checking it (or awaiting without ConfigureAwait(false)) cannot deadlock shutdown.
                Task.Run(application.CleanUpAndFlushAsync).GetAwaiter().GetResult();
            }
        }
        finally
        {
            StopAdminHelper();
            instance.Dispose();
        }
    }

    private static void StartAdminHelper(bool startOnSystemStartup)
    {
        string helperPath = AdminHelper.IPC.Const.AdminHelperExecutable;
        if (!File.Exists(helperPath))
            throw new FileNotFoundException("AdminHelper was not found next to PowerLauncher", helperPath);

        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier userSid = identity.User
            ?? throw new InvalidOperationException("PowerLauncher has no user SID");

        // If possible, try start AdminHelper through a scheduled task so it can run elevated without UAC prompt
        if (startOnSystemStartup && AdminHelperTask.TryStart(userSid, helperPath))
            return;

        // Fallback to starting AdminHelper directly with UAC prompt
        using Process currentProcess = Process.GetCurrentProcess();
        ProcessStartInfo startInfo = new()
        {
            FileName = helperPath,
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden
        };
        startInfo.ArgumentList.Add("--client-sid");
        startInfo.ArgumentList.Add(userSid.Value);
        startInfo.ArgumentList.Add("--session-id");
        startInfo.ArgumentList.Add(currentProcess.SessionId.ToString());
        if (startOnSystemStartup)
            startInfo.ArgumentList.Add("--register-task");
        else if (AdminHelperTask.IsRegisteredAndValid(userSid, helperPath))
            startInfo.ArgumentList.Add("--unregister-task");

        _adminHelperProcess = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Failed to launch AdminHelper");
    }

    private static void StopAdminHelper()
    {
        if (_adminHelperProcess is null)
            return;

        try
        {
            _adminHelperProcess.WaitForExit(3000);
        }
        catch { }
        finally
        {
            _adminHelperProcess.Dispose();
            _adminHelperProcess = null;
        }
    }

    /// <summary>
    /// Restarts the application.
    /// </summary>
    public static void RestartApp()
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = Environment.ProcessPath,
            Arguments = RestartArg,
            UseShellExecute = true
        };

        using Process? process = Process.Start(startInfo);
        if (Current.Dispatcher.CheckAccess())
            Current.Shutdown();
        else
            Current.Dispatcher.BeginInvoke(() => Current.Shutdown());
    }

    /// <summary>
    /// Creates and configures the DI container.
    /// </summary>
    private static IHost BuildHost(ISettingsAPI settings)
    {
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = AppContext.BaseDirectory
        });

        // Configure logging
        LogFileManager.TryAddSessionFileLogger(builder.Logging, DataLocation.LogsDirectory);

        if (Debugger.IsAttached)
        {
            builder.Logging.AddDebug();
        }
#if DEBUG
        builder.Logging.AddZLoggerConsole(LogFileManager.ConfigureZLoggerOptions);
        builder.Logging.SetMinimumLevel(Debugger.IsAttached ? LogLevel.Trace : LogLevel.Debug);
#else
        builder.Logging.SetMinimumLevel(LogLevel.Information);
#endif
        builder.Logging.AddFilter("Microsoft", LogLevel.Warning);

        // Configure services
        builder.Services
            // Core services
            .AddSingleton(typeof(PluginSDK.Logging.Logger<>))
            .AddSingleton(settings)
            .AddSingleton<AdminHelperClient>()
            .AddSingleton<IGlobalHotkeyService, AdminHelperGlobalHotkeyService>()
            .AddSingleton<HotkeyManager>()
            .AddSingleton<IImageLoader, ImageLoader>()
            .AddSingleton<IStringMatcher, StringMatcher>()
            .AddSingleton<INotificationAPI, Notification>()
            .AddSingleton<IClipboardAPI, ClipboardService>()
            .AddSingleton<PluginStorageService>()
            .AddSingleton<IStorageAPI>(sp => sp.GetRequiredService<PluginStorageService>())
            .AddSingleton<PluginManager>()
            .AddSingleton<IPluginAPI>(sp => sp.GetRequiredService<PluginManager>())
            .AddSingleton<IHotkeyAPI, HotkeyAPIService>()
            .AddSingleton<IInputCaptureAPI, AdminHelperInputCaptureService>()
            .AddSingleton<ILauncherAPI, LauncherService>()
            .AddSingleton<PluginContextServices>()

            // Launcher Window
            .AddSingleton<MainWindow>()
            .AddSingleton<MainViewModel>()

            // Settings
            .AddTransient<SettingWindow>()
            .AddTransient<SettingViewModel>()
            .AddTransient<SettingsGeneralViewModel>()
            .AddTransient<SettingsThemeViewModel>()
            .AddTransient<SettingsPluginsViewModel>()
            .AddTransient<SettingsHotkeyViewModel>()
            .AddTransient<SettingsAboutViewModel>();

        IHost host = builder.Build();
        Ioc.Default.ConfigureServices(host.Services);
        return host;
    }

    public App(IHost host, ISettingsAPI settings)
    {
        _host = host;
        _settings = settings;
        _logger = Ioc.Default.GetRequiredService<PluginSDK.Logging.Logger<App>>();

        // Now that everything is initialized we can be more relaxed with exception handling
        SetupErrorHandling();

        _initialized = true;
    }

    public void ApplyTheme(ColorScheme scheme)
    {
        ApplicationHelper.SetAppMode(scheme switch
        {
            ColorScheme.System => AppMode.AllowDark,
            ColorScheme.Light => AppMode.ForceLight,
            ColorScheme.Dark => AppMode.ForceDark,
            _ => throw new InvalidOperationException($"Unknown color scheme: {scheme}")
        });

#pragma warning disable WPF0001 // Application.ThemeMode is marked experimental in WPF
        ThemeMode = scheme switch
        {
            ColorScheme.System => ThemeMode.System,
            ColorScheme.Light => ThemeMode.Light,
            ColorScheme.Dark => ThemeMode.Dark,
            _ => throw new InvalidOperationException($"Unknown color scheme: {scheme}")
        };
#pragma warning restore WPF0001

        UpdateCustomThemeDictionary(scheme);
    }

    private void UpdateCustomThemeDictionary(ColorScheme scheme)
    {
        bool isDark = scheme switch
        {
            ColorScheme.Dark => true,
            ColorScheme.Light => false,
            ColorScheme.System => IsSystemDarkTheme(),
            _ => true
        };

        if (_isCustomThemeDark == isDark)
            return;

        _isCustomThemeDark = isDark;
        Uri source = new(isDark ? "pack://application:,,,/Resources/Dark.xaml" : "pack://application:,,,/Resources/Light.xaml");
        ResourceDictionary newDictionary = new() { Source = source };

        if (_customThemeDictionary is not null)
            Resources.MergedDictionaries.Remove(_customThemeDictionary);

        _customThemeDictionary = newDictionary;
        Resources.MergedDictionaries.Add(_customThemeDictionary);
    }

    private static bool IsSystemDarkTheme()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is not int value || value == 0;
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General && _settings.ColorScheme == ColorScheme.System)
        {
            Dispatcher.InvokeAsync(() =>
            {
                ApplicationHelper.SetAppMode(AppMode.AllowDark);
                UpdateCustomThemeDictionary(ColorScheme.System);
            });
        }
    }

    // TODO: Double-check whether async here is a good idea
    protected override async void OnStartup(StartupEventArgs e)
    {
        // Ensure the constructor has completed successfully
        // since this method might still be called even if it threw an exception
        if (!_initialized)
            return;

        base.OnStartup(e);

        SmoothScrollHelper.Initialize();

        HotkeyManager hotkeyManager = Ioc.Default.GetRequiredService<HotkeyManager>();
        NavigationHelper.Initialize(
            hotkeyManager.TryResolveNavigation,
            static () => WindowHelper.TryGetCursorPositionPhysical(out int x, out int y) ? (x, y) : null);

        // Because new message box api uses MessageBoxEx window,
        // if it is created and closed before the launcher window is created, it will cause the application to exit.
        // So set to OnExplicitShutdown to prevent the application from shutting down before the launcher window is created
        Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // Apply theme
        ApplyTheme(_settings.ColorScheme);
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _logger!.LogInfo($"Begin PowerLauncher startup ----------------------------------------------------");
        _logger.LogInfo($"Runtime info:{RuntimeInfo}");

        // Sync startup run registry entry and react to setting changes
        SyncStartupRegistration(isInitialStartup: true);
        _settings.PropertyChanged += (_, args) =>
        {
            switch (args.PropertyName)
            {
                case nameof(ISettingsAPI.StartOnSystemStartup):
                    _ = Task.Run(() =>
                    {
                        SyncStartupRegistration(isInitialStartup: false);
                        _settings.Save();
                    });
                    break;
                case nameof(ISettingsAPI.ColorScheme):
                    ApplyTheme(_settings.ColorScheme);
                    break;
            }
        };

        // Initialize MainWindow (which also resolves HotkeyManager and MainViewModel)
        Ioc.Default.GetRequiredService<MainWindow>();

        // Ensure we support reading files with old encodings such as Windows-1252
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        _logger.LogInfo($"End PowerLauncher startup ------------------------------------------------------");

        _logger.LogInfo($"Begin plugin initialization ----------------------------------------------------");
        PluginManager pluginManager = Ioc.Default.GetRequiredService<PluginManager>();
        await Task.Run(() => pluginManager.LoadPlugins(_settings.PluginSettings));
        await pluginManager.InitializePluginsAsync(Ioc.Default.GetRequiredService<PluginContextServices>());

        // Refresh home page after plugins are initialized because users may open the launcher window during plugin initialization
        // And home page is created without full plugin list
        MainViewModel mainVM = Ioc.Default.GetRequiredService<MainViewModel>();
        if (!string.IsNullOrEmpty(_settings.HomeQueryPluginID) && string.IsNullOrEmpty(mainVM.QueryText))
        {
            mainVM.QueryResults();
        }

        // Save all settings since we possibly update the plugin environment paths
        await Task.Run(Ioc.Default.GetRequiredService<ILauncherAPI>().SaveAllSettings);

        _logger.LogInfo($"End plugin initialization ------------------------------------------------------");
    }

    /// <summary>
    /// Synchronizes the startup registry entry and AdminHelper scheduled task with the user's startup setting.
    /// </summary>
    private void SyncStartupRegistration(bool isInitialStartup)
    {
        try
        {
            string? processPath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(processPath))
            {
                string expectedValue = $"\"{processPath}\" {AutostartArg}";
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(StartupRegistryKeyPath, writable: true);
                if (key is not null)
                {
                    string? currentValue = key.GetValue(StartupRegistryValueName) as string;
                    if (_settings.StartOnSystemStartup)
                    {
                        if (!string.Equals(currentValue, expectedValue, StringComparison.OrdinalIgnoreCase))
                            key.SetValue(StartupRegistryValueName, expectedValue, RegistryValueKind.String);
                    }
                    else
                        key.DeleteValue(StartupRegistryValueName, throwOnMissingValue: false);
                }
            }

            if (!isInitialStartup)
            {
                Ioc.Default.GetRequiredService<AdminHelperClient>().SetScheduledTask(_settings.StartOnSystemStartup);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, $"Failed to synchronize startup registration");
        }
    }

    private void SetupErrorHandling()
    {
        void HandleException(Exception? ex, string message)
        {
            if (_logger is not null)
            {
                if (ex is not null)
                    _logger.LogCritical(ex, $"{message}");
                else
                    _logger.LogCritical($"{message}");
            }
            else
            {
                Trace.WriteLine($"{message}\n{ex}");
                Console.Error.WriteLine($"{message}\n{ex}");
            }

            Exception exceptionToReport = ex ?? new($"{message} (No exception provided)");
            MessageBox.Show($"{message}\n\n{exceptionToReport}", Constant.PowerLauncher,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }

        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                HandleException(ex, "Unhandled exception");
            else
                HandleException(null, "Unhandled exception");

            Task.Run(CleanUpAndFlushAsync).GetAwaiter().GetResult();
        };

        DispatcherUnhandledException += (s, e) =>
        {
            // Prevent app from crashing immediately
            e.Handled = true;

            HandleException(e.Exception, "WPF dispatcher unhandled exception");
        };

        TaskScheduler.UnobservedTaskException += (s, e) =>
        {
            e.SetObserved();
            try
            {
                _logger?.LogCritical(e.Exception, $"Unobserved task exception");
            }
            catch
            {
                Console.Error.WriteLine($"Unobserved task exception\n{e.Exception}");
            }

            // Never block the GC finalizer thread with a modal MessageBox
            if (Dispatcher is { HasShutdownStarted: false } dispatcher)
            {
                dispatcher.BeginInvoke(() =>
                    MessageBox.Show($"Unobserved task exception\n\n{e.Exception}", Constant.PowerLauncher,
                        MessageBoxButton.OK, MessageBoxImage.Error));
            }
        };
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _logger?.LogInfo($"Exiting -------------------------------------------------------");
        base.OnExit(e);
    }

    private async Task CleanUpAndFlushAsync()
    {
        // Ensure dispose is not called by multiple threads at the same time
        IHost? host = Interlocked.Exchange(ref _host, null);
        if (host is null)
            return;

        try
        {
            await host.StopAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            // We should not use the logger service here since it may have already been disposed
            string msg = $"Failed to stop host: {e}";
            Trace.WriteLine(msg);
            Console.Error.WriteLine(msg);
        }

        try
        {
            if (host is IAsyncDisposable asyncHost)
                await asyncHost.DisposeAsync().ConfigureAwait(false);
            else
                host.Dispose();
        }
        catch (Exception e)
        {
            string msg = $"Failed to dispose host: {e}";
            Trace.WriteLine(msg);
            Console.Error.WriteLine(msg);
        }
    }
}
