namespace SuperTia.Merge;

public static class PathUtil
{
    public static bool SamePath(string a, string b) =>
        string.Equals(Full(a), Full(b), StringComparison.OrdinalIgnoreCase);

    private static string Full(string path)
    {
        string full;
        try { full = Path.GetFullPath(path); }
        catch (ArgumentException) { full = path; }
        catch (PathTooLongException) { full = path; }
        catch (NotSupportedException) { full = path; }
        return full.TrimEnd('\\', '/');
    }
}
