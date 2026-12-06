using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperTia.Contracts;

/// <summary>
/// Classifies the get_block_content error text for the block CREATE path (update_block_logic on
/// a not-yet-existing block). Only the exact block-not-found shapes count as a legitimate
/// creation; every other refusal (folder-not-found, ambiguous, PLC-not-found, know-how-protected,
/// UDT-inconsistent) must stay a refusal, because the import runs with ImportOptions.Override and
/// a misread creation would REPLACE an existing target. Siemens-free. A block path can be
/// ambiguous at parse level (a block NAME may contain '/'), so the classifier anchors on ALL
/// plausible name candidates of the path — the resolver's error names the one it used.
/// </summary>
public static class BlockWriteCreationState
{
    /// <summary>The stable creation-state string preview and apply both hash.</summary>
    public const string Sentinel = "no current state (creation)";

    /// <summary>True when the error text is exactly a block-not-found shape for one of the
    /// path's plausible block names: "Error: Block 'X' was not found at '...'" (deterministic
    /// paths) or "Error: Block 'X' not found." (legacy search). Everything else — folder not
    /// found, ambiguous, PLC not found, know-how protection, UDT inconsistency, worker failures —
    /// is NOT a creation.</summary>
    public static bool IsBlockCreation(string? errorText, string blockPath)
    {
        if (string.IsNullOrWhiteSpace(errorText)
            || !errorText.StartsWith("Error:", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var name in NameCandidates(blockPath))
        {
            if (errorText.IndexOf("Block '" + name + "' was not found at", StringComparison.Ordinal) >= 0
                || errorText.IndexOf("Block '" + name + "' not found.", StringComparison.Ordinal) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The block name a creation request declares: the tail after the last "Blocks/"
    /// when the path carries one (covers slash-named blocks), else the last '/'-segment.</summary>
    public static string PreferredName(string blockPath)
    {
        var trimmed = blockPath?.Trim() ?? string.Empty;
        var blocksIndex = trimmed.LastIndexOf("Blocks/", StringComparison.OrdinalIgnoreCase);
        if (blocksIndex >= 0)
        {
            return trimmed.Substring(blocksIndex + "Blocks/".Length);
        }
        var slashIndex = trimmed.LastIndexOf('/');
        return slashIndex >= 0 ? trimmed.Substring(slashIndex + 1) : trimmed;
    }

    /// <summary>The normalized state for preview and apply: the stable sentinel when the block
    /// does not exist (a legitimate creation), otherwise the original text unchanged.</summary>
    public static string Normalize(string stateText, string blockPath)
    {
        return IsBlockCreation(stateText, blockPath) ? Sentinel : stateText;
    }

    /// <summary>Every plausible block-name reading of a block path: the block-address parse
    /// (whose naive split may split slash-named blocks), the last '/'-segment, and the whole
    /// tail after the last "Blocks/" (the resolver's slash-tolerant retry reads the name that
    /// way). The resolver's error text names whichever candidate it searched.</summary>
    public static IReadOnlyList<string> NameCandidates(string blockPath)
    {
        var trimmed = blockPath?.Trim() ?? string.Empty;
        var candidates = new List<string>();
        void Add(string? name)
        {
            if (!string.IsNullOrWhiteSpace(name) && !candidates.Contains(name))
            {
                candidates.Add(name);
            }
        }

        try
        {
            Add(BlockAddress.Parse(trimmed).BlockName);
        }
        catch (Exception)
        {
            // unparseable path: the segment candidates below still apply
        }

        var slashIndex = trimmed.LastIndexOf('/');
        Add(slashIndex >= 0 ? trimmed.Substring(slashIndex + 1) : trimmed);

        var blocksIndex = trimmed.LastIndexOf("Blocks/", StringComparison.OrdinalIgnoreCase);
        if (blocksIndex >= 0)
        {
            Add(trimmed.Substring(blocksIndex + "Blocks/".Length));
        }

        return candidates;
    }
}
