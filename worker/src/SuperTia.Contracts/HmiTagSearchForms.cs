using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperTia.Contracts;

/// <summary>
/// One resolved row of a classic (Comfort) panel's tag table: the HMI tag name and,
/// when the panel exposes it, the PLC side it points at.
/// </summary>
public class HmiClassicTagRowInfo
{
    public string Name { get; set; } = string.Empty;
    public string Connection { get; set; } = string.Empty;
    public string PlcTag { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
}

/// <summary>
/// Pure helpers for tracing HMI tag bindings into PLC code: the classic-row attribute
/// mapping and the PLC search forms of a bound HMI tag.
/// </summary>
public static class HmiTagSearchForms
{
    /// <summary>Attribute names that may carry the PLC-side link of a classic tag, probed
    /// case-insensitively; first hit wins per column.</summary>
    public static readonly string[] ConnectionAttributeNames = { "Connected", "Connection", "HmiConnection" };
    public static readonly string[] PlcTagAttributeNames = { "PlcTag", "Tag", "LinkToPlc", "S7Tag" };
    public static readonly string[] AddressAttributeNames = { "Address", "StartAddress", "AddressName" };

    /// <summary>Pure: a row from one tag's attribute dictionary, or null when it has no usable
    /// name. Probes the candidate attribute names per column, first hit wins.</summary>
    public static HmiClassicTagRowInfo? RowFromAttributes(Dictionary<string, string> attributes)
    {
        if (!attributes.TryGetValue("Name", out var name) || name.Length == 0)
        {
            return null;
        }
        var row = new HmiClassicTagRowInfo { Name = name };
        foreach (var candidate in ConnectionAttributeNames)
        {
            if (attributes.TryGetValue(candidate, out var value) && value.Length > 0)
            {
                row.Connection = value;
                break;
            }
        }
        foreach (var candidate in PlcTagAttributeNames)
        {
            if (attributes.TryGetValue(candidate, out var value) && value.Length > 0)
            {
                row.PlcTag = value;
                break;
            }
        }
        foreach (var candidate in AddressAttributeNames)
        {
            if (attributes.TryGetValue(candidate, out var value) && value.Length > 0)
            {
                row.Address = value;
                break;
            }
        }
        return row;
    }
}

/// <summary>Search-form helpers for the tracer.</summary>
public static class HmiTagSearchTermResolver
{
    /// <summary>Pure: the PLC search forms for one bound HMI tag. The HMI tag name itself, plus
    /// when the panel's classic tag rows resolve the tag to a PLC side, the operand forms: the raw
    /// PlcTag, its unquoted dot-form ("DATA X".Y -&gt; DATA X.Y - how the block-code index collects
    /// symbol paths), and the auto-named form (quotes stripped, dots to underscores - how TIA
    /// names DB-access HMI tags). The address rides the dedicated address lane.</summary>
    public static (List<string> Terms, List<string> Addresses) SearchForms(
        string tagName, List<HmiClassicTagRowInfo>? classicRows)
    {
        var terms = new List<string>();
        var addresses = new List<string>();
        if (!string.IsNullOrWhiteSpace(tagName))
        {
            terms.Add(tagName);
        }

        HmiClassicTagRowInfo? row = null;
        if (classicRows is not null)
        {
            row = classicRows.FirstOrDefault(r =>
                string.Equals(r.Name, tagName, StringComparison.OrdinalIgnoreCase) &&
                (r.PlcTag.Length > 0 || r.Address.Length > 0));
        }
        if (row is null)
        {
            return (terms, addresses);
        }

        if (row.PlcTag.Length > 0)
        {
            terms.Add(row.PlcTag);
            if (row.PlcTag.Contains('"'))
            {
                var dotForm = row.PlcTag.Replace("\"", "");
                terms.Add(dotForm);
                terms.Add(dotForm.Replace('.', '_'));
            }
        }
        if (row.Address.Length > 0)
        {
            addresses.Add(row.Address);
        }
        return (terms, addresses);
    }
}
