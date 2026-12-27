using PowerLauncher.Plugin.WindowsRegistry;
using Microsoft.Win32;

namespace PowerLauncher.Tests.Plugins.WindowsRegistry;

public class WindowsRegistryTests
{
    [Fact]
    public void ParseQuery_HandlesRootBrowseRootSearchAndPaths()
    {
        var emptyGlobal = Main.ParseQuery("", hasActionKeyword: false);
        Assert.False(emptyGlobal.IsValid);

        var rootBrowse = Main.ParseQuery("   ", hasActionKeyword: true);
        Assert.True(rootBrowse.IsRootBrowse);

        var rootSearch = Main.ParseQuery("hkcu", hasActionKeyword: true);
        Assert.True(rootSearch.IsRootSearch);
        Assert.Equal("hkcu", rootSearch.SearchPart);

        var noKeywordWithoutSlash = Main.ParseQuery("hkcu", hasActionKeyword: false);
        Assert.False(noKeywordWithoutSlash.IsValid);

        var nestedPath = Main.ParseQuery("HKCU/Software/Microsoft/powerlauncher", hasActionKeyword: false);
        Assert.True(nestedPath.IsValid);
        Assert.Equal("HKCU", nestedPath.HiveName);
        Assert.Equal(@"Software\Microsoft", nestedPath.SubKeyPath);
        Assert.Equal("powerlauncher", nestedPath.SearchPart);
        Assert.False(nestedPath.IsRecursive);

        var recursive = Main.ParseQuery(@"HKLM\Software\>run", hasActionKeyword: true);
        Assert.Equal("HKLM", recursive.HiveName);
        Assert.Equal("Software", recursive.SubKeyPath);
        Assert.Equal("run", recursive.SearchPart);
        Assert.True(recursive.IsRecursive);

        var rootRecursive = Main.ParseQuery(">run", hasActionKeyword: true);
        Assert.True(rootRecursive.IsValid);
        Assert.True(rootRecursive.IsRootSearch);
        Assert.True(rootRecursive.IsRecursive);
        Assert.Equal("run", rootRecursive.SearchPart);

        var bareRootRecursive = Main.ParseQuery(">", hasActionKeyword: true);
        Assert.True(bareRootRecursive.IsValid);
        Assert.True(bareRootRecursive.IsRootSearch);
        Assert.True(bareRootRecursive.IsRecursive);
        Assert.Equal(string.Empty, bareRootRecursive.SearchPart);

        var globalRecursive = Main.ParseQuery(">run", hasActionKeyword: false);
        Assert.False(globalRecursive.IsValid);

        var leadingBackslashRecursive = Main.ParseQuery(@"\>run", hasActionKeyword: true);
        Assert.True(leadingBackslashRecursive.IsValid);
        Assert.True(leadingBackslashRecursive.IsRootSearch);
        Assert.True(leadingBackslashRecursive.IsRecursive);
        Assert.Equal("run", leadingBackslashRecursive.SearchPart);

        var leadingSlashRecursive = Main.ParseQuery("/>run", hasActionKeyword: true);
        Assert.True(leadingSlashRecursive.IsValid);
        Assert.True(leadingSlashRecursive.IsRootSearch);
        Assert.True(leadingSlashRecursive.IsRecursive);
        Assert.Equal("run", leadingSlashRecursive.SearchPart);

        var spacedScopedRecursive = Main.ParseQuery(@"HKLM\Software\ >run", hasActionKeyword: true);
        Assert.True(spacedScopedRecursive.IsRecursive);
        Assert.Equal("run", spacedScopedRecursive.SearchPart);

        var spacedLeadingSlashRecursive = Main.ParseQuery(@"\ >run", hasActionKeyword: true);
        Assert.True(spacedLeadingSlashRecursive.IsValid);
        Assert.True(spacedLeadingSlashRecursive.IsRootSearch);
        Assert.True(spacedLeadingSlashRecursive.IsRecursive);
        Assert.Equal("run", spacedLeadingSlashRecursive.SearchPart);

        var globalLeadingSlashRecursive = Main.ParseQuery(@"\>run", hasActionKeyword: false);
        Assert.False(globalLeadingSlashRecursive.IsValid);

        var invalidRootKey = Main.ParseQuery(@"\HKLM", hasActionKeyword: true);
        Assert.False(invalidRootKey.IsValid);
    }

    [Fact]
    public void FormatValueData_FormatsAllCommonRegistryValueKinds()
    {
        Assert.Equal(string.Empty, Main.FormatValueData(null, RegistryValueKind.String));
        Assert.Equal("hello", Main.FormatValueData("hello", RegistryValueKind.String));
        Assert.Equal("a b c", Main.FormatValueData(new[] { "a", "b", "c" }, RegistryValueKind.MultiString));
        Assert.Equal("0x000000ff (255)", Main.FormatValueData(255, RegistryValueKind.DWord));
        Assert.Equal("0xffffffff (4294967295)", Main.FormatValueData(-1, RegistryValueKind.DWord));
        Assert.Equal("0x0000000000000010 (16)", Main.FormatValueData(16L, RegistryValueKind.QWord));
        Assert.Equal("(zero-length binary value)", Main.FormatValueData(Array.Empty<byte>(), RegistryValueKind.Binary));
        Assert.Equal("0A FF 01", Main.FormatValueData(new byte[] { 0x0A, 0xFF, 0x01 }, RegistryValueKind.Binary));

        byte[] large = new byte[40];
        string truncated = Main.FormatValueData(large, RegistryValueKind.Binary);
        Assert.EndsWith("... (40 bytes)", truncated);
    }
}
