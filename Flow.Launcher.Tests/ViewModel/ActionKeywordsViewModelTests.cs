using System.Windows.Media;
using Flow.Launcher.Core.Plugin;
using Flow.Launcher.Core.UserSettings;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.Tests.TestUtilities;
using Flow.Launcher.ViewModel;
using Microsoft.Extensions.Logging.Abstractions;

namespace Flow.Launcher.Tests.ViewModel;

public class ActionKeywordsViewModelTests
{
    private static readonly ImageSource TestIcon = new DrawingImage();

    private static (PluginManager Manager, PluginMetadata Target, PluginMetadata Other, PluginsSettings Settings) SetupPlugins(
        List<string>? targetKeywords = null,
        List<string>? otherKeywords = null)
    {
        PluginMetadata target = TestFactory.CreateMetadata(
            id: "target",
            name: "Target Plugin",
            actionKeywords: targetKeywords ?? ["t1"]);
        PluginMetadata other = TestFactory.CreateMetadata(
            id: "other",
            name: "Other Plugin",
            actionKeywords: otherKeywords ?? ["svc"]);

        PluginsSettings settings = new();
        PluginManager manager = new(NullLoggerFactory.Instance, [target, other]);
        manager.LoadPlugins(settings);
        return (manager, target, other, settings);
    }

    [Fact]
    public void InitializesGlobalAndSpecificKeywords()
    {
        var (manager, target, _, _) = SetupPlugins(["*", "cfg", "set"]);
        ActionKeywordsViewModel vm = new(target, TestIcon, manager, ["*", "cfg"]);

        Assert.True(vm.IsGlobal);
        Assert.Equal(["cfg", "set"], vm.Keywords);
        Assert.True(vm.HasKeywords);
        Assert.False(vm.HasNoKeywords);
        Assert.True(vm.CanSave);
        Assert.False(vm.HasValidationMessage);
    }

    [Fact]
    public void DetectsConflictWithOtherPluginAndNamesIt()
    {
        var (manager, target, _, _) = SetupPlugins(["t1"], ["svc"]);
        ActionKeywordsViewModel vm = new(target, TestIcon, manager, ["t1"]);

        vm.NewKeywordText = "svc";

        Assert.True(vm.HasValidationMessage);
        Assert.Contains("Other Plugin", vm.ValidationMessage);
        Assert.False(vm.AddKeywordCommand.CanExecute(null));
        Assert.False(vm.CanSave);
        Assert.False(vm.TrySave());
    }

    [Fact]
    public void AddKeywordSupportsMultipleTokens()
    {
        var (manager, target, _, _) = SetupPlugins(["t1"], ["svc"]);
        ActionKeywordsViewModel vm = new(target, TestIcon, manager, ["t1"]);

        vm.NewKeywordText = "  foo   bar  foo ";
        Assert.True(vm.AddKeywordCommand.CanExecute(null));
        vm.AddKeywordCommand.Execute(null);

        Assert.False(vm.IsGlobal);
        Assert.Equal(["t1", "foo", "bar"], vm.Keywords);
        Assert.Equal(string.Empty, vm.NewKeywordText);
        Assert.False(vm.HasValidationMessage);
    }

    [Fact]
    public void WildcardInputIsRejectedAsReserved()
    {
        var (manager, target, _, _) = SetupPlugins(["t1"], ["svc"]);
        ActionKeywordsViewModel vm = new(target, TestIcon, manager, ["t1"]);

        vm.NewKeywordText = "*";

        Assert.True(vm.HasValidationMessage);
        Assert.Contains("reserved", vm.ValidationMessage, StringComparison.OrdinalIgnoreCase);
        Assert.False(vm.AddKeywordCommand.CanExecute(null));
        Assert.False(vm.CanSave);
        Assert.False(vm.TrySave());
        Assert.False(vm.IsGlobal);

        vm.NewKeywordText = "foo *";
        Assert.True(vm.HasValidationMessage);
        Assert.False(vm.AddKeywordCommand.CanExecute(null));
        Assert.False(vm.TrySave());
    }

    [Fact]
    public void DisablingGlobalWithNoKeywordsShowsValidationAndBlocksSave()
    {
        var (manager, target, _, _) = SetupPlugins(["*"], ["svc"]);
        ActionKeywordsViewModel vm = new(target, TestIcon, manager, ["*"]);

        vm.IsGlobal = false;

        Assert.True(vm.HasValidationMessage);
        Assert.False(vm.CanSave);
        Assert.False(vm.TrySave());

        // Typing a valid keyword enables saving without needing to click Add first.
        vm.NewKeywordText = "go";
        Assert.False(vm.HasValidationMessage);
        Assert.True(vm.CanSave);
        Assert.True(vm.TrySave());
        Assert.Equal(["go"], target.ActionKeywords);
    }

    [Fact]
    public void AllowsRemovingAndReAddingSamePluginKeyword()
    {
        var (manager, target, _, _) = SetupPlugins(["t1"], ["svc"]);
        ActionKeywordsViewModel vm = new(target, TestIcon, manager, ["t1"]);

        vm.RemoveKeywordCommand.Execute("t1");
        Assert.Empty(vm.Keywords);
        Assert.False(vm.CanSave);

        vm.NewKeywordText = "t1";
        Assert.False(vm.HasValidationMessage);
        Assert.True(vm.AddKeywordCommand.CanExecute(null));
        vm.AddKeywordCommand.Execute(null);

        Assert.Equal(["t1"], vm.Keywords);
        Assert.True(vm.TrySave());
        Assert.Equal(["t1"], target.ActionKeywords);
    }

    [Fact]
    public void ResetRestoresDefaultActionKeywordsAndSavePersists()
    {
        var (manager, target, _, settings) = SetupPlugins(["custom"], ["svc"]);
        ActionKeywordsViewModel vm = new(target, TestIcon, manager, ["*", "def"]);

        Assert.True(vm.ResetCommand.CanExecute(null));
        vm.ResetCommand.Execute(null);

        Assert.True(vm.IsGlobal);
        Assert.Equal(["def"], vm.Keywords);
        Assert.False(vm.ResetCommand.CanExecute(null));

        Assert.True(vm.TrySave());
        Assert.Equal([Query.GlobalPluginWildcard, "def"], target.ActionKeywords);
        Assert.Equal([Query.GlobalPluginWildcard, "def"], settings.GetPluginSettings(target.ID)!.ActionKeywords);
        Assert.Same(target, manager.GetPluginForActionKeyword("def"));
        Assert.Null(manager.GetPluginForActionKeyword("custom"));
        Assert.Null(manager.GetPluginForActionKeyword(Query.GlobalPluginWildcard));
    }

    [Fact]
    public void SaveWithNoChangesSucceedsCleanly()
    {
        var (manager, target, _, _) = SetupPlugins(["t1"], ["svc"]);
        ActionKeywordsViewModel vm = new(target, TestIcon, manager, ["t1"]);

        Assert.True(vm.CanSave);
        Assert.True(vm.TrySave());
        Assert.Equal(["t1"], target.ActionKeywords);
    }

    [Fact]
    public void DuplicateKeywordShowsValidationAndBlocksAdd()
    {
        var (manager, target, _, _) = SetupPlugins(["t1"], ["svc"]);
        ActionKeywordsViewModel vm = new(target, TestIcon, manager, ["t1"]);

        vm.NewKeywordText = "t1";

        Assert.True(vm.HasValidationMessage);
        Assert.False(vm.AddKeywordCommand.CanExecute(null));
        Assert.False(vm.CanSave);
    }
}
