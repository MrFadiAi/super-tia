namespace SuperTia.Merge.Model;

/// <summary>
/// One short reason per status for objects without an export. Openness reports the same problem with a long
/// text that names the block type ("Error when calling method 'Export' of type '...FC'. Inconsistent blocks
/// and PLC data types (UDT) cannot be exported."); reports group by this reason instead.
/// </summary>
public static class ExportReasons
{
    public static string Describe(ManifestEntry entry)
    {
        switch (entry.Status)
        {
            case ExportStatus.Inconsistent:
                return "not compiled (inconsistent)";
            case ExportStatus.Unsupported:
                return "know-how protected";
            case ExportStatus.Ok:
                return "";
            default:
                return entry.Message.Length == 0 ? "export failed" : Limit(entry.Message);
        }
    }

    private static string Limit(string message) =>
        message.Length > 160 ? message.Substring(0, 160) + "..." : message;
}
