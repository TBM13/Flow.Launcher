using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.Versioning;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Logging;
using Microsoft.Toolkit.Uwp.Notifications;

namespace Flow.Launcher.Core;

[SupportedOSPlatform("windows10.0.19041.0")]
public class Notification : INotificationAPI, IDisposable
{
    private const int MaxPendingActions = 64;
    private static readonly TimeSpan ActionRetention = TimeSpan.FromMinutes(30);

    private readonly Logger<Notification> _logger;
    private readonly ConcurrentDictionary<string, (Action Action, long CreatedTimestamp)> _notificationActions = new();
    private bool _disposed;

    public Notification(Logger<Notification> logger)
    {
        _logger = logger;
        ToastNotificationManagerCompat.OnActivated += OnNotificationActivated;
    }

    private void OnNotificationActivated(ToastNotificationActivatedEventArgsCompat args)
    {
        string actionId = args.Argument;
        if (string.IsNullOrEmpty(actionId))
            return;

        if (_notificationActions.TryRemove(actionId, out (Action Action, long) entry))
        {
            try
            {
                entry.Action?.Invoke();
            }
            catch (Exception e)
            {
                _logger.LogError(e, $"Failed to execute notification button action '{actionId}'");
            }
        }
    }

    public void Show(string title, string subTitle = "", string iconPath = "")
    {
        string resolvedIconPath = ResolveIconPath(iconPath);

        try
        {
            new ToastContentBuilder()
                .AddText(title, hintMaxLines: 1)
                .AddText(subTitle)
                .AddAppLogoOverride(new Uri(resolvedIconPath))
                .Show();
        }
        catch (Exception e)
        {
            _logger.LogError(e, $"Failed to show notification: '{title}'");
        }
    }

    public void ShowWithButton(string title, string buttonText, Action buttonAction, string subTitle = "", string iconPath = "")
    {
        string resolvedIconPath = ResolveIconPath(iconPath);
        string guid = Guid.NewGuid().ToString();

        PruneStaleActions();
        _notificationActions[guid] = (buttonAction, Stopwatch.GetTimestamp());

        try
        {
            new ToastContentBuilder()
                .AddText(title, hintMaxLines: 1)
                .AddText(subTitle)
                .AddButton(buttonText, ToastActivationType.Background, guid)
                .AddAppLogoOverride(new Uri(resolvedIconPath))
                .Show();
        }
        catch (Exception e)
        {
            _notificationActions.TryRemove(guid, out _);
            _logger.LogError(e, $"Failed to show notification with button: '{title}'");
        }
    }

    public void ShowError(string title, string subTitle = "")
        => Show(title, subTitle, Constant.ErrorIcon);

    public void ShowErrorWithButton(string title, string buttonText, Action buttonAction, string subTitle = "")
        => ShowWithButton(title, buttonText, buttonAction, subTitle, Constant.ErrorIcon);

    private static string ResolveIconPath(string? iconPath)
    {
        if (!string.IsNullOrWhiteSpace(iconPath) && File.Exists(iconPath))
            return Path.GetFullPath(iconPath);

        return Constant.DefaultIcon;
    }

    private void PruneStaleActions()
    {
        if (_notificationActions.IsEmpty)
            return;

        long now = Stopwatch.GetTimestamp();
        foreach (KeyValuePair<string, (Action Action, long CreatedTimestamp)> kvp in _notificationActions)
        {
            if (Stopwatch.GetElapsedTime(kvp.Value.CreatedTimestamp, now) >= ActionRetention)
                _notificationActions.TryRemove(kvp.Key, out _);
        }

        if (_notificationActions.Count >= MaxPendingActions)
        {
            foreach (string oldestKey in _notificationActions
                .OrderBy(static kvp => kvp.Value.CreatedTimestamp)
                .Take(_notificationActions.Count - MaxPendingActions + 1)
                .Select(static kvp => kvp.Key))
            {
                _notificationActions.TryRemove(oldestKey, out _);
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, true))
            return;

        ToastNotificationManagerCompat.OnActivated -= OnNotificationActivated;
        _notificationActions.Clear();
    }
}
