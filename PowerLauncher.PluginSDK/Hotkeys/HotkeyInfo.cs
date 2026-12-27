using CommunityToolkit.Mvvm.ComponentModel;

namespace PowerLauncher.PluginSDK.Hotkeys;

/// <summary>
/// Represents the scope in which a hotkey can be triggered.
/// </summary>
public enum HotkeyScope
{
    Global,
    App,
    Result
}

/// <summary>
/// Wraps a synchronous or asynchronous per-result hotkey handler.
/// </summary>
public readonly struct ResultHotkeyHandler
{
    private readonly Func<ActionContext, bool>? _syncAction;
    private readonly Func<ActionContext, ValueTask<bool>>? _asyncAction;

    public bool HasHandler => _syncAction is not null || _asyncAction is not null;

    public ResultHotkeyHandler(Func<ActionContext, bool> action) => _syncAction = action;
    public ResultHotkeyHandler(Func<ActionContext, ValueTask<bool>> asyncAction) => _asyncAction = asyncAction;

    public ValueTask<bool> ExecuteAsync(ActionContext context) =>
        _asyncAction?.Invoke(context) ?? ValueTask.FromResult(_syncAction?.Invoke(context) ?? false);

    public static implicit operator ResultHotkeyHandler(Func<ActionContext, bool> action) => new(action);
    public static implicit operator ResultHotkeyHandler(Func<ActionContext, ValueTask<bool>> asyncAction) => new(asyncAction);
}

/// <summary>
/// Represents the information of a hotkey that can be triggered even when
/// PowerLauncher is not focused and not visible.
/// </summary>
public class GlobalHotkeyInfo : HotkeyInfo
{
    public override HotkeyScope Scope => HotkeyScope.Global;

    /// <summary>
    /// The action that will be executed when the hotkey is triggered.
    /// </summary>
    public Action? OnHotkeyTriggered { get; init; }

    /// <summary>
    /// The asynchronous action that will be executed when the hotkey is triggered.
    /// </summary>
    public Func<ValueTask>? OnHotkeyTriggeredAsync { get; init; }

    public ValueTask ExecuteAsync()
    {
        if (OnHotkeyTriggeredAsync is not null)
            return OnHotkeyTriggeredAsync();

        OnHotkeyTriggered?.Invoke();
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Represents the information of a hotkey that can be triggered when PowerLauncher is focused.
/// </summary>
public class AppHotkeyInfo : HotkeyInfo
{
    public override HotkeyScope Scope => HotkeyScope.App;

    /// <summary>
    /// Optional built-in hotkey that always triggers this action and cannot be changed or disabled.
    /// When set, <see cref="HotkeyInfo.Hotkey"/> acts as an optional extra hotkey.
    /// </summary>
    public Hotkey FixedHotkey { get; internal init; }

    /// <summary>
    /// Optional built-in <see cref="Hotkeys.NavigationAction"/> associated with this hotkey.
    /// </summary>
    public NavigationAction? NavigationAction { get; internal init; }

    /// <summary>
    /// Optional synchronous predicate evaluated before consuming the key event.
    /// Receives the pressed <see cref="Hotkey"/>; return false to let the key press fall through to the query box.
    /// </summary>
    public Func<Hotkey, bool>? CanExecute { get; set; }

    /// <summary>
    /// The action that will be executed when the hotkey is triggered.
    /// </summary>
    public Action? OnHotkeyTriggered { get; set; }

    /// <summary>
    /// The asynchronous action that will be executed when the hotkey is triggered.
    /// </summary>
    public Func<ValueTask>? OnHotkeyTriggeredAsync { get; set; }

    public bool HasHandler => OnHotkeyTriggered is not null || OnHotkeyTriggeredAsync is not null;

    public ValueTask ExecuteAsync()
    {
        if (OnHotkeyTriggeredAsync is not null)
            return OnHotkeyTriggeredAsync();

        OnHotkeyTriggered?.Invoke();
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Represents the information of a hotkey tied to the <see cref="Result"/>s of a plugin.
/// </summary>
/// <remarks>
/// The hotkey will only be triggerable when one of the plugin's results is selected.
/// Plugins can provide a shared handler via <see cref="OnHotkeyTriggered"/> / <see cref="OnHotkeyTriggeredAsync"/>
/// (optionally guarded by <see cref="CanExecute"/>), and/or attach per-result handlers on individual
/// <see cref="Result"/> instances via <see cref="Result.HotkeyActions"/>.
/// </remarks>
public class ResultHotkeyInfo : HotkeyInfo
{
    public override HotkeyScope Scope => HotkeyScope.Result;

    /// <summary>
    /// Optional synchronous predicate evaluated for the shared handler before consuming the key event.
    /// </summary>
    public Func<Result, bool>? CanExecute { get; init; }

    /// <summary>
    /// The shared function executed when the hotkey is triggered on a selected result.
    /// <para/>
    /// If the function returns true, PowerLauncher's window will be hidden.
    /// </summary>
    public Func<Result, ActionContext, bool>? OnHotkeyTriggered { get; init; }

    /// <summary>
    /// The asynchronous shared function executed when the hotkey is triggered on a selected result.
    /// <para/>
    /// If the function returns true, PowerLauncher's window will be hidden.
    /// </summary>
    public Func<Result, ActionContext, ValueTask<bool>>? OnHotkeyTriggeredAsync { get; init; }

    public bool HasHandler => OnHotkeyTriggered is not null || OnHotkeyTriggeredAsync is not null;

    public ValueTask<bool> ExecuteAsync(Result result, ActionContext context)
    {
        if (OnHotkeyTriggeredAsync is not null)
            return OnHotkeyTriggeredAsync(result, context);

        return ValueTask.FromResult(OnHotkeyTriggered?.Invoke(result, context) ?? false);
    }
}

/// <summary>
/// Represents the information of a hotkey.
/// </summary>
public abstract partial class HotkeyInfo : ObservableObject
{
    /// <summary>
    /// The scope of this hotkey.
    /// </summary>
    public abstract HotkeyScope Scope { get; }

    /// <summary>
    /// A unique ID that identifies this hotkey.
    /// </summary>
    /// <remarks>
    /// Must not collide with any other hotkey's ID, so it is suggested
    /// to include a unique string like the plugin ID.
    /// </remarks>
    public required string Id { get; init; }

    /// <summary>
    /// A user-friendly name of the hotkey.
    /// </summary>
    [ObservableProperty]
    public required partial string Name { get; set; }

    /// <summary>
    /// An optional user-friendly description of the hotkey.
    /// </summary>
    [ObservableProperty]
    public partial string? Description { get; set; }

    /// <summary>
    /// The default hotkey.
    /// </summary>
    public required Hotkey DefaultHotkey { get; init; }

    /// <summary>
    /// Whether the user can disable the hotkey.
    /// </summary>
    public bool CanBeDisabled { get; internal init; } = true;

    /// <summary>
    /// The hotkey that is currently assigned. This can be changed by the user.
    /// </summary>
    /// <remarks>If the hotkey is disabled, the value of this will be <see langword="default"/>.</remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEnabled))]
    public partial Hotkey Hotkey { get; internal set; }

    /// <summary>
    /// Whether a valid hotkey is currently assigned.
    /// </summary>
    public bool IsEnabled => Hotkey.IsValid;

    public override string ToString()
    {
        return Id + (Hotkey == default ? string.Empty : $" ({Hotkey})");
    }
}
