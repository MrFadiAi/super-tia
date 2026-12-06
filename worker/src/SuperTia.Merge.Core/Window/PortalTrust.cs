using System.Globalization;

namespace SuperTia.Merge.Window;

/// <summary>
/// The allow list of TIA Portal: what it writes down when the user answers its Openness question with "Yes to all".
/// An entry names three things of a program: its path, its modification date and the hash of its content, and TIA Portal
/// asks again as soon as one of them is another. A program file with the same content but another modification date is
/// asked about again (seen on 1 December 2026), so a program that must stay approved is never replaced by a new build of
/// the same file: its date would change.
/// </summary>
public static class PortalTrust
{
    /// <summary>How TIA Portal writes the modification date: the UTC last write time of the program file.</summary>
    private const string WriteTimeFormat = "yyyy/MM/dd HH:mm:ss.fff";

    /// <summary>
    /// True when the modification date of an allow-list entry is the write time of the program file (in UTC).
    /// TIA Portal writes the time with milliseconds; a file time has fractions of that, so less than a millisecond
    /// counts as the same moment. A date that cannot be read is not the approved file.
    /// </summary>
    public static bool SameWriteTime(string? dateModified, DateTime lastWriteUtc)
    {
        if (dateModified == null
            || !DateTime.TryParseExact(dateModified, WriteTimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var written))
            return false;
        return Math.Abs((written - lastWriteUtc).TotalMilliseconds) < 1.0;
    }
}
