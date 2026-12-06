using System;

namespace SuperTia.Openness.Openness;

/// <summary>
/// Note builders for read_block_interface answers (Siemens-free, unit-tested). Keeps the
/// empty-with-suspicious-cause cases from reading as clean success.
/// </summary>
internal static class BlockInterfaceNotes
{
    /// <summary>The note for an interface that exported successfully but parsed to zero
    /// sections: the read answered, the honest answer is that the export carries no interface,
    /// and the suspicious-cause checks (wrong block resolved?) are named.</summary>
    public static string EmptySectionsNote(string blockName, string blockType)
        => "The block exported successfully but carries no interface sections (no <Interface>/<Sections> in the export XML). " +
           "Verify the block path resolved to the intended block (list_blocks), or the block genuinely has no interface (rare: e.g. an OB with no static data). " +
           "Block: '" + blockName + "' (" + blockType + ").";
}
