using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using Flow.Launcher.Plugin.ClipboardHistory.Core;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Collections;

namespace Flow.Launcher.Plugin.ClipboardHistory.UI;

public sealed partial class ClipboardPopupViewModel : ObservableObject
{
    public const int PageSize = 6;

    private readonly ClipboardHistoryStore _store;
    private readonly Func<IStringMatcher?> _getStringMatcher;
    private readonly Action<ClipboardEntry, bool, nint> _onSelectEntry;
    private readonly Func<IImageLoader?>? _getImageLoader;

    public BulkObservableCollection<ClipboardPopupItemViewModel> Items { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int SelectedIndex { get; set; } = -1;

    public ClipboardPopupItemViewModel? SelectedItem
    {
        get => field;
        set
        {
            if (ReferenceEquals(field, value))
                return;

            field = value;
            OnPropertyChanged();
        }
    }

    [ObservableProperty]
    public partial bool HasItems { get; set; }

    [ObservableProperty]
    public partial bool HasAnyHistory { get; set; }

    [ObservableProperty]
    public partial bool HasClearableHistory { get; set; }

    public bool IsPopupVisible { get; set; }

    [ObservableProperty]
    public partial string EmptyStateTitle { get; set; } = "Clipboard history is empty";

    [ObservableProperty]
    public partial string EmptyStateSubtitle { get; set; } = "Copy text, images, or files and they will appear here.";

    [ObservableProperty]
    public partial string CountBadgeText { get; set; } = "0";

    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    public nint TargetForegroundHwnd { get; set; }

    public ClipboardPopupViewModel(
        ClipboardHistoryStore store,
        Func<IStringMatcher?> getStringMatcher,
        Action<ClipboardEntry, bool, nint> onSelectEntry,
        Func<IImageLoader?>? getImageLoader = null)
    {
        _store = store;
        _getStringMatcher = getStringMatcher;
        _onSelectEntry = onSelectEntry;
        _getImageLoader = getImageLoader;
        _store.HistoryChanged += OnStoreHistoryChanged;
    }

    partial void OnSearchTextChanged(string value)
    {
        RefreshItems(preserveSelectionId: null);
    }

    public void ResetAndRefresh(nint targetForegroundHwnd)
    {
        TargetForegroundHwnd = targetForegroundHwnd;
        if (!string.IsNullOrEmpty(SearchText))
            SearchText = string.Empty; // triggers RefreshItems
        else
            RefreshItems(preserveSelectionId: null);
    }

    public void RefreshItems(Guid? preserveSelectionId = null)
    {
        Guid? targetId = preserveSelectionId ?? SelectedItem?.Id;
        int totalCount = _store.Count;
        int pinnedCount = _store.PinnedCount;
        HasAnyHistory = totalCount > 0;
        HasClearableHistory = totalCount > pinnedCount;
        CountBadgeText = totalCount.ToString();

        IReadOnlyList<(ClipboardEntry Entry, int Score)> results = _store.Search(SearchText, _getStringMatcher());
        DateTimeOffset now = DateTimeOffset.Now;
        IImageLoader? imageLoader = _getImageLoader?.Invoke();

        ClipboardPopupItemViewModel[] newItems = new ClipboardPopupItemViewModel[results.Count];
        for (int i = 0; i < results.Count; i++)
            newItems[i] = new ClipboardPopupItemViewModel(results[i].Entry, now, imageLoader);

        Items.ReplaceAll(newItems.AsSpan());

        HasItems = Items.Count > 0;

        if (!HasItems)
        {
            SelectedIndex = -1;
            SelectedItem = null;

            if (totalCount == 0)
            {
                EmptyStateTitle = "Clipboard history is empty";
                EmptyStateSubtitle = "Copy text, images, or files and they will appear here.";
            }
            else
            {
                EmptyStateTitle = "No matching entries";
                EmptyStateSubtitle = $"No clipboard items matched \"{SearchText.Trim()}\".";
            }

            return;
        }

        int indexToSelect = 0;
        if (preserveSelectionId.HasValue && targetId.HasValue)
        {
            for (int i = 0; i < Items.Count; i++)
            {
                if (Items[i].Id == targetId.Value)
                {
                    indexToSelect = i;
                    break;
                }
            }
        }

        SelectedIndex = indexToSelect;
        SelectedItem = Items[indexToSelect];
    }

    public void SelectNext() => SelectWrappedIndex(SelectedIndex + 1);
    public void SelectPrevious() => SelectWrappedIndex(SelectedIndex - 1);
    public void SelectNextPage() => SelectWrappedIndex(SelectedIndex + PageSize);
    public void SelectPreviousPage() => SelectWrappedIndex(SelectedIndex - PageSize);
    public void SelectFirst() => SelectWrappedIndex(0);
    public void SelectLast() => SelectWrappedIndex(Items.Count - 1);

    private void SelectWrappedIndex(int index)
    {
        int count = Items.Count;
        if (count == 0)
        {
            SelectedIndex = -1;
            SelectedItem = null;
            return;
        }

        int wrapped = ((index % count) + count) % count;
        SelectedIndex = wrapped;
        SelectedItem = Items[wrapped];
    }

    public bool ActivateSelected(bool copyOnly)
    {
        if (SelectedItem is not { } item)
            return false;

        _onSelectEntry(item.Entry, copyOnly, TargetForegroundHwnd);
        return true;
    }

    public bool ActivateItem(ClipboardPopupItemViewModel item, bool copyOnly)
    {
        _onSelectEntry(item.Entry, copyOnly, TargetForegroundHwnd);
        return true;
    }

    public void TogglePin(ClipboardPopupItemViewModel? item)
    {
        if (item is null)
            return;

        _store.TogglePin(item.Id);
        RefreshItems(preserveSelectionId: item.Id);
    }

    public void DeleteItem(ClipboardPopupItemViewModel? item)
    {
        if (item is null)
            return;

        int previousIndex = Items.IndexOf(item);
        if (!_store.Remove(item.Id))
            return;

        RefreshItems(preserveSelectionId: null);
        if (Items.Count > 0 && previousIndex >= 0)
        {
            int nextIndex = Math.Clamp(previousIndex, 0, Items.Count - 1);
            SelectedIndex = nextIndex;
            SelectedItem = Items[nextIndex];
        }
    }

    public void ClearAll()
    {
        _store.Clear(includePinned: false);
        RefreshItems(preserveSelectionId: null);
    }

    public void ClearDisplayedItems()
    {
        Items.Clear();
        SelectedIndex = -1;
        SelectedItem = null;
        HasItems = false;
    }

    private void OnStoreHistoryChanged()
    {
        if (!IsPopupVisible)
            return;

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            RefreshItems(preserveSelectionId: SelectedItem?.Id);
        }
        else if (!dispatcher.HasShutdownStarted)
        {
            dispatcher.InvokeAsync(() =>
            {
                if (IsPopupVisible)
                    RefreshItems(preserveSelectionId: SelectedItem?.Id);
            });
        }
    }

    public void Detach()
    {
        _store.HistoryChanged -= OnStoreHistoryChanged;
    }
}
