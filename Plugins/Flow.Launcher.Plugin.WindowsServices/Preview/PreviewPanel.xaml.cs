using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Flow.Launcher.Interop.Services;
using Flow.Launcher.PluginSDK.API;

namespace Flow.Launcher.Plugin.WindowsServices.Preview;

public partial class PreviewPanel : UserControl
{
    private sealed record DependencyChipItem(string ServiceName, string DisplayName, bool IsGroup)
    {
        public string ChipText => IsGroup ? $"+{ServiceName}" : ServiceName;
    }

    private readonly ServiceInfo _service;
    private readonly IReadOnlyDictionary<string, string> _displayNameMap;
    private readonly string _actionKeyword;
    private readonly Func<ServiceInfo, ServiceAction, Task<bool>> _executeAction;
    private readonly IPublicAPI _api;
    private readonly string _registryPath;
    private CancellationTokenSource? _cts;

    private string? _binaryPath;
    private string? _serviceDllPath;
    private bool _detailsLoaded;
    private bool _isActionRunning;

    public PreviewPanel(
        ServiceInfo service,
        IReadOnlyDictionary<string, string> displayNameMap,
        string actionKeyword,
        Func<ServiceInfo, ServiceAction, Task<bool>> executeAction,
        IPublicAPI api)
    {
        _service = service;
        _displayNameMap = displayNameMap;
        _actionKeyword = actionKeyword;
        _executeAction = executeAction;
        _api = api;
        _registryPath = $@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\{service.ServiceName}";

        InitializeComponent();
        PopulateHeaderAndQuickActions();
    }

    private void PopulateHeaderAndQuickActions()
    {
        DisplayNameTextBlock.Text = _service.DisplayName;
        ServiceNameTextBlock.Text = _service.ServiceName;
        StatusBadgeTextBlock.Text = _service.FormattedState;
        StartTypeBadgeTextBlock.Text = _service.FormattedStartType;
        RegistryPathTextBlock.Text = _registryPath;

        ApplyStatusBadgeColors();
        UpdateStartupOptionsSelection();

        TypeValueTextBlock.Text = _service.IsInteractive
            ? $"{_service.FormattedKind} (Interactive)"
            : _service.FormattedKind;

        if (_service.ProcessId > 0)
        {
            PidLabel.Visibility = Visibility.Visible;
            PidButton.Visibility = Visibility.Visible;
            PidValueTextBlock.Text = _service.ProcessId.ToString(CultureInfo.InvariantCulture);
        }

        if (_service.IsRunning)
        {
            if (_service.CanStop)
                StopButton.Visibility = Visibility.Visible;
            if (_service.CanStop && !_service.IsDisabled)
                RestartButton.Visibility = Visibility.Visible;
            if (_service.CanPauseAndContinue)
                PauseButton.Visibility = Visibility.Visible;
        }
        else if (_service.IsPaused)
        {
            if (_service.CanPauseAndContinue)
                ResumeButton.Visibility = Visibility.Visible;
            if (_service.CanStop && !_service.IsDisabled)
                RestartButton.Visibility = Visibility.Visible;
            if (_service.CanStop)
                StopButton.Visibility = Visibility.Visible;
        }
        else if (_service.IsStopped && !_service.IsDisabled)
        {
            StartButton.Visibility = Visibility.Visible;
        }
    }

    private void ApplyStatusBadgeColors()
    {
        Color dotColor;
        Color bgColor;
        Color borderColor;

        if (_service.IsRunning)
        {
            dotColor = Color.FromRgb(0x22, 0xC5, 0x5E);
            bgColor = Color.FromArgb(0x22, 0x22, 0xC5, 0x5E);
            borderColor = Color.FromArgb(0x55, 0x22, 0xC5, 0x5E);
        }
        else if (_service.IsPaused)
        {
            dotColor = Color.FromRgb(0xF5, 0x9E, 0x0B);
            bgColor = Color.FromArgb(0x22, 0xF5, 0x9E, 0x0B);
            borderColor = Color.FromArgb(0x55, 0xF5, 0x9E, 0x0B);
        }
        else if (_service.IsPending)
        {
            dotColor = Color.FromRgb(0x3B, 0x82, 0xF6);
            bgColor = Color.FromArgb(0x22, 0x3B, 0x82, 0xF6);
            borderColor = Color.FromArgb(0x55, 0x3B, 0x82, 0xF6);
        }
        else if (_service.IsDisabled && _service.IsStopped)
        {
            dotColor = Color.FromRgb(0xEF, 0x44, 0x44);
            bgColor = Color.FromArgb(0x20, 0xEF, 0x44, 0x44);
            borderColor = Color.FromArgb(0x55, 0xEF, 0x44, 0x44);
        }
        else
        {
            dotColor = Color.FromRgb(0x9C, 0xA3, 0xAF);
            bgColor = Color.FromArgb(0x1E, 0x9C, 0xA3, 0xAF);
            borderColor = Color.FromArgb(0x44, 0x9C, 0xA3, 0xAF);
        }

        StatusDot.Fill = new SolidColorBrush(dotColor);
        StatusBadgeBorder.Background = new SolidColorBrush(bgColor);
        StatusBadgeBorder.BorderBrush = new SolidColorBrush(borderColor);
    }

    private async Task LoadDetailsAsync(CancellationToken token)
    {
        ServiceDetails? details;
        try
        {
            details = await Task.Run(
                () => ServiceHelper.GetServiceDetails(_service.ServiceName, _displayNameMap),
                token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch
        {
            return;
        }

        if (token.IsCancellationRequested || details is null)
            return;

        ApplyDetails(details);
        _detailsLoaded = true;
    }

    private void ApplyDetails(ServiceDetails details)
    {
        if (!string.IsNullOrWhiteSpace(details.Description))
        {
            DescriptionTextBlock.Text = details.Description;
            DescriptionTextBlock.FontStyle = FontStyles.Normal;
            DescriptionTextBlock.Opacity = 1.0;
        }
        else
        {
            DescriptionTextBlock.Text = "No description available.";
            DescriptionTextBlock.FontStyle = FontStyles.Italic;
            DescriptionTextBlock.Opacity = 0.65;
        }

        if (_service.ProcessId > 0)
            PidValueTextBlock.Text = _service.ProcessId.ToString(CultureInfo.InvariantCulture);

        if (!string.IsNullOrWhiteSpace(details.LogOnAs))
        {
            LogOnLabel.Visibility = Visibility.Visible;
            LogOnValueTextBlock.Visibility = Visibility.Visible;
            LogOnValueTextBlock.Text = details.LogOnAs;
        }

        if (details.TriggerCount > 0)
        {
            TriggersLabel.Visibility = Visibility.Visible;
            TriggersValueTextBlock.Visibility = Visibility.Visible;
            TriggersValueTextBlock.Text = details.TriggerCount == 1
                ? "1 trigger configured"
                : $"{details.TriggerCount} triggers configured";
        }

        if (!string.IsNullOrWhiteSpace(details.LoadOrderGroup))
        {
            GroupLabel.Visibility = Visibility.Visible;
            GroupValueTextBlock.Visibility = Visibility.Visible;
            GroupValueTextBlock.Text = details.LoadOrderGroup;
        }

        if (!string.IsNullOrWhiteSpace(details.BinaryPathName))
        {
            _binaryPath = details.BinaryPathName;
            BinaryPathTextBlock.Text = details.BinaryPathName;
            BinaryPathSection.Visibility = Visibility.Visible;
        }

        if (!string.IsNullOrWhiteSpace(details.ServiceDllPath))
        {
            _serviceDllPath = details.ServiceDllPath;
            ServiceDllTextBlock.Text = details.ServiceDllPath;
            ServiceDllSection.Visibility = Visibility.Visible;
        }

        if (details.Dependencies.Count > 0)
        {
            DependenciesHeader.Text = $"DEPENDS ON ({details.Dependencies.Count})";
            DependenciesItemsControl.ItemsSource = details.Dependencies
                .Select(d => new DependencyChipItem(d.ServiceName, d.DisplayName, d.IsGroup))
                .ToList();
            DependenciesSection.Visibility = Visibility.Visible;
        }

        if (details.Dependents.Count > 0)
        {
            DependentsHeader.Text = $"REQUIRED BY ({details.Dependents.Count})";
            DependentsItemsControl.ItemsSource = details.Dependents
                .Select(d => new DependencyChipItem(d.ServiceName, d.DisplayName, d.IsGroup))
                .ToList();
            DependentsSection.Visibility = Visibility.Visible;
        }
    }

    private async Task RunActionAsync(ServiceAction action)
    {
        if (_isActionRunning)
            return;

        SetActionButtonsEnabled(false);
        try
        {
            await _executeAction(_service, action);
        }
        finally
        {
            SetActionButtonsEnabled(true);
        }
    }

    private void SetActionButtonsEnabled(bool enabled)
    {
        _isActionRunning = !enabled;
        if (!enabled)
            StartTypePopup.IsOpen = false;

        StartButton.IsEnabled = enabled;
        ResumeButton.IsEnabled = enabled;
        StopButton.IsEnabled = enabled;
        RestartButton.IsEnabled = enabled;
        PauseButton.IsEnabled = enabled;
        StartTypeButton.IsEnabled = enabled;
    }

    private ServiceAction? GetCurrentStartupAction() => _service.StartType switch
    {
        ServiceStartType.Automatic when _service.IsDelayedAutoStart => ServiceAction.SetAutomaticDelayed,
        ServiceStartType.Automatic => ServiceAction.SetAutomatic,
        ServiceStartType.Manual => ServiceAction.SetManual,
        ServiceStartType.Disabled => ServiceAction.SetDisabled,
        _ => null
    };

    private void UpdateStartupOptionsSelection()
    {
        ServiceAction? current = GetCurrentStartupAction();
        AutoCheckIcon.Visibility = current == ServiceAction.SetAutomatic ? Visibility.Visible : Visibility.Collapsed;
        DelayedAutoCheckIcon.Visibility = current == ServiceAction.SetAutomaticDelayed ? Visibility.Visible : Visibility.Collapsed;
        ManualCheckIcon.Visibility = current == ServiceAction.SetManual ? Visibility.Visible : Visibility.Collapsed;
        DisabledCheckIcon.Visibility = current == ServiceAction.SetDisabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StartTypeButton_Click(object sender, RoutedEventArgs e)
    {
        StartTypePopup.IsOpen = !StartTypePopup.IsOpen;
    }

    private async void StartupOption_Click(object sender, RoutedEventArgs e)
    {
        StartTypePopup.IsOpen = false;

        if (sender is not FrameworkElement { Tag: string tag })
            return;

        ServiceAction targetAction = tag switch
        {
            "Automatic" => ServiceAction.SetAutomatic,
            "AutomaticDelayed" => ServiceAction.SetAutomaticDelayed,
            "Manual" => ServiceAction.SetManual,
            "Disabled" => ServiceAction.SetDisabled,
            _ => throw new InvalidOperationException($"Unknown startup option '{tag}'")
        };

        if (targetAction == GetCurrentStartupAction())
            return;

        await RunActionAsync(targetAction);
    }

    private async void StartButton_Click(object sender, RoutedEventArgs e)
        => await RunActionAsync(ServiceAction.Start);

    private async void ResumeButton_Click(object sender, RoutedEventArgs e)
        => await RunActionAsync(ServiceAction.Continue);

    private async void StopButton_Click(object sender, RoutedEventArgs e)
        => await RunActionAsync(ServiceAction.Stop);

    private async void RestartButton_Click(object sender, RoutedEventArgs e)
        => await RunActionAsync(ServiceAction.Restart);

    private async void PauseButton_Click(object sender, RoutedEventArgs e)
        => await RunActionAsync(ServiceAction.Pause);

    private void CopyServiceName_Click(object sender, RoutedEventArgs e)
        => _api.CopyToClipboard(_service.ServiceName);

    private void CopyPid_Click(object sender, RoutedEventArgs e)
    {
        if (_service.ProcessId > 0)
            _api.CopyToClipboard(_service.ProcessId.ToString(CultureInfo.InvariantCulture));
    }

    private void CopyBinaryPath_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_binaryPath))
            _api.CopyToClipboard(_binaryPath);
    }

    private void CopyServiceDll_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_serviceDllPath))
            _api.CopyToClipboard(_serviceDllPath);
    }

    private void CopyRegistryPath_Click(object sender, RoutedEventArgs e)
        => _api.CopyToClipboard(_registryPath);

    private void DependencyChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: DependencyChipItem item } || item.IsGroup)
            return;

        string targetQuery = string.IsNullOrEmpty(_actionKeyword)
            ? item.ServiceName
            : $"{_actionKeyword} {item.ServiceName}";
        _api.ChangeQuery(targetQuery);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_detailsLoaded || _cts is not null)
            return;

        _cts = new CancellationTokenSource();
        _ = LoadDetailsAsync(_cts.Token);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        StartTypePopup.IsOpen = false;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }
}
