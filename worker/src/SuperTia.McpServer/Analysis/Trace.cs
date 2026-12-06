// Ported from the MIT-licensed Python host (dive-mcp-host, fork of
// OpenAgentPlatform/dive-mcp-host): dive_mcp_host/extraction/trace.py
// ("Pure formatter for the combined PLC↔HMI tag trace").
// Output templates are byte-for-byte the Python ones (worker/docs/plc-analysis.md).

namespace SuperTia.McpServer.Analysis;

public static class Trace
{
    /// <summary>Names per coverage section before the "… (+k more)" marker.</summary>
    public const int MaxCoverageNames = 50;

    /// <summary>Exact match first, then case-insensitive (Python: _find_case_insensitive).</summary>
    private static (string Key, T Value)? FindCaseInsensitive<T>(IReadOnlyDictionary<string, T> mapping, string name)
    {
        if (mapping.TryGetValue(name, out var exact))
        {
            return (name, exact);
        }

        var lowered = name.ToLowerInvariant();
        foreach (var pair in mapping)
        {
            if (pair.Key.ToLowerInvariant() == lowered)
            {
                return (pair.Key, pair.Value);
            }
        }

        return null;
    }

    /// <summary>TIA auto-names HMI tags for DB accesses by stripping the quotes and replacing
    /// dots with underscores (spaces preserved): the PLC reference DATA X.BITS.Y becomes the HMI
    /// tag DATA X_BITS_Y. Both sides identify the same operand; the coverage comparison resolves
    /// across the forms, so auto-named DB tags stop filing as "possible stale".</summary>
    public static string CanonicalAutoName(string plcReference)
    {
        var trimmed = (plcReference ?? "").Trim();
        return trimmed.Replace("\"", "").Replace('.', '_');
    }

    /// <summary>True when an HMI-side PlcTag value is a real operand rather than a sentinel or a
    /// self-name fallback (the V16 live path leaves "(not in tag table)" / the tag's own name).</summary>
    private static bool IsRealOperand(string? plcTag)
    {
        var t = (plcTag ?? "").Trim();
        return t.Length > 0 && !t.StartsWith("(", StringComparison.Ordinal);
    }

    /// <summary>Cross-form resolution shared by trace_tag and coverage_gap: the PLC side may be
    /// asked by the operand form while the HMI side names the auto-named tag (and vice versa).
    /// Returns the resolved (plcKey, hmiKey); either side may stay null.</summary>
    private static (string? PlcKey, string? HmiKey) ResolvePair(PlcExtraction plc, HmiExtraction hmi, string name)
    {
        var sought = (name ?? "").Trim();
        if (sought.Length == 0) return (null, null);

        string? plcKey = FindCaseInsensitive(plc.TagXref, sought)?.Key;
        string? hmiKey = FindCaseInsensitive(hmi.PlcTagIndex, sought)?.Key;

        if (plcKey is null)
        {
            var soughtCanonical = CanonicalAutoName(sought);
            plcKey = plc.TagXref.Keys.FirstOrDefault(k => CanonicalAutoName(k) == soughtCanonical);
        }

        if (hmiKey is null && plcKey is not null)
        {
            var plcCanonical = CanonicalAutoName(plcKey);
            hmiKey = hmi.PlcTagIndex.Keys.FirstOrDefault(k => CanonicalAutoName(k) == plcCanonical);
        }

        if (plcKey is null)
        {
            var operand = FindCaseInsensitive(hmi.PlcTagIndex, sought)?.Value.PlcTag;
            if (IsRealOperand(operand))
            {
                var operandCanonical = CanonicalAutoName(operand!);
                plcKey = plc.TagXref.Keys.FirstOrDefault(k => k == operand || CanonicalAutoName(k) == operandCanonical);
            }
        }

        return (plcKey, hmiKey);
    }

    /// <summary>Format combined PLC + HMI usage for a tag (Python: format_tag_trace). A side that
    /// does not reference the tag reports "not found" instead of raising. The name may be given in
    /// either form - the plain tag name, the PLC operand form, or the auto-named HMI tag form; the
    /// cross-form resolver answers the matching side and cross-resolves the other.</summary>
    public static string FormatTagTrace(PlcExtraction plc, HmiExtraction hmi, string? tag)
    {
        var name = (tag ?? "").Trim();
        var (plcKey, hmiKey) = ResolvePair(plc, hmi, name);
        var lines = new List<string> { "## Tag trace: " + name };

        lines.Add("**PLC usage:**");
        if (plcKey is null)
        {
            lines.Add($"  Tag '{name}' not found in PLC tag_xref.");
        }
        else
        {
            if (!string.Equals(plcKey, name, StringComparison.Ordinal))
            {
                lines.Add("  (matched PLC tag_xref key: " + plcKey + ")");
            }

            var plcInfo = plc.TagXref[plcKey];
            if (plcInfo.UsedIn.Count > 0)
            {
                lines.Add($"  Used in blocks ({plcInfo.UsedIn.Count}): {string.Join(", ", plcInfo.UsedIn)}");
            }

            var address = plcInfo.PlcTagAddress;
            if (address.Length == 0)
            {
                address = plcInfo.Extra.GetValueOrDefault("plc_tag") ?? "";
            }

            if (address.Length > 0)
            {
                lines.Add("  Address: " + address);
            }

            if (plcInfo.DataType.Length > 0)
            {
                lines.Add("  Data type: " + plcInfo.DataType);
            }
        }

        lines.Add("**HMI usage:**");
        if (hmiKey is null)
        {
            lines.Add($"  Tag '{name}' not found in HMI plc_tag_index.");
        }
        else
        {
            if (!string.Equals(hmiKey, name, StringComparison.Ordinal))
            {
                lines.Add("  (matched HMI tag: " + hmiKey + ")");
            }

            var hmiInfo = hmi.PlcTagIndex[hmiKey];
            if (hmiInfo.UsedInScreens.Count > 0)
            {
                lines.Add($"  Used in screens ({hmiInfo.UsedInScreens.Count}): {string.Join(", ", hmiInfo.UsedInScreens)}");
            }

            if (hmiInfo.PlcTag.Length > 0)
            {
                lines.Add("  PLC tag: " + hmiInfo.PlcTag);
            }

            if (hmiInfo.DataType.Length > 0)
            {
                lines.Add("  Data type: " + hmiInfo.DataType);
            }

            if (hmiInfo.Connection.Length > 0)
            {
                lines.Add("  Connection: " + hmiInfo.Connection);
            }
        }

        return string.Join("\n", lines);
    }

    /// <summary>Commissioning gap analysis between PLC tags and HMI bindings (Python: format_coverage_gap),
    /// operand-aware: an HMI tag that auto-names a PLC operand (quotes stripped, dots become
    /// underscores) counts as bound to it, and an HMI side whose resolved PlcTag points at a PLC
    /// operand counts as bound too - display-form differences no longer file as "possible stale".</summary>
    public static string FormatCoverageGap(PlcExtraction plc, HmiExtraction hmi)
    {
        var plcCanonical = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var k in plc.TagXref.Keys.Concat(plc.PlcTags.Keys))
        {
            var form = k.Contains('.') ? CanonicalAutoName(k) : k;
            plcCanonical[form] = k;
        }

        var bound = new List<string>();
        var hmiOnly = new List<string>();
        var matchedPlc = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in hmi.PlcTagIndex.Keys.OrderBy(t => t, StringComparer.Ordinal))
        {
            string? plcKey = plc.TagXref.ContainsKey(h) || plc.PlcTags.ContainsKey(h) ? h : null;
            if (plcKey is null && plcCanonical.TryGetValue(h, out var viaCanonical))
            {
                plcKey = viaCanonical;
            }

            if (plcKey is null)
            {
                var operand = hmi.PlcTagIndex[h].PlcTag;
                if (IsRealOperand(operand))
                {
                    var operandForm = operand.Contains('.') ? CanonicalAutoName(operand) : operand;
                    if (plcCanonical.TryGetValue(operandForm, out var viaOperand))
                    {
                        plcKey = viaOperand;
                    }
                }
            }

            if (plcKey is not null)
            {
                bound.Add(h);
                matchedPlc.Add(plcKey);
            }
            else
            {
                hmiOnly.Add(h);
            }
        }

        var plcOnly = plc.TagXref.Keys
            .Where(k => !matchedPlc.Contains(k))
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();

        var lines = new List<string> { "## PLC↔HMI tag coverage" };
        lines.Add($"Bound (in both): {bound.Count}");
        if (bound.Count > 0)
        {
            lines.Add("  " + string.Join(", ", bound.Take(MaxCoverageNames)) + Ellipsis(bound.Count));
        }

        lines.Add($"PLC-only — no HMI binding (not surfaced to operator): {plcOnly.Count}");
        if (plcOnly.Count > 0)
        {
            lines.Add("  " + string.Join(", ", plcOnly.Take(MaxCoverageNames)) + Ellipsis(plcOnly.Count));
        }

        lines.Add($"HMI-only — no PLC usage (possible stale HMI reference): {hmiOnly.Count}");
        if (hmiOnly.Count > 0)
        {
            lines.Add("  " + string.Join(", ", hmiOnly.Take(MaxCoverageNames)) + Ellipsis(hmiOnly.Count));
        }

        return string.Join("\n", lines);
    }

    private static string Ellipsis(int count) => count > MaxCoverageNames ? $"  … (+{count - MaxCoverageNames} more)" : "";
}
