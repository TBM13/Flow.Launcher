using System.Windows;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.Tests.TestUtilities;
using Flow.Launcher.ViewModel;

namespace Flow.Launcher.Tests.ViewModel;

public class ResultsViewModelTests
{
    private readonly FakeImageLoader _imageLoader = new();

    private ResultViewModel MakeItem(string title) =>
        new(_imageLoader, new Result { Title = title });

    [Fact]
    public void Navigation_WrapsAroundAndHandlesEmptyList()
    {
        FakeSettingsAPI settings = new() { MaxResultsToShow = 2 };
        using ResultsViewModel vm = new(settings);

        // Empty list selects -1
        vm.SelectNextResult();
        Assert.Equal(-1, vm.SelectedIndex);

        vm.UpdateResults([MakeItem("A"), MakeItem("B"), MakeItem("C")]);
        Assert.Equal(0, vm.SelectedIndex);
        Assert.Equal(Visibility.Visible, vm.Visibility);

        vm.SelectPrevResult();
        Assert.Equal(2, vm.SelectedIndex);

        vm.SelectNextResult();
        Assert.Equal(0, vm.SelectedIndex);

        vm.SelectNextPage();
        Assert.Equal(2, vm.SelectedIndex);

        vm.SelectPrevPage();
        Assert.Equal(0, vm.SelectedIndex);

        vm.SelectLastResult();
        Assert.Equal(2, vm.SelectedIndex);

        vm.SelectFirstResult();
        Assert.Equal(0, vm.SelectedIndex);
    }

    [Fact]
    public void UpdateResults_PreservesSelectionWhenReselectFalse_AndClearsOnEmpty()
    {
        FakeSettingsAPI settings = new();
        using ResultsViewModel vm = new(settings);

        ResultViewModel a = MakeItem("A");
        ResultViewModel b = MakeItem("B");
        ResultViewModel c = MakeItem("C");

        vm.UpdateResults([a, b, c], reselect: true);
        vm.SelectedIndex = 1;
        vm.SelectedItem = b;

        bool sawIsUpdating = false;
        vm.Results.CollectionChanged += (_, _) =>
        {
            if (vm.IsUpdating)
                sawIsUpdating = true;
        };

        vm.UpdateResults([c, b, a], reselect: false);
        Assert.True(sawIsUpdating);
        Assert.False(vm.IsUpdating);
        Assert.Equal(1, vm.SelectedIndex);
        Assert.Same(b, vm.SelectedItem);

        // Empty list clears and collapses
        vm.UpdateResults([]);
        Assert.Empty(vm.Results);
        Assert.Equal(-1, vm.SelectedIndex);
        Assert.Null(vm.SelectedItem);
        Assert.Equal(Visibility.Collapsed, vm.Visibility);
    }

    [Fact]
    public void MaxHeight_ReactsToSettingsChanges_AndUnsubscribesOnDispose()
    {
        FakeSettingsAPI settings = new() { MaxResultsToShow = 5 };
        ResultsViewModel vm = new(settings);

        int maxHeightNotifications = 0;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ResultsViewModel.MaxHeight))
                maxHeightNotifications++;
        };

        double initial = vm.MaxHeight;
        settings.MaxResultsToShow = 8;
        Assert.Equal(1, maxHeightNotifications);
        Assert.True(vm.MaxHeight > initial);

        vm.Dispose();
        settings.MaxResultsToShow = 10;
        Assert.Equal(1, maxHeightNotifications);
    }

    [Fact]
    public void UpdateResults_ValueEqualNewInstance_UpdatesSelectedItemReferenceAndNotifies()
    {
        FakeSettingsAPI settings = new();
        using ResultsViewModel vm = new(settings);

        Result sharedResult = new() { Title = "Settings" };
        ResultViewModel first = new(_imageLoader, sharedResult);
        ResultViewModel second = new(_imageLoader, sharedResult);

        vm.UpdateResults([first]);
        Assert.Same(first, vm.SelectedItem);

        int selectedItemNotifications = 0;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ResultsViewModel.SelectedItem))
                selectedItemNotifications++;
        };

        vm.UpdateResults([second], reselect: false);
        Assert.Same(second, vm.SelectedItem);
        Assert.Equal(1, selectedItemNotifications);
    }
}
