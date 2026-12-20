using System.Runtime.CompilerServices;
using Flow.Launcher.Core.Plugin;
using Flow.Launcher.Core.Storage;
using Flow.Launcher.Core.Text;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Logging;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.PluginSDK.Plugins.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;

namespace Flow.Launcher.Tests.TestUtilities;

internal static class TestFactory
{
    public static Query CreateQuery(
        string search,
        string actionKeyword = "",
        bool isHomeQuery = false,
        bool isReQuery = false)
    {
        string originalQuery = string.IsNullOrEmpty(actionKeyword)
            ? search
            : string.IsNullOrEmpty(search) ? actionKeyword : $"{actionKeyword} {search}";

        return new Query
        {
            OriginalQuery = originalQuery,
            Search = search,
            ActionKeyword = actionKeyword,
            IsHomeQuery = isHomeQuery,
            IsReQuery = isReQuery
        };
    }

    public static Query CreateHomeQuery(bool isReQuery = false) => new()
    {
        OriginalQuery = string.Empty,
        Search = string.Empty,
        ActionKeyword = string.Empty,
        IsHomeQuery = true,
        IsReQuery = isReQuery
    };

    public static PluginMetadata CreateMetadata(
        string id = "test-plugin",
        string name = "Test Plugin",
        IPlugin? plugin = null,
        List<string>? actionKeywords = null,
        bool disabled = false,
        bool homeDisabled = false,
        int priority = 0,
        string icoPath = "test.png") => new()
    {
        ID = id,
        Name = name,
        Author = "Test",
        Version = "1.0.0",
        Description = "Test plugin",
        ActionKeywords = actionKeywords ?? ["*"],
        IcoPath = icoPath,
        Plugin = plugin ?? new StubPlugin(),
        Disabled = disabled,
        HomeDisabled = homeDisabled,
        Priority = priority
    };

    public static PluginInitContext CreateInitContext(
        PluginMetadata? metadata = null,
        ILauncherAPI? launcher = null,
        INotificationAPI? notifications = null,
        IClipboardAPI? clipboard = null,
        IStorageAPI? storage = null,
        IHotkeyAPI? hotkeys = null,
        IPluginAPI? plugins = null,
        IImageLoader? imageLoader = null,
        IStringMatcher? stringMatcher = null) => new()
    {
        CurrentPluginMetadata = metadata ?? CreateMetadata(),
        Logger = new Logger(NullLogger.Instance),
        Launcher = launcher ?? new FakeLauncherAPI(),
        Notifications = notifications ?? new FakeNotificationAPI(),
        Clipboard = clipboard ?? new FakeClipboardAPI(),
        Storage = storage ?? new FakeStorageAPI(),
        Hotkeys = hotkeys ?? new FakeHotkeyAPI(),
        Plugins = plugins ?? new FakePluginAPI(),
        ImageLoader = imageLoader ?? new FakeImageLoader(),
        StringMatcher = stringMatcher ?? new StringMatcher(SearchPrecision.Regular)
    };

    public static PluginContextServices CreateContextServices(
        ILauncherAPI? launcher = null,
        INotificationAPI? notifications = null,
        IClipboardAPI? clipboard = null,
        IStorageAPI? storage = null,
        IHotkeyAPI? hotkeys = null,
        IPluginAPI? plugins = null,
        IImageLoader? imageLoader = null,
        IStringMatcher? stringMatcher = null) => new(
            launcher ?? new FakeLauncherAPI(),
            notifications ?? new FakeNotificationAPI(),
            clipboard ?? new FakeClipboardAPI(),
            storage ?? new FakeStorageAPI(),
            hotkeys ?? new FakeHotkeyAPI(),
            plugins ?? new FakePluginAPI(),
            imageLoader ?? new FakeImageLoader(),
            stringMatcher ?? new StringMatcher(SearchPrecision.Regular));

    public sealed class StubPlugin : IPlugin
    {
        public Func<Query, CancellationToken, IAsyncEnumerable<Result>>? OnQuery { get; init; }
        public Func<PluginInitContext, ValueTask>? OnInit { get; init; }

        public ValueTask InitAsync(PluginInitContext context)
            => OnInit?.Invoke(context) ?? ValueTask.CompletedTask;

        public async IAsyncEnumerable<Result> QueryAsync(
            Query query,
            [EnumeratorCancellation] CancellationToken token)
        {
            if (OnQuery is null)
                yield break;

            await foreach (Result result in OnQuery(query, token).WithCancellation(token))
                yield return result;
        }
    }

    public sealed class InMemoryStorage<T>(T? initialData = null) : IStorage<T> where T : class, new()
    {
        public T Data { get; } = initialData ?? new T();
        public int SaveCount { get; private set; }

        public T TryLoad() => Data;
        public ValueTask<T> TryLoadAsync() => ValueTask.FromResult(Data);

        public bool TrySave()
        {
            SaveCount++;
            return true;
        }
    }
}
