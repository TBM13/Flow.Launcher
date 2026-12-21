using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Flow.Launcher.Interop.Programs;
using Flow.Launcher.Plugin.WindowsRegistry.Settings;
using Flow.Launcher.PluginSDK;
using Flow.Launcher.PluginSDK.API;
using Flow.Launcher.PluginSDK.Plugins;
using Flow.Launcher.PluginSDK.Plugins.Interfaces;
using Microsoft.Win32;

namespace Flow.Launcher.Plugin.WindowsRegistry;

public static class PluginMetadataDefinition
{
    public static readonly PluginMetadata Metadata = new()
    {
        ID = "e5b6f372-7c9a-457b-922c-98a82985d87e",
        ActionKeywords = ["*", "reg"],
        Name = "Windows Registry",
        Description = "Navigate and search the Windows Registry.",
        Author = "TBM13",
        Version = "1.0.0",
        IcoPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "regedit.exe"),

        Plugin = new Main()
    };
}

public sealed class Main : IPlugin, ISettingProvider
{
    private const string DefaultValueName = "(Default)";
    private const string KeyGlyph = "\uF12B";
    private const int MaxBinaryPreviewBytes = 32;

    private static class ValueIcons
    {
        private static readonly ResourceDictionary Dictionary = (ResourceDictionary)Application.LoadComponent(
            new Uri("/Flow.Launcher.Plugin.WindowsRegistry;component/Resources/Icons.xaml", UriKind.Relative));

        public static ImageSource String { get; } = (ImageSource)Dictionary["StringIcon"];
        public static ImageSource DWord { get; } = (ImageSource)Dictionary["DWordIcon"];
        public static ImageSource QWord { get; } = (ImageSource)Dictionary["QWordIcon"];
        public static ImageSource Binary { get; } = (ImageSource)Dictionary["BinaryIcon"];
    }

    private sealed record RegistryHiveInfo(string FullName, string ShortName, RegistryKey Key);

    private static readonly RegistryHiveInfo[] RootHives =
    [
        new("HKEY_CLASSES_ROOT", "HKCR", Registry.ClassesRoot),
        new("HKEY_CURRENT_CONFIG", "HKCC", Registry.CurrentConfig),
        new("HKEY_CURRENT_USER", "HKCU", Registry.CurrentUser),
        new("HKEY_LOCAL_MACHINE", "HKLM", Registry.LocalMachine),
        new("HKEY_USERS", "HKU", Registry.Users),
    ];

    // Ordered for root recursive search: HKCU first for fast user-relevant streaming,
    // excluding HKCR (merged HKLM/HKCU Classes view) and HKCC (HKLM alias).
    private static readonly RegistryKey[] RootRecursiveSearchHives =
    [
        Registry.CurrentUser,
        Registry.LocalMachine,
        Registry.Users,
    ];

    private PluginInitContext _context = null!;
    private IStringMatcher _matcher = null!;
    private Settings.Settings _settings = null!;
    private SettingsViewModel _viewModel = null!;

    public Control CreateSettingPanel()
    {
        return new SettingsControl(_viewModel);
    }

    public ValueTask InitAsync(PluginInitContext context)
    {
        _context = context;
        _matcher = context.StringMatcher;
        _settings = context.Storage.LoadSettings<Settings.Settings>();
        _viewModel = new SettingsViewModel(_settings);

        return ValueTask.CompletedTask;
    }

    public async IAsyncEnumerable<Result> QueryAsync(
        Query query,
        [EnumeratorCancellation] CancellationToken token)
    {
        if (query.IsHomeQuery)
            yield break;

        foreach (Result result in ExecuteQuery(query, token))
            yield return result;
    }

    internal readonly record struct ParsedRegistryQuery(
        bool IsRootBrowse,
        bool IsRootSearch,
        string? HiveName,
        string SubKeyPath,
        string SearchPart,
        bool IsRecursive)
    {
        public static readonly ParsedRegistryQuery Invalid = default;
        public bool IsValid => IsRootBrowse || IsRootSearch || HiveName is not null;
    }

    internal static ParsedRegistryQuery ParseQuery(string rawSearch, bool hasActionKeyword)
    {
        string search = rawSearch.Replace('/', '\\');

        if (string.IsNullOrWhiteSpace(search))
        {
            return hasActionKeyword
                ? new ParsedRegistryQuery(IsRootBrowse: true, IsRootSearch: false, HiveName: null, SubKeyPath: string.Empty, SearchPart: string.Empty, IsRecursive: false)
                : ParsedRegistryQuery.Invalid;
        }

        int firstSeparator = search.IndexOf('\\');
        if (firstSeparator == -1)
        {
            if (!hasActionKeyword)
                return ParsedRegistryQuery.Invalid;

            string trimmedRoot = search.TrimStart();
            bool isRootRecursive = trimmedRoot.StartsWith('>');
            string rootSearchPart = isRootRecursive ? trimmedRoot[1..] : search;
            return new ParsedRegistryQuery(
                IsRootBrowse: false,
                IsRootSearch: true,
                HiveName: null,
                SubKeyPath: string.Empty,
                SearchPart: rootSearchPart,
                IsRecursive: isRootRecursive);
        }

        if (firstSeparator == 0)
        {
            if (!hasActionKeyword)
                return ParsedRegistryQuery.Invalid;

            string afterRoot = search[1..].TrimStart();
            if (afterRoot.StartsWith('>') && !afterRoot.Contains('\\'))
            {
                return new ParsedRegistryQuery(
                    IsRootBrowse: false,
                    IsRootSearch: true,
                    HiveName: null,
                    SubKeyPath: string.Empty,
                    SearchPart: afterRoot[1..],
                    IsRecursive: true);
            }

            return ParsedRegistryQuery.Invalid;
        }

        string hiveName = search[..firstSeparator];
        int lastSeparator = search.LastIndexOf('\\');
        string subKeyPath = lastSeparator > firstSeparator
            ? search.AsSpan(firstSeparator + 1, lastSeparator - firstSeparator - 1).Trim('\\').ToString()
            : string.Empty;

        string searchPart = search[(lastSeparator + 1)..];
        string trimmedSearchPart = searchPart.TrimStart();
        bool isRecursive = trimmedSearchPart.StartsWith('>');
        if (isRecursive)
            searchPart = trimmedSearchPart[1..];

        return new ParsedRegistryQuery(
            IsRootBrowse: false,
            IsRootSearch: false,
            HiveName: hiveName,
            SubKeyPath: subKeyPath,
            SearchPart: searchPart,
            IsRecursive: isRecursive);
    }

    private IEnumerable<Result> ExecuteQuery(Query query, CancellationToken token)
    {
        ParsedRegistryQuery parsed = ParseQuery(query.Search, query.ActionKeyword.Length > 0);
        if (!parsed.IsValid)
            yield break;

        if (parsed.IsRootBrowse)
        {
            foreach (RegistryHiveInfo h in RootHives)
            {
                token.ThrowIfCancellationRequested();
                yield return CreateKeyResult(h.FullName, h.FullName, isRecursive: false, score: 0, addSelectedCount: false);
            }
            yield break;
        }

        if (parsed.IsRootSearch)
        {
            if (parsed.IsRecursive)
            {
                if (string.IsNullOrWhiteSpace(parsed.SearchPart))
                    yield break;

                foreach (Result result in SearchRootHivesRecursive(parsed.SearchPart, token))
                    yield return result;
                yield break;
            }

            foreach (Result result in SearchRootHives(parsed.SearchPart, token))
                yield return result;
            yield break;
        }

        RegistryHiveInfo? hive = FindHive(parsed.HiveName);
        if (hive is null)
            yield break;

        RegistryKey? openedKey = null;
        RegistryKey targetKey;
        if (parsed.SubKeyPath.Length == 0)
        {
            targetKey = hive.Key;
        }
        else
        {
            openedKey = TryOpenSubKey(hive.Key, parsed.SubKeyPath);
            if (openedKey is null)
                yield break;

            targetKey = openedKey;
        }

        try
        {
            if (parsed.IsRecursive)
            {
                if (string.IsNullOrWhiteSpace(parsed.SearchPart))
                    yield break;

                foreach (Result result in SearchRecursive(targetKey, parsed.SearchPart, token))
                    yield return result;

                yield break;
            }

            if (string.IsNullOrWhiteSpace(parsed.SearchPart))
            {
                foreach (Result result in BrowseKey(targetKey, token))
                    yield return result;

                yield break;
            }

            foreach (Result result in SearchKey(targetKey, parsed.SearchPart, token))
                yield return result;
        }
        finally
        {
            openedKey?.Dispose();
        }
    }

    private IEnumerable<Result> SearchRootHives(string search, CancellationToken token)
    {
        foreach (RegistryHiveInfo hive in RootHives)
        {
            token.ThrowIfCancellationRequested();

            MatchResult match = _matcher.FuzzySearchBest(search, hive.FullName, hive.ShortName);
            if (match.IsThresholdMet)
            {
                yield return CreateKeyResult(
                    hive.FullName,
                    hive.FullName,
                    isRecursive: false,
                    score: match.Score,
                    addSelectedCount: true);
            }
        }
    }

    private IEnumerable<Result> SearchRootHivesRecursive(string searchTerm, CancellationToken token)
    {
        foreach (Result result in SearchRootHives(searchTerm, token))
            yield return result;

        HashSet<string>? usersSkipSet = BuildCurrentUserHiveSkipSet();

        foreach (RegistryKey hiveKey in RootRecursiveSearchHives)
        {
            token.ThrowIfCancellationRequested();
            HashSet<string>? skipRootSubKeys = ReferenceEquals(hiveKey, Registry.Users) ? usersSkipSet : null;
            foreach (Result result in SearchRecursive(hiveKey, searchTerm, token, skipRootSubKeys))
                yield return result;
        }
    }

    private static HashSet<string>? BuildCurrentUserHiveSkipSet()
    {
        try
        {
            string? sid = WindowsIdentity.GetCurrent().User?.Value;
            if (string.IsNullOrEmpty(sid))
                return null;

            return new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                sid,
                $"{sid}_Classes"
            };
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or SystemException)
        {
            return null;
        }
    }

    private static RegistryHiveInfo? FindHive(ReadOnlySpan<char> hiveName)
    {
        foreach (RegistryHiveInfo hive in RootHives)
        {
            if (hiveName.Equals(hive.FullName, StringComparison.OrdinalIgnoreCase) ||
                hiveName.Equals(hive.ShortName, StringComparison.OrdinalIgnoreCase))
            {
                return hive;
            }
        }

        return null;
    }

    private IEnumerable<Result> BrowseKey(RegistryKey key, CancellationToken token)
    {
        string[] subKeyNames = GetSortedSubKeyNames(key);
        string[] valueNames = GetSortedValueNames(key);
        string parentPath = key.Name;

        foreach (string subKeyName in subKeyNames)
        {
            token.ThrowIfCancellationRequested();
            yield return CreateKeyResult(
                subKeyName,
                $"{parentPath}\\{subKeyName}",
                isRecursive: false,
                score: 0,
                addSelectedCount: false);
        }

        foreach (string valueName in valueNames)
        {
            token.ThrowIfCancellationRequested();
            yield return CreateValueResult(
                key,
                valueName,
                isRecursive: false,
                score: 0,
                addSelectedCount: false);
        }
    }

    private IEnumerable<Result> SearchKey(RegistryKey key, string searchTerm, CancellationToken token)
    {
        string[] subKeyNames = TryGetSubKeyNames(key);
        return MatchEntriesInKey(key, subKeyNames, searchTerm, isRecursive: false, token);
    }

    private IEnumerable<Result> SearchRecursive(
        RegistryKey rootKey,
        string searchTerm,
        CancellationToken token,
        HashSet<string>? skipRootSubKeys = null)
    {
        Stack<(RegistryKey Key, bool OwnsKey)> stack = new();
        stack.Push((rootKey, false));

        try
        {
            while (stack.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                (RegistryKey currentKey, bool ownsKey) = stack.Pop();
                try
                {
                    string[] subKeyNames = TryGetSubKeyNames(currentKey);
                    if (!ownsKey && skipRootSubKeys is { Count: > 0 })
                        subKeyNames = [.. subKeyNames.Where(name => !skipRootSubKeys.Contains(name))];

                    foreach (Result result in MatchEntriesInKey(currentKey, subKeyNames, searchTerm, isRecursive: true, token))
                        yield return result;

                    for (int i = subKeyNames.Length - 1; i >= 0; i--)
                    {
                        token.ThrowIfCancellationRequested();
                        RegistryKey? subKey = TryOpenSubKey(currentKey, subKeyNames[i]);
                        if (subKey is not null)
                            stack.Push((subKey, true));
                    }
                }
                finally
                {
                    if (ownsKey)
                        currentKey.Dispose();
                }
            }
        }
        finally
        {
            while (stack.Count > 0)
            {
                (RegistryKey remainingKey, bool ownsKey) = stack.Pop();
                if (ownsKey)
                    remainingKey.Dispose();
            }
        }
    }

    private IEnumerable<Result> MatchEntriesInKey(
        RegistryKey key,
        string[] subKeyNames,
        string searchTerm,
        bool isRecursive,
        CancellationToken token)
    {
        string[] valueNames = TryGetValueNames(key);
        string parentPath = key.Name;

        foreach (string subKeyName in subKeyNames)
        {
            token.ThrowIfCancellationRequested();

            MatchResult match = _matcher.FuzzySearch(searchTerm, subKeyName);
            if (match.IsThresholdMet)
            {
                yield return CreateKeyResult(
                    subKeyName,
                    $"{parentPath}\\{subKeyName}",
                    isRecursive,
                    match.Score,
                    addSelectedCount: true);
            }
        }

        foreach (string valueName in valueNames)
        {
            token.ThrowIfCancellationRequested();

            string displayName = GetDisplayValueName(valueName);
            MatchResult match = _matcher.FuzzySearch(searchTerm, displayName);
            if (match.IsThresholdMet)
            {
                yield return CreateValueResult(
                    key,
                    valueName,
                    isRecursive,
                    match.Score,
                    addSelectedCount: true);
            }
        }
    }

    private Result CreateKeyResult(
        string keyName,
        string fullKeyPath,
        bool isRecursive,
        int score,
        bool addSelectedCount)
    {
        return new Result
        {
            Title = keyName,
            SubTitle = isRecursive ? fullKeyPath : string.Empty,
            AutocompleteText = (true, fullKeyPath + '\\'),
            CopyText = fullKeyPath,
            ToolTip = fullKeyPath,
            IconOrGlyph = KeyGlyph,
            Score = score,
            AddSelectedCount = addSelectedCount,
            Action = _ => OpenInRegJump(fullKeyPath)
        };
    }

    private Result CreateValueResult(
        RegistryKey parentKey,
        string valueName,
        bool isRecursive,
        int score,
        bool addSelectedCount)
    {
        string displayName = GetDisplayValueName(valueName);
        string parentPath = parentKey.Name;
        string fullPath = $"{parentPath}\\{displayName}";
        RegistryValueKind kind = GetValueKind(parentKey, valueName);
        string valueData = FormatValueData(parentKey, valueName, kind);

        return new Result
        {
            Title = displayName,
            SubTitle = isRecursive ? fullPath : valueData,
            AutocompleteText = (true, fullPath),
            CopyText = fullPath,
            ToolTip = string.IsNullOrEmpty(valueData) ? fullPath : $"{fullPath}\n\n{valueData}",
            Icon = GetValueIcon(kind),
            Score = score,
            AddSelectedCount = addSelectedCount,
            Action = _ => OpenInRegJump(parentPath)
        };
    }

    private bool OpenInRegJump(string keyPath)
    {
        string regJumpPath = _settings.RegJumpPath.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(regJumpPath) || !File.Exists(regJumpPath))
        {
            _context.Notifications.ShowError(
                "RegJump not found",
                "Please configure the path to regjump.exe in the plugin settings.");
            return false;
        }

        try
        {
            ProcessHelper.StartProcess(
                regJumpPath, arguments: [keyPath],
                useShellExecute: true, verb: "runas");
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // User cancelled the UAC prompt
            return false;
        }
        catch (Exception ex)
        {
            _context.Logger.LogError(ex, $"Failed to open registry key '{keyPath}' using '{regJumpPath}'");
            _context.Notifications.ShowError("Failed to open registry key", ex.Message);
            return false;
        }
    }

    private static string GetDisplayValueName(string valueName) =>
        string.IsNullOrEmpty(valueName) ? DefaultValueName : valueName;

    private static RegistryKey? TryOpenSubKey(RegistryKey parentKey, string subKeyName)
    {
        try
        {
            return parentKey.OpenSubKey(subKeyName, writable: false);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException or ArgumentException)
        {
            return null;
        }
    }

    private static string[] TryGetSubKeyNames(RegistryKey key)
    {
        try
        {
            return key.GetSubKeyNames();
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return [];
        }
    }

    private static string[] TryGetValueNames(RegistryKey key)
    {
        try
        {
            return key.GetValueNames();
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return [];
        }
    }

    private static string[] GetSortedSubKeyNames(RegistryKey key)
    {
        string[] names = TryGetSubKeyNames(key);
        Array.Sort(names, StringComparer.CurrentCultureIgnoreCase);
        return names;
    }

    private static string[] GetSortedValueNames(RegistryKey key)
    {
        string[] names = TryGetValueNames(key);
        Array.Sort(names, StringComparer.CurrentCultureIgnoreCase);
        return names;
    }

    private static RegistryValueKind GetValueKind(RegistryKey key, string valueName)
    {
        try
        {
            return key.GetValueKind(valueName);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return RegistryValueKind.Unknown;
        }
    }

    private static ImageSource GetValueIcon(RegistryValueKind kind) => kind switch
    {
        RegistryValueKind.String or RegistryValueKind.ExpandString or RegistryValueKind.MultiString => ValueIcons.String,
        RegistryValueKind.DWord => ValueIcons.DWord,
        RegistryValueKind.QWord => ValueIcons.QWord,
        _ => ValueIcons.Binary
    };

    internal static string FormatValueData(object? value, RegistryValueKind kind)
    {
        if (value is null)
            return string.Empty;

        return kind switch
        {
            RegistryValueKind.String or RegistryValueKind.ExpandString => value.ToString() ?? string.Empty,
            RegistryValueKind.MultiString when value is string[] lines => string.Join(" ", lines),
            RegistryValueKind.DWord => FormatDWord(value),
            RegistryValueKind.QWord => FormatQWord(value),
            RegistryValueKind.Binary when value is byte[] bytes => FormatBinary(bytes),
            _ => value.ToString() ?? string.Empty
        };
    }

    private static string FormatValueData(RegistryKey key, string valueName, RegistryValueKind kind)
    {
        try
        {
            object? value = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            return FormatValueData(value, kind);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return string.Empty;
        }
    }

    private static string FormatDWord(object value)
    {
        uint raw = unchecked((uint)Convert.ToInt32(value));
        return $"0x{raw:x8} ({raw})";
    }

    private static string FormatQWord(object value)
    {
        ulong raw = unchecked((ulong)Convert.ToInt64(value));
        return $"0x{raw:x16} ({raw})";
    }

    private static string FormatBinary(byte[] bytes)
    {
        if (bytes.Length == 0)
            return "(zero-length binary value)";

        if (bytes.Length <= MaxBinaryPreviewBytes)
            return BitConverter.ToString(bytes).Replace('-', ' ');

        string prefix = BitConverter.ToString(bytes, 0, MaxBinaryPreviewBytes).Replace('-', ' ');
        return $"{prefix} ... ({bytes.Length} bytes)";
    }
}
