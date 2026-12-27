using System.ComponentModel;

namespace PowerLauncher.Plugin.MagicQuery.Settings;

public enum MatchType
{
    [Description("Exact")]
    Exact,

    [Description("Partial")]
    Partial,

    [Description("Regex")]
    Regex
}
