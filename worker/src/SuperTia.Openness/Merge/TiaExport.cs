using Siemens.Engineering;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.Tags;
using Siemens.Engineering.SW.Types;

namespace SuperTia.Openness.Merge;

/// <summary>
/// The export TiaMerge reads with: ExportOptions.None and DocumentInfoOptions.None, the combination that gives
/// byte-identical files for identical objects (design of 2026-11-25, section 3). V16 has no DocumentInfoOptions:
/// there the two-argument export is the same export. A null object exports nothing.
/// </summary>
public static class TiaExport
{
    public static void Export(PlcBlock? block, FileInfo file)
    {
        if (block == null) return;
#if LEGACY_TIA_V16
        block.Export(file, ExportOptions.None);
#else
        block.Export(file, ExportOptions.None, DocumentInfoOptions.None);
#endif
    }

    public static void Export(PlcType? type, FileInfo file)
    {
        if (type == null) return;
#if LEGACY_TIA_V16
        type.Export(file, ExportOptions.None);
#else
        type.Export(file, ExportOptions.None, DocumentInfoOptions.None);
#endif
    }

    public static void Export(PlcTagTable? table, FileInfo file)
    {
        if (table == null) return;
#if LEGACY_TIA_V16
        table.Export(file, ExportOptions.None);
#else
        table.Export(file, ExportOptions.None, DocumentInfoOptions.None);
#endif
    }
}
