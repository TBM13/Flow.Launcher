namespace Flow.Launcher.PluginSDK.API;

/// <summary>
/// Displays desktop toast notifications.
/// </summary>
public interface INotificationAPI
{
    /// <summary>
    /// Shows a notification message.
    /// </summary>
    /// <param name="title">Notification title.</param>
    /// <param name="subTitle">Optional notification subtitle.</param>
    /// <param name="iconPath">Optional icon path.</param>
    void Show(string title, string subTitle = "", string iconPath = "");

    /// <summary>
    /// Shows a notification message with an interactive button.
    /// </summary>
    /// <param name="title">Notification title.</param>
    /// <param name="buttonText">Button label text.</param>
    /// <param name="buttonAction">Action invoked when the button is clicked.</param>
    /// <param name="subTitle">Optional notification subtitle.</param>
    /// <param name="iconPath">Optional icon path.</param>
    void ShowWithButton(string title, string buttonText, Action buttonAction, string subTitle = "", string iconPath = "");

    /// <summary>
    /// Shows an error notification using Flow Launcher's standard error icon.
    /// </summary>
    /// <param name="title">Notification title.</param>
    /// <param name="subTitle">Optional notification subtitle.</param>
    void ShowError(string title, string subTitle = "");

    /// <summary>
    /// Shows an error notification with an interactive button using Flow Launcher's standard error icon.
    /// </summary>
    /// <param name="title">Notification title.</param>
    /// <param name="buttonText">Button label text.</param>
    /// <param name="buttonAction">Action invoked when the button is clicked.</param>
    /// <param name="subTitle">Optional notification subtitle.</param>
    void ShowErrorWithButton(string title, string buttonText, Action buttonAction, string subTitle = "");
}
