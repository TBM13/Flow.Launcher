using System.Windows.Media;
using Flow.Launcher.Core.Plugin;
using Flow.Launcher.Core.UserSettings;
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
        bool targetGlobal = false,
        List<string>? otherKeywords = null,
        bool otherGlobal = false)
    {
        PluginMetadata target = TestFactory.CreateMetadata(
            id: "target",
            name: "Target Plugin",
            actionKeywords: targetKeywords ?? ["t1"],
            globalQueryEnabled: targetGlobal);
        PluginMetadata other = TestFactory.CreateMetadata(
            id: "other",
            name: "Other Plugin",
            actionKeywords: otherKeywords ?? ["svc"],
            globalQueryEnabled: otherGlobal);

        PluginsSettings settings = new();
        PluginManager manager = new(NullLoggerFactory.Instance, [target, other]);
        manager.LoadPlugins(settings);
        return (manager, target, other, settings);
    }

    [Fact]
    public void InitializesGlobalAndSpecificKeywords()
    {
        var (manager, target, _, _) = SetupPlugins(["cfg", "set"], targetGlobal: true);
        ActionKeywordsViewModel vm = new(target, TestIcon, manager, ["cfg"], defaultGlobalQueryEnabled: true);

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
        var (manager, target, _, _) = SetupPlugins(["t1"], otherKeywords: ["svc"]);
        ActionKeywordsViewModel vm = new(target, TestIcon, manager, ["t1"], defaultGlobalQueryEnabled: false);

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
        var (manager, target, _, _) = SetupPlugins(["t1"], otherKeywords: ["svc"]);
        ActionKeywordsViewModel vm = new(target, TestIcon, manager, ["t1"], defaultGlobalQueryEnabled: false);

        vm.NewKeywordText = "  foo   bar  foo ";
        Assert.True(vm.AddKeywordCommand.CanExecute(null));
        vm.AddKeywordCommand.Execute(null);

        Assert.False(vm.IsGlobal);
        Assert.Equal(["t1", "foo", "bar"], vm.Keywords);
        Assert.Equal(string.Empty, vm.NewKeywordText);
        Assert.False(vm.HasValidationMessage);
    }

    [Fact]
    public void AsteriskIsAllowedAsRegularActionKeyword()
    {
        var (manager, target, _, settings) = SetupPlugins(["t1"], otherKeywords: ["svc"]);
        ActionKeywordsViewModel vm = new(target, TestIcon, manager, ["t1"], defaultGlobalQueryEnabled: false);

        vm.NewKeywordText = "*";

        Assert.False(vm.HasValidationMessage);
        Assert.True(vm.AddKeywordCommand.CanExecute(null));
        vm.AddKeywordCommand.Execute(null);

        Assert.False(vm.IsGlobal);
        Assert.Equal(["t1", "*"], vm.Keywords);
        Assert.True(vm.CanSave);
        Assert.True(vm.TrySave());
        Assert.False(target.GlobalQueryEnabled);
        Assert.Equal(["t1", "*"], target.ActionKeywords);
        Assert.Equal(["t1", "*"], settings.GetPluginSettings(target.ID)!.ActionKeywords);
        Assert.Same(target, manager.GetPluginForActionKeyword("*"));
    }

    [Fact]
    public void DisablingGlobalWithNoKeywordsShowsValidationAndBlocksSave()
    {
        var (manager, target, _, _) = SetupPlugins([], targetGlobal: true, otherKeywords: ["svc"]);
        ActionKeywordsViewModel vm = new(target, TestIcon, manager, [], defaultGlobalQueryEnabled: true);

        vm.IsGlobal = false;

        Assert.True(vm.HasValidationMessage);
        Assert.False(vm.CanSave);
        Assert.False(vm.TrySave());

        // Typing a valid keyword enables saving without needing to click Add first.
        vm.NewKeywordText = "go";
        Assert.False(vm.HasValidationMessage);
        Assert.True(vm.CanSave);
        Assert.True(vm.TrySave());
        Assert.False(target.GlobalQueryEnabled);
        Assert.Equal(["go"], target.ActionKeywords);
    }

    [Fact]
    public void AllowsRemovingAndReAddingSamePluginKeyword()
    {
        var (manager, target, _, _) = SetupPlugins(["t1"], otherKeywords: ["svc"]);
        ActionKeywordsViewModel vm = new(target, TestIcon, manager, ["t1"], defaultGlobalQueryEnabled: false);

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
    public void ResetRestoresDefaultActionKeywordsAndGlobalFlagAndSavePersists()
    {
        var (manager, target, _, settings) = SetupPlugins(["custom"], targetGlobal: false, otherKeywords: ["svc"]);
        ActionKeywordsViewModel vm = new(target, TestIcon, manager, ["def"], defaultGlobalQueryEnabled: true);

        Assert.True(vm.HasDefaults);
        Assert.True(vm.ResetCommand.CanExecute(null));
        vm.ResetCommand.Execute(null);

        Assert.True(vm.IsGlobal);
        Assert.Equal(["def"], vm.Keywords);
        Assert.False(vm.ResetCommand.CanExecute(null));

        Assert.True(vm.TrySave());
        Assert.True(target.GlobalQueryEnabled);
        Assert.True(settings.GetPluginSettings(target.ID)!.GlobalQueryEnabled);
        Assert.Equal(["def"], target.ActionKeywords);
        Assert.Equal(["def"], settings.GetPluginSettings(target.ID)!.ActionKeywords);
        Assert.Same(target, manager.GetPluginForActionKeyword("def"));
        Assert.Null(manager.GetPluginForActionKeyword("custom"));
    }

    [Fact]
    public void SaveWithNoChangesSucceedsCleanly()
    {
        var (manager, target, _, _) = SetupPlugins(["t1"], otherKeywords: ["svc"]);
        ActionKeywordsViewModel vm = new(target, TestIcon, manager, ["t1"], defaultGlobalQueryEnabled: false);

        Assert.True(vm.CanSave);
        Assert.True(vm.TrySave());
        Assert.Equal(["t1"], target.ActionKeywords);
    }

    [Fact]
    public void DuplicateKeywordShowsValidationAndBlocksAdd()
    {
        var (manager, target, _, _) = SetupPlugins(["t1"], otherKeywords: ["svc"]);
        ActionKeywordsViewModel vm = new(target, TestIcon, manager, ["t1"], defaultGlobalQueryEnabled: false);

        vm.NewKeywordText = "t1";

        Assert.True(vm.HasValidationMessage);
        Assert.False(vm.AddKeywordCommand.CanExecute(null));
        Assert.False(vm.CanSave);
    }
}
