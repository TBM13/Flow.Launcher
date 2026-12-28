## .NET Build & Test
- Solution file: `PowerLauncher.slnx` (x64 only, `net11.0-windows` / `net11.0-windows10.0.19041.0`, nullable + implicit usings enabled, NuGet lock files enabled via `RestorePackagesWithLockFile=true`).
- Build & run tests:
  - Debug: `dotnet test PowerLauncher.slnx`
  - Release: `dotnet test PowerLauncher.slnx -c Release`
- All build outputs go to `Output/Debug/` or `Output/Release/` (`Output/*/Helper/` for `PowerLauncher.AdminHelper`).

## Project Architecture
This is a modernized, Windows-only WPF launcher and power-user utility targeting `.NET 11` / `C# 14`. All plugins are statically compiled into the solution (no runtime third-party plugin assembly loading).

### Projects & Layering
- **`PowerLauncher`** (`WinExe`, `UseWPF=true`) — WPF application shell, DI composition (`App/App.xaml.cs`), views/controls/dialogs (`Windows/`, `Controls/`, `Dialogs/`, `Settings/`), ViewModels (`ViewModel/`), WPF helpers (`Helper/`), and WPF-bound host services (`Services/LauncherService.cs`, `Services/ClipboardService.cs`).
- **`PowerLauncher.Core`** — Non-UI core engine (no `<UseWPF>true</UseWPF>`):
  - `Plugin/` — `PluginManager` (lifecycle, keyword routing, streaming queries, magic queries), `PluginContextServices`.
  - `Text/` — `StringMatcher` (fuzzy matching with thread-local query cache and folded subsequence pre-filter), `GlyphUtils`.
  - `Hotkeys/` — `HotkeyManager`, `DefaultHotkeys`, `HotkeyAPIService`, `IGlobalHotkeyService` (backed by `AdminHelperClient`).
  - `Image/` — `ImageLoader` (two-tier small/full `ImageCache`, shell icons/thumbnails, in-flight deduplication).
  - `Storage/` — `IStorage<T>`, `Storage<T>`, `JsonStorage<T>`, `BinaryStorage<T>` (MemoryPack), `PluginStorageService`.
  - `Settings/` & `UserSettings/` — `ISettingsAPI`, `Settings`, `SettingsFactory`, `UserSelectedRecord`, `PluginsSettings`, `DataLocation`.
  - `QueryBuilder.cs`, `Notification.cs`, `Constant.cs`.
  - Links `PowerLauncher.AdminHelper/IPC/**/*.cs` for named-pipe IPC with the elevated helper.
- **`PowerLauncher.PluginSDK`** — Public plugin contracts, models (`Query`, `Result`, `ActionContext`), `Hotkeys/` (`Hotkey`, `HotkeyInfo`), `Logging/` (`Logger`, `Logger<T>` with zero-alloc interpolated string handlers), `UI/` (shared WPF controls/converters), and grouped host APIs in `API/`.
- **`PowerLauncher.Interop`** (`AllowUnsafeBlocks=true`, `CsWin32`) — Stateless Windows P/Invoke and COM wrappers (`WindowHelper`, `ProcessHelper`, `FileHelper`, `ShortcutHelper`, `ServiceHelper`, `ShellContextMenu`, `ShellImageHelper`, `MonitorHelper`, `Input/`, etc.). Native imports are declared in `NativeMethods.txt`, and `NativeMethods.json` enables AOT-compatible COM source generators (`useComSourceGenerators: true`) with `preserveSigMethods: ["*"]` (COM methods return `HRESULT` instead of auto-throwing).
- **`PowerLauncher.AdminHelper`** (`PublishAot=true`) — Elevated NativeAOT helper process for global low-level keyboard hook / hotkey registration and scheduled-task autostart management. Must stay AOT-compatible.
- **`Plugins/*`** — 14 built-in plugins registered statically in `PluginManager.DefaultPlugins`:
  `Calculator`, `ClipboardHistory`, `ColorPicker`, `Explorer`, `MagicQuery`, `PluginIndicator`, `ProcessKiller`, `Program`, `Sys`, `WindowsDevices`, `WindowsRegistry`, `WindowsServices`, `WindowsSettings`, `WindowsTasks`.
- **`PowerLauncher.Tests`** — xUnit v3 (`xunit.v3.mtp-v2`) test suite.

### Architectural Boundaries
- Keep WPF `Application.Current`, `Window`, `Clipboard`, XAML views, and ViewModels in `PowerLauncher` (not `PowerLauncher.Core`).
- Keep `PowerLauncher.Interop` focused on stateless OS/Win32/COM helpers — no DI, settings, or toast notification policy.
- Do not introduce static global service locators. Use constructor injection via `Microsoft.Extensions.DependencyInjection` / `IHost` in `App.xaml.cs`.

## PluginSDK & Plugin Conventions
- All plugins are built-in and compiled together in this monorepo (no external/third-party plugins). **Do not preserve PluginSDK API backwards compatibility** — prefer renaming, extending, or replacing existing properties, methods, and interfaces directly and updating all built-in call sites in the same change rather than adding parallel/duplicate APIs.
- Plugins implement `IPlugin` (and optionally `IContextMenu`, `ISettingProvider`, `IHotkeysProvider`, `IMagicQueryProvider`) and expose a static `PluginMetadataDefinition.Metadata`.
- Queries stream via `IAsyncEnumerable<Result> QueryAsync(Query query, CancellationToken token)`.
- `PluginInitContext` provides grouped host APIs directly on the context:
  - `Launcher` (`ILauncherAPI`) — launcher window visibility, `ChangeQuery`, `ReQuery`, `OpenSettings`, `SaveAllSettings`, `RestartApp`.
  - `Notifications` (`INotificationAPI`) — `Show`, `ShowWithButton`, `ShowError`, `ShowErrorWithButton`.
  - `Clipboard` (`IClipboardAPI`) — `Copy`.
  - `Storage` (`IStorageAPI`) — `LoadSettings<T>`, `SaveSettings<T>`, `LoadCacheAsync<T>`, `SaveCache<T>`.
  - `Hotkeys` (`IHotkeyAPI`) — dynamic `Register`, `Unregister`.
  - `Plugins` (`IPluginAPI`) — `GetAllInitializedPlugins`.
  - `ImageLoader` (`IImageLoader`), `StringMatcher` (`IStringMatcher`), `Logger` (`Logger`), `CurrentPluginMetadata`.
- Avoid static mutable `Context`/`Settings` fields on plugin classes; pass dependencies explicitly so plugins remain unit-testable.

## Coding & Performance Conventions
- Target modern C# 14 / .NET 11 idioms: primary constructors, collection expressions (`[...]`), `field` keyword, `Lock`, `FrozenDictionary`, `ReadOnlySpan<char>`, `ArrayPool<T>`.
- Use `CommunityToolkit.Mvvm` source generators (`[ObservableProperty]` on `partial` properties, `[RelayCommand]`).
  - Note: `ResultViewModel.Equals` uses value equality on `Result` so `Results.IndexOf` can preserve selection across requeries; properties holding the active selection (`ResultsViewModel.SelectedItem`, `MainViewModel.PreviewSelectedItem`) must compare with `ReferenceEquals` to avoid sticking on stale instances.
- Use `Logger<T>` with interpolated strings (`_logger.LogError(ex, $"...")`) — handlers avoid formatting when the log level is disabled.
- Freeze brushes in theme resource dictionaries (`Resources/Dark.xaml`, `Resources/Light.xaml`) with `po:Freeze="True"`.
- Preserve on-disk compatibility for settings/cache paths (`DataLocation.PluginSettingsDirectory/<AssemblyName>/<TypeName>.json`, `DataLocation.PluginCacheDirectory/<PluginID>/<CacheName>.cache`) and JSON enum string serialization (`JsonStringEnumConverter<T>`).

## Testing Conventions
- Tests use **xUnit v3** with analyzer `xUnit1051` enabled: pass `TestContext.Current.CancellationToken` to methods accepting a `CancellationToken` (including `.ToListAsync(ct)` from .NET 11's built-in `System.Linq.AsyncEnumerable`).
- Reuse shared test utilities in `PowerLauncher.Tests/TestUtilities/`:
  - `FakePluginAPIs.cs` (`FakeLauncherAPI`, `FakeNotificationAPI`, `FakeClipboardAPI`, `FakeStorageAPI`, `FakeHotkeyAPI`, `FakePluginAPI`), `FakeImageLoader`, `FakeSettingsAPI`.
  - `TestFactory` (`CreateQuery`, `CreateMetadata`, `CreateInitContext`, `CreateContextServices`, `StubPlugin`, `InMemoryStorage<T>`).
  - `TempDirectory` for isolated filesystem tests and `StaThreadHelper` for WPF STA tests.
- `ActionContext.ResultPosition` is `required`; construct as `new ActionContext { ResultPosition = default }`.
- **Keep tests headless and deterministic**: Never add tests that show visible windows, popups, context menus, tooltips, overlays, or dropdowns on screen (`Window.Show`/`ShowDialog`, `ContextMenu.IsOpen = true`, `ComboBox.IsDropDownOpen = true`, `ToolTip.IsOpen = true`), install live OS input hooks (`WH_MOUSE_LL`/`WH_KEYBOARD_LL`), register process-wide WPF class handlers, or assert against live desktop state (foreground window, OS keyboard focus, cursor position, or sampled screen pixels). Test UI/helper logic headlessly in memory (pure layout math, ViewModels, item population, attached properties).
- **Avoid trivial and brittle tests**: Do not write tests that merely mirror static metadata/default constants (default action keywords, default hotkey bindings, empty default collections), trivial null-argument guards or pass-through wrappers, or hardcoded UI row counts and label copy. Focus tests on real behavior, invariants, edge cases, and regressions.
- Verify with Debug (`dotnet test PowerLauncher.slnx`) and zero warnings by default. Only also run Release (`-c Release`) when changing `AdminHelper`, `#if DEBUG` paths, or substantial/timing-sensitive refactors.
