// Ported from the MIT-licensed Python host (dive-mcp-host, fork of
// OpenAgentPlatform/dive-mcp-host): dive_mcp_host/extraction/hmi_query.py
// ("Pure helpers to answer follow-up queries against a cached HmiExtraction").
// Output templates are byte-for-byte the Python ones (worker/docs/plc-analysis.md).

namespace SuperTia.McpServer.Analysis;

public static class HmiQuery
{
    /// <summary>Valid `detail` values of query_hmi_screens, in the order the Python error message lists them.</summary>
    public static readonly string[] ValidDetails =
    {
        "summary", "navigation", "screens", "screen", "tag", "orphans", "mermaid",
    };

    /// <summary>Elements shown per screen by detail='screen'.</summary>
    public const int MaxScreenElements = 50;

    /// <summary>Cap the number of available-name suggestions on a miss (and screens listed by detail='screens').</summary>
    public const int MaxSuggestions = 50;

    /// <summary>OnLoaded script shown by detail='screen'.</summary>
    public const int MaxOnLoadedChars = 4000;

    /// <summary>Find a screen by name or file, exact match first then case-insensitive (Python:
    /// _find_screen, extended with the file-name handle: screen_&lt;id&gt;.rdf pins a screen even
    /// where display names collide or two screens fell back to the same heuristic name).</summary>
    public static ScreenResult? FindScreen(HmiExtraction extraction, string name)
    {
        foreach (var screen in extraction.Screens)
        {
            if (screen.ScreenName == name || screen.File == name)
            {
                return screen;
            }
        }

        var nameLower = name.ToLowerInvariant();
        foreach (var screen in extraction.Screens)
        {
            if (screen.ScreenName.ToLowerInvariant() == nameLower || screen.File.ToLowerInvariant() == nameLower)
            {
                return screen;
            }
        }

        return null;
    }

    /// <summary>First 50 screen names in extraction order, comma separated (Python: _available_screens).</summary>
    public static string AvailableScreens(HmiExtraction extraction)
    {
        var names = extraction.Screens.Take(MaxSuggestions).Select(s => s.ScreenName).ToList();
        return names.Count > 0 ? string.Join(", ", names) : "none";
    }

    /// <summary>First 50 sorted plc_tag_index names, comma separated (Python: _available_tags).</summary>
    public static string AvailableTags(HmiExtraction extraction)
    {
        var names = extraction.PlcTagIndex.Keys.OrderBy(k => k, StringComparer.Ordinal).Take(MaxSuggestions).ToList();
        return names.Count > 0 ? string.Join(", ", names) : "none";
    }

    /// <summary>Render an HMI tag index entry (Python: _format_hmi_tag).</summary>
    public static string FormatHmiTag(string name, HmiTagUsage info)
    {
        var lines = new List<string> { "## HMI tag: " + name };

        var usedIn = info.UsedInScreens;
        if (usedIn.Count > 0)
        {
            lines.Add($"**Used in screens ({usedIn.Count}):** {string.Join(", ", usedIn)}");
        }

        if (info.PlcTag.Length > 0)
        {
            lines.Add("**PLC tag:** " + info.PlcTag);
        }

        if (info.DataType.Length > 0)
        {
            lines.Add("**Data type:** " + info.DataType);
        }

        if (info.Connection.Length > 0)
        {
            lines.Add("**Connection:** " + info.Connection);
        }

        var alreadyRendered = new HashSet<string>(StringComparer.Ordinal) { "used_in_screens", "used_in", "plc_tag", "data_type", "connection" };
        foreach (var pair in info.Extra)
        {
            if (!alreadyRendered.Contains(pair.Key))
            {
                lines.Add("- " + pair.Key + ": " + pair.Value);
            }
        }

        return string.Join("\n", lines);
    }

    /// <summary>Render a single screen: elements, tag bindings, events, navigation (Python: _format_screen).</summary>
    public static string FormatScreen(ScreenResult screen)
    {
        var lines = new List<string> { $"## Screen: {screen.ScreenName} ({screen.File})" };
        lines.Add($"**Elements:** {screen.ElementCount}");

        if (screen.ScreenNavigations.Count > 0)
        {
            lines.Add("**Navigates to:** " + string.Join(", ", screen.ScreenNavigations));
        }

        if (!string.IsNullOrEmpty(screen.OnLoadedEvent))
        {
            var body = screen.OnLoadedEvent.Trim();
            if (body.Length > MaxOnLoadedChars)
            {
                body = PlcQuery.Cut(body, MaxOnLoadedChars) + "\n... (truncated)";
            }

            lines.Add("**OnLoaded:**");
            lines.Add("```\n" + body + "\n```");
        }

        var shown = 0;
        foreach (var elem in screen.Elements)
        {
            if (shown >= MaxScreenElements)
            {
                var remaining = screen.Elements.Count - shown;
                lines.Add($"_...and {remaining} more elements_");
                break;
            }

            shown += 1;
            var head = $"- **{elem.Name}** ({elem.Type})";
            if (elem.IoRole.Length > 0)
            {
                head += $" — {elem.IoRole}";
            }

            lines.Add(head);
            foreach (var binding in elem.TagBindings)
            {
                var plc = binding.PlcTag.Length > 0 ? binding.PlcTag : (binding.PlcName.Length > 0 ? binding.PlcName : "?");
                lines.Add($"    - tag: {binding.HmiTag} -> {plc} ({binding.DataType})");
            }

            foreach (var evt in elem.Events)
            {
                var label = evt.EventType.Length > 0 ? evt.EventType : (evt.Function.Length > 0 ? evt.Function : "event");
                var tail = "";
                if (evt.NavigatesTo.Count > 0)
                {
                    tail = " -> " + string.Join(", ", evt.NavigatesTo);
                }
                else if (evt.PlcTags.Count > 0)
                {
                    tail = " tags: " + string.Join(", ", evt.PlcTags);
                }

                lines.Add($"    - event: {label}{tail}");
            }
        }

        if (screen.PlcTagsReferenced.Count > 0)
        {
            lines.Add("**PLC tags referenced:** " + string.Join(", ", screen.PlcTagsReferenced));
        }

        return string.Join("\n", lines);
    }

    /// <summary>Render the screen-navigation graph (or the sub-tree reachable from <paramref name="root"/>)
    /// as a Mermaid flowchart (Python: _mermaid_navigation). Null when a root is given but not found.</summary>
    public static string? MermaidNavigation(HmiExtraction extraction, string? root = null, int maxNodes = 60)
    {
        var nav = extraction.NavigationMap;
        List<string> starts;
        if (!string.IsNullOrEmpty(root))
        {
            var screen = FindScreen(extraction, root);
            if (screen is null)
            {
                return null;
            }

            starts = new List<string> { screen.ScreenName };
        }
        else
        {
            // All source screens; fall back to the first few screens if none link.
            starts = nav.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            if (starts.Count == 0)
            {
                starts = extraction.Screens.Take(5).Select(s => s.ScreenName).ToList();
            }
        }

        var (nodes, edges) = PlcQuery.WalkGraph(nav, starts, maxNodes);
        return PlcQuery.RenderMermaid(nodes, edges);
    }

    /// <summary>Format one follow-up query against an HMI extraction (Python: format_hmi_query). Never
    /// throws — unknown detail, missing name and not-found all return a clean message.</summary>
    /// <param name="extraction">The cached HMI extraction.</param>
    /// <param name="detail">One of <see cref="ValidDetails"/> (trimmed, case-insensitive).</param>
    /// <param name="name">Screen name, tag name or Mermaid root — depending on detail.</param>
    public static string FormatHmiQuery(HmiExtraction extraction, string? detail, string? name = null)
    {
        var detailText = detail ?? "";
        var normalized = detailText.Trim().ToLowerInvariant();
        if (!ValidDetails.Contains(normalized))
        {
            return $"Error: Unknown detail '{detailText}'. Valid: {string.Join(", ", ValidDetails)}.";
        }

        switch (normalized)
        {
            case "summary":
            {
                var s = extraction.Summary;
                return string.Join("\n", new[]
                {
                    "## HMI extraction summary",
                    $"Screens: {s.TotalScreens}",
                    $"Elements: {s.TotalElements} ({s.TotalElementsWithEvents} with events, {s.TotalTagBindings} tag bindings)",
                    $"JS functions: {s.TotalJsFunctions}",
                    $"Unique PLC tags: {s.TotalUniquePlcTags}",
                    $"Navigation links: {s.TotalNavigationLinks}",
                });
            }

            case "navigation":
            {
                if (extraction.NavigationMap.Count == 0)
                {
                    return "No navigation links recorded in this extraction.";
                }

                var lines = new List<string> { "## Screen navigation (screen -> targets)" };
                foreach (var source in extraction.NavigationMap.Keys.OrderBy(k => k, StringComparer.Ordinal))
                {
                    var targets = extraction.NavigationMap[source];
                    lines.Add($"- {source} -> {(targets.Count > 0 ? string.Join(", ", targets) : "(none)")}");
                }

                return string.Join("\n", lines);
            }

            case "screens":
            {
                if (extraction.Screens.Count == 0)
                {
                    return "No screens in this extraction.";
                }

                var lines = new List<string> { $"## Screens ({extraction.Screens.Count})" };
                foreach (var screen in extraction.Screens.Take(MaxSuggestions))
                {
                    var nav = screen.ScreenNavigations.Count > 0 ? ", nav: " + string.Join(", ", screen.ScreenNavigations) : "";
                    lines.Add($"- {screen.ScreenName}: {screen.ElementCount} elements{nav}");
                }

                if (extraction.Screens.Count > MaxSuggestions)
                {
                    lines.Add($"_...and {extraction.Screens.Count - MaxSuggestions} more screens (list capped at {MaxSuggestions}; read one with detail='screen')_");
                }

                return string.Join("\n", lines);
            }

            case "orphans":
            {
                // Screens no other screen navigates to (zero inbound links). The legitimate start
                // screen also has no inbound link — the note flags it.
                var inbound = new HashSet<string>(StringComparer.Ordinal);
                foreach (var targets in extraction.NavigationMap.Values)
                {
                    inbound.UnionWith(targets);
                }

                var orphans = extraction.Screens.Where(s => !inbound.Contains(s.ScreenName)).ToList();
                if (orphans.Count == 0)
                {
                    return "No orphan screens — every screen is reachable from another.";
                }

                var lines = new List<string> { $"## Orphan screens (no inbound navigation): {orphans.Count}" };
                foreach (var screen in orphans)
                {
                    lines.Add($"- {screen.ScreenName} ({screen.ElementCount} elements)");
                }

                lines.Add("\n(These are never the target of a navigation — one may be the start screen, the rest are genuinely unreachable.)");
                return string.Join("\n", lines);
            }

            case "mermaid":
            {
                var root = string.IsNullOrEmpty(name) ? null : name.Trim();
                var rendered = MermaidNavigation(extraction, root is { Length: > 0 } ? root : null);
                return rendered ?? $"Screen '{name}' not found. Available screens (first {MaxSuggestions}): {AvailableScreens(extraction)}";
            }
        }

        // screen / tag require a name
        if (string.IsNullOrWhiteSpace(name))
        {
            return $"Error: detail '{normalized}' requires a screen or tag name (pass the 'name' argument).";
        }

        var target = name.Trim();

        if (normalized == "tag")
        {
            if (!extraction.PlcTagIndex.TryGetValue(target, out var info))
            {
                var lower = target.ToLowerInvariant();
                foreach (var pair in extraction.PlcTagIndex)
                {
                    if (pair.Key.ToLowerInvariant() == lower)
                    {
                        (info, target) = (pair.Value, pair.Key);
                        break;
                    }
                }
            }

            if (info is null)
            {
                return $"Tag '{target}' not found in plc_tag_index. Available (first {MaxSuggestions}): {AvailableTags(extraction)}";
            }

            return FormatHmiTag(target, info);
        }

        // normalized == "screen"
        {
            var screen = FindScreen(extraction, target);
            if (screen is null)
            {
                return $"Screen '{target}' not found. Available screens (first {MaxSuggestions}): {AvailableScreens(extraction)}";
            }

            return FormatScreen(screen);
        }
    }
}
