using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SuperTia.McpServer.Trust;

/// <summary>One entry of a list of trusted programs: a program file by its path, its modification date and the hash of its content.</summary>
public sealed record AllowListEntry(string Name, string? Path, string? FileHash, string? DateModified);

/// <summary>
/// What TIA Portal writes down when the user answers its Openness question with "Yes to all". An entry names three
/// things of a program — its path, its modification date and the hash of its content — as the string values Path,
/// DateModified (the file's last write time in UTC as "yyyy/MM/dd HH:mm:ss.fff") and FileHash (SHA-256, base64).
/// TIA Portal up to V20 keeps one list per version under
/// HKLM\SOFTWARE\Siemens\Automation\Openness\&lt;version&gt;\Whitelist\&lt;exe name&gt;\&lt;Entry&gt;; from V21 on every
/// version reads one list for all of them under HKLM\SOFTWARE\Siemens\Automation\Openness\AllowList\&lt;exe name&gt;\&lt;Entry&gt;.
/// </summary>
public interface IAllowList
{
    /// <summary>The installed TIA Portal versions that have an Openness key ("16.0", "18.0", "21.0"), in order.</summary>
    IReadOnlyList<string> Versions();

    /// <summary>The entries for a program in the list of one version, in the order the list has them.</summary>
    IReadOnlyList<AllowListEntry> Entries(string version, string exeName);

    /// <summary>Writes an entry into the list of one version; the keys on the way are made. Needs administrator rights.</summary>
    void Write(string version, string exeName, AllowListEntry entry);

    /// <summary>The entries for a program in the list that every TIA Portal from V21 on reads (see Approval.SharedListFromVersion).</summary>
    IReadOnlyList<AllowListEntry> SharedEntries(string exeName);

    /// <summary>Writes an entry into that shared list; the keys on the way are made. Needs administrator rights.</summary>
    void WriteShared(string exeName, AllowListEntry entry);
}

public sealed partial class WindowsAllowList : IAllowList
{
    public const string OpennessRootKey = @"SOFTWARE\Siemens\Automation\Openness";

    /// <summary>The list every TIA Portal from V21 on reads, for all versions together.</summary>
    public const string SharedListKey = OpennessRootKey + @"\AllowList";

    [GeneratedRegex(@"^\d+\.\d+$")]
    private static partial Regex VersionKey();

    [GeneratedRegex(@"^Entry( \(\d+\))?$")]
    private static partial Regex EntryKey();

    public IReadOnlyList<string> Versions() =>
        Open(OpennessRootKey, RegistryView.Registry64, writable: false)?.GetSubKeyNames().Where(n => VersionKey().IsMatch(n)).Order().ToList()
        ?? new List<string>();

    public IReadOnlyList<AllowListEntry> Entries(string version, string exeName) =>
        Read(Open($@"{OpennessRootKey}\{version}\Whitelist\{exeName}", RegistryView.Registry64, writable: false));

    public void Write(string version, string exeName, AllowListEntry entry) =>
        Put($@"{OpennessRootKey}\{version}\Whitelist", $@"{OpennessRootKey}\{version}\Whitelist\{exeName}\{entry.Name}", entry);

    public IReadOnlyList<AllowListEntry> SharedEntries(string exeName) =>
        Read(Open($@"{SharedListKey}\{exeName}", RegistryView.Registry64, writable: false));

    public void WriteShared(string exeName, AllowListEntry entry) => Put(SharedListKey, $@"{SharedListKey}\{exeName}\{entry.Name}", entry);

    private static IReadOnlyList<AllowListEntry> Read(RegistryKey? key)
    {
        if (key == null) return new List<AllowListEntry>();
        return key.GetSubKeyNames().Where(name => EntryKey().IsMatch(name)).Select(name =>
        {
            using var entry = key.OpenSubKey(name);
            return new AllowListEntry(name, entry?.GetValue("Path") as string, entry?.GetValue("FileHash") as string, entry?.GetValue("DateModified") as string);
        }).ToList();
    }

    /// <summary>Puts one entry into the list that lies under <paramref name="listKey"/>.</summary>
    private static void Put(string listKey, string entryKey, AllowListEntry entry)
    {
        // Written where the list is (a 32-bit TIA Portal keeps it in the 32-bit view); without a list yet, in the 64-bit view.
        var view = FindView(listKey) ?? RegistryView.Registry64;
        using var key = Open(entryKey, view, writable: true)
            ?? throw new IOException(@"The allow list of TIA Portal could not be written: HKLM\" + entryKey + ".");
        key.SetValue("Path", entry.Path ?? "", RegistryValueKind.String);
        key.SetValue("DateModified", entry.DateModified ?? "", RegistryValueKind.String);
        key.SetValue("FileHash", entry.FileHash ?? "", RegistryValueKind.String);
    }

    /// <summary>The registry view that holds the key, or null when neither does.</summary>
    private static RegistryView? FindView(string subKey)
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            if (Open(subKey, view, writable: false) != null) return view;
        }

        return null;
    }

    /// <summary>Opens or creates the key. Creating makes every key on the way, as the registry editor does.</summary>
    private static RegistryKey? Open(string subKey, RegistryView view, bool writable)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            return writable ? baseKey.CreateSubKey(subKey, writable: true) : baseKey.OpenSubKey(subKey);
        }
        catch (IOException)
        {
            return null;
        }
    }
}
