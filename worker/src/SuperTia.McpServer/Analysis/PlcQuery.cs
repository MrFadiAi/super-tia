// Ported from the MIT-licensed Python host (dive-mcp-host, fork of
// OpenAgentPlatform/dive-mcp-host): dive_mcp_host/extraction/query.py
// ("Pure helpers to answer follow-up queries against a cached PlcExtraction").
// Output templates are byte-for-byte the Python ones (worker/docs/plc-analysis.md).

namespace SuperTia.McpServer.Analysis;

public static class PlcQuery
{
    /// <summary>Valid `detail` values of query_plc_blocks, in the order the Python error message lists them.</summary>
    public static readonly string[] ValidDetails =
    {
        "block", "calls", "callers", "tag", "call_tree", "summary", "dead_code", "search", "path", "mermaid", "cycles",
    };

    /// <summary>Cap reconstructed code shown for a single block to avoid flooding context.</summary>
    public const int MaxBlockCodeChars = 8000;

    /// <summary>Cap the number of available-name suggestions on a miss.</summary>
    public const int MaxSuggestions = 50;

    /// <summary>Matching lines shown per block by detail='search'.</summary>
    public const int MaxSearchLinesPerBlock = 10;

    private static readonly string[] EntryOnlyTypes = { "OB", "DB", "IDB" };

    /// <summary>Find a block by name, exact match first then case-insensitive (Python: _find_block).</summary>
    public static BlockResult? FindBlock(PlcExtraction extraction, string name)
    {
        foreach (var block in extraction.Blocks)
        {
            if (block.BlockName == name)
            {
                return block;
            }
        }

        var nameLower = name.ToLowerInvariant();
        foreach (var block in extraction.Blocks)
        {
            if (block.BlockName.ToLowerInvariant() == nameLower)
            {
                return block;
            }
        }

        return null;
    }

    /// <summary>Best reconstructed source for a block: top-level code, else joined networks (Python: _block_code).</summary>
    public static string BlockCode(BlockResult block)
    {
        if (block.Code.Length > 0 && block.Code.Trim().Length > 0)
        {
            return block.Code.Trim();
        }

        var parts = new List<string>();
        for (var idx = 0; idx < block.Networks.Count; idx++)
        {
            var net = block.Networks[idx];
            var seg = new List<string>();
            if (net.Title.Length > 0)
            {
                seg.Add("// Network " + (idx + 1) + ": " + net.Title);
            }

            if (net.Code.Length > 0 && net.Code.Trim().Length > 0)
            {
                seg.Add(net.Code.Trim());
            }

            if (seg.Count > 0)
            {
                parts.Add(string.Join("\n", seg));
            }
        }

        return string.Join("\n\n", parts);
    }

    /// <summary>Render non-empty interface sections (IN/OUT/IN_OUT/STAT/TEMP/CONST), at most 50 members each.</summary>
    private static List<string> InterfaceLines(BlockInterface iface)
    {
        var output = new List<string>();
        foreach (var (label, members) in new[]
                 {
                     ("IN", iface.Inputs),
                     ("OUT", iface.Outputs),
                     ("IN_OUT", iface.Inouts),
                     ("STAT", iface.Statics),
                     ("TEMP", iface.Temps),
                     ("CONST", iface.Constants),
                 })
        {
            if (members.Count == 0)
            {
                continue;
            }

            output.Add("  " + label + ":");
            foreach (var member in members.Take(50))
            {
                var dtype = member.DataType.Length > 0 ? " : " + member.DataType : "";
                var comment = member.Comment.Length > 0 ? "  // " + member.Comment : "";
                output.Add("    " + member.Name + dtype + comment);
            }

            if (members.Count > 50)
            {
                output.Add("    ... (+" + (members.Count - 50) + " more members)");
            }
        }

        return output;
    }

    /// <summary>First 50 block names, comma separated (Python: _available_blocks).</summary>
    public static string AvailableBlocks(PlcExtraction extraction)
    {
        var names = extraction.Blocks.Take(MaxSuggestions).Select(b => b.BlockName).ToList();
        return names.Count > 0 ? string.Join(", ", names) : "none";
    }

    /// <summary>First 50 sorted tag_xref names, comma separated (Python: _available_tags).</summary>
    public static string AvailableTags(PlcExtraction extraction)
    {
        var names = extraction.TagXref.Keys.OrderBy(k => k, StringComparer.Ordinal).Take(MaxSuggestions).ToList();
        return names.Count > 0 ? string.Join(", ", names) : "none";
    }

    /// <summary>Cut text at a length without splitting a surrogate pair (Python's str[:n] cuts code points).</summary>
    internal static string Cut(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        var cut = max;
        if (cut > 0 && char.IsLowSurrogate(text[cut]))
        {
            cut--;
        }

        return text.Substring(0, cut);
    }

    private static List<string> SplitLines(string text)
    {
        var lines = new List<string>();
        foreach (var line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            lines.Add(line);
        }

        return lines;
    }

    /// <summary>Render a tag's usage from its tag_xref entry (Python: _format_tag_usage).</summary>
    public static string FormatTagUsage(string name, TagUsage info)
    {
        var lines = new List<string> { "## Tag usage: " + name };

        var usedIn = info.UsedIn;
        lines.Add($"**Used in ({usedIn.Count}):** {(usedIn.Count > 0 ? string.Join(", ", usedIn) : "(none)")}");

        // Python: info.get("plc_tag_address") or info.get("plc_tag") or info.get("address")
        var address = info.PlcTagAddress;
        if (address.Length == 0)
        {
            address = info.Extra.GetValueOrDefault("plc_tag") ?? "";
        }

        if (address.Length == 0)
        {
            address = info.Extra.GetValueOrDefault("address") ?? "";
        }

        if (address.Length > 0)
        {
            lines.Add("**Address:** " + address);
        }

        if (info.DataType.Length > 0)
        {
            lines.Add("**Data type:** " + info.DataType);
        }

        if (info.Connection.Length > 0)
        {
            lines.Add("**Connection:** " + info.Connection);
        }

        var alreadyRendered = new HashSet<string>(StringComparer.Ordinal) { "used_in", "used_in_screens", "plc_tag_address", "plc_tag", "address", "data_type", "connection" };
        foreach (var pair in info.Extra)
        {
            if (!alreadyRendered.Contains(pair.Key))
            {
                lines.Add("- " + pair.Key + ": " + pair.Value);
            }
        }

        return string.Join("\n", lines);
    }

    // ------------------------------------------------------------------ mermaid

    /// <summary>Breadth-first walk from the starts over the graph's edges: the visited node set (capped)
    /// and every edge seen on the way. Shared by the PLC call graph and the HMI navigation graph.</summary>
    internal static (HashSet<string> Nodes, List<(string Src, string Dst)> Edges) WalkGraph(
        IReadOnlyDictionary<string, List<string>> graph, IReadOnlyList<string> starts, int maxNodes)
    {
        var nodes = new HashSet<string>(StringComparer.Ordinal);
        nodes.UnionWith(starts);
        var edges = new List<(string, string)>();
        var queue = new Queue<string>(starts);
        while (queue.Count > 0 && nodes.Count < maxNodes)
        {
            var current = queue.Dequeue();
            if (!graph.TryGetValue(current, out var targets))
            {
                continue;
            }

            foreach (var target in targets)
            {
                edges.Add((current, target));
                if (!nodes.Contains(target) && nodes.Count < maxNodes)
                {
                    nodes.Add(target);
                    queue.Enqueue(target);
                }
            }
        }

        return (nodes, edges);
    }

    /// <summary>Render nodes and edges as a Mermaid flowchart: ids n0, n1, ... by sorted name, names only
    /// inside the quotes (Python: the tail of _mermaid_call_graph / _mermaid_navigation).</summary>
    internal static string RenderMermaid(HashSet<string> nodes, List<(string Src, string Dst)> edges)
    {
        var sorted = nodes.OrderBy(n => n, StringComparer.Ordinal).ToList();
        var idFor = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < sorted.Count; i++)
        {
            idFor[sorted[i]] = "n" + i;
        }

        var lines = new List<string> { "```mermaid", "graph TD" };
        foreach (var name in sorted)
        {
            lines.Add($"    {idFor[name]}[\"{name}\"]");
        }

        foreach (var (src, dst) in edges)
        {
            if (idFor.ContainsKey(src) && idFor.ContainsKey(dst))
            {
                lines.Add($"    {idFor[src]} --> {idFor[dst]}");
            }
        }

        lines.Add("```");
        return string.Join("\n", lines);
    }

    /// <summary>Render the call graph (or the sub-tree from <paramref name="root"/>) as a Mermaid flowchart
    /// (Python: _mermaid_call_graph). Null when a root is given but not found.</summary>
    public static string? MermaidCallGraph(PlcExtraction extraction, string? root = null, int maxNodes = 60)
    {
        List<string> starts;
        if (!string.IsNullOrEmpty(root))
        {
            var block = FindBlock(extraction, root);
            if (block is null)
            {
                return null;
            }

            starts = new List<string> { block.BlockName };
        }
        else
        {
            starts = extraction.Blocks.Where(b => b.BlockType == "OB").Select(b => b.BlockName).ToList();
            if (starts.Count == 0)
            {
                starts = extraction.Blocks.Take(5).Select(b => b.BlockName).ToList();
            }
        }

        var (nodes, edges) = WalkGraph(extraction.CallTree, starts, maxNodes);
        return RenderMermaid(nodes, edges);
    }

    // ------------------------------------------------------------------ cycles

    /// <summary>Strongly-connected components of a directed graph (Tarjan, iterative). Each SCC is a list
    /// of node names in traversal order (Python: _tarjan_scc).</summary>
    public static List<List<string>> TarjanScc(IReadOnlyDictionary<string, List<string>> graph)
    {
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        var low = new Dictionary<string, int>(StringComparer.Ordinal);
        var onStack = new Dictionary<string, bool>(StringComparer.Ordinal);
        var stack = new List<string>();
        var counter = 0;
        var sccs = new List<List<string>>();

        foreach (var root in graph.Keys)
        {
            if (index.ContainsKey(root))
            {
                continue;
            }

            index[root] = counter;
            low[root] = counter;
            counter++;
            stack.Add(root);
            onStack[root] = true;

            // The work stack holds (node, successor-iterator) so a node's successors resume where they
            // left off after a child subtree completes.
            var work = new List<(string Node, IEnumerator<string> Succ)>();
            work.Add((root, Successors(graph, root).GetEnumerator()));
            while (work.Count > 0)
            {
                var top = work.Count - 1;
                var node = work[top].Node;
                var successors = work[top].Succ;
                var descended = false;
                while (successors.MoveNext())
                {
                    var w = successors.Current;
                    if (!index.ContainsKey(w))
                    {
                        index[w] = counter;
                        low[w] = counter;
                        counter++;
                        stack.Add(w);
                        onStack[w] = true;
                        work.Add((w, Successors(graph, w).GetEnumerator()));
                        descended = true;
                        break;
                    }

                    if (onStack.GetValueOrDefault(w))
                    {
                        low[node] = Math.Min(low[node], index[w]);
                    }
                }

                if (descended)
                {
                    continue;
                }

                // All successors processed — pop this node's SCC if it is a root.
                if (low[node] == index[node])
                {
                    var comp = new List<string>();
                    while (true)
                    {
                        var w = stack[^1];
                        stack.RemoveAt(stack.Count - 1);
                        onStack[w] = false;
                        comp.Add(w);
                        if (w == node)
                        {
                            break;
                        }
                    }

                    sccs.Add(comp);
                }

                work.RemoveAt(top);
                if (work.Count > 0)
                {
                    var parent = work[^1].Node;
                    low[parent] = Math.Min(low[parent], low[node]);
                }
            }
        }

        return sccs;
    }

    private static IEnumerable<string> Successors(IReadOnlyDictionary<string, List<string>> graph, string node)
        => graph.TryGetValue(node, out var list) ? list : Enumerable.Empty<string>();

    /// <summary>Detect recursion in the call graph: (mutually-recursive groups sorted, self-recursive blocks sorted).
    /// Calls to names that are not blocks of the extraction are ignored (Python: _find_call_cycles).</summary>
    public static (List<List<string>> Groups, List<string> SelfLoops) FindCallCycles(PlcExtraction extraction)
    {
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in extraction.Blocks)
        {
            known.Add(b.BlockName);
        }

        var graph = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var block in extraction.Blocks)
        {
            var callees = extraction.CallTree.TryGetValue(block.BlockName, out var fromTree) && fromTree.Count > 0
                ? fromTree
                : block.Calls;
            graph[block.BlockName] = callees.Where(c => known.Contains(c)).ToList();
        }

        var sccs = TarjanScc(graph);
        var groups = sccs.Where(s => s.Count >= 2)
            .Select(s => s.OrderBy(n => n, StringComparer.Ordinal).ToList())
            .ToList();
        groups.Sort(CompareNameLists);

        var selfLoops = graph.Where(pair => pair.Value.Contains(pair.Key)).Select(pair => pair.Key)
            .OrderBy(n => n, StringComparer.Ordinal).ToList();
        return (groups, selfLoops);
    }

    private static int CompareNameLists(List<string> a, List<string> b)
    {
        var count = Math.Min(a.Count, b.Count);
        for (var i = 0; i < count; i++)
        {
            var cmp = string.CompareOrdinal(a[i], b[i]);
            if (cmp != 0)
            {
                return cmp;
            }
        }

        return a.Count.CompareTo(b.Count);
    }

    // ------------------------------------------------------------------ the query

    /// <summary>Format one follow-up query against a PLC extraction (Python: format_plc_query). Never
    /// throws — unknown detail, missing name and not-found all return a clean message.</summary>
    /// <param name="extraction">The cached PLC extraction.</param>
    /// <param name="detail">One of <see cref="ValidDetails"/> (trimmed, case-insensitive).</param>
    /// <param name="name">Block name, tag name, search term or Mermaid root — depending on detail.</param>
    public static string FormatPlcQuery(PlcExtraction extraction, string? detail, string? name = null)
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
                    "## PLC extraction summary",
                    $"Blocks: {s.TotalBlocks} ({s.FbCount} FB, {s.FcCount} FC, {s.ObCount} OB, {s.DbCount} DB, {s.IdbCount} IDB)",
                    $"Languages: {s.SclCount} SCL, {s.StlCount} STL",
                    $"Calls: {s.TotalCalls} | Tag refs: {s.UniqueTagRefs} unique ({s.TotalTagRefs} total) | PLC tags loaded: {s.PlcTagsLoaded}",
                });
            }

            case "call_tree":
            {
                if (extraction.CallTree.Count == 0)
                {
                    return "No call tree recorded in this extraction.";
                }

                var lines = new List<string> { "## Call tree (caller -> callees)" };
                foreach (var caller in extraction.CallTree.Keys.OrderBy(k => k, StringComparer.Ordinal))
                {
                    var callees = extraction.CallTree[caller];
                    lines.Add($"- {caller} -> {(callees.Count > 0 ? string.Join(", ", callees) : "(none)")}");
                }

                return string.Join("\n", lines);
            }

            case "dead_code":
            {
                // FB/FC blocks with zero callers are dead-code candidates. OBs are entry points
                // (called by the PLC scan, not user code) and DBs/IDBs are data, so both are excluded.
                var dead = extraction.Blocks
                    .Where(b => !EntryOnlyTypes.Contains(b.BlockType)
                                && (!extraction.CalledBy.TryGetValue(b.BlockName, out var callers) || callers.Count == 0))
                    .ToList();
                if (dead.Count == 0)
                {
                    return "No unused FB/FC blocks found — every FB/FC is called somewhere.";
                }

                var lines = new List<string> { $"## Unused blocks (dead-code candidates): {dead.Count}" };
                foreach (var block in dead)
                {
                    lines.Add($"- {block.BlockName} ({block.BlockType} {block.BlockNumber}, {block.ProgrammingLanguage})");
                }

                lines.Add("\n(OBs are entry points and DBs/IDBs are data — both excluded.)");
                return string.Join("\n", lines);
            }

            case "search":
            {
                // 'name' is the free-text search term — grep reconstructed code across all blocks.
                if (string.IsNullOrWhiteSpace(name))
                {
                    return "Error: detail 'search' requires a search term (pass 'name').";
                }

                var needle = name.Trim().ToLowerInvariant();
                var matches = new List<(BlockResult Block, List<string> HitLines)>();
                foreach (var block in extraction.Blocks)
                {
                    var code = BlockCode(block);
                    if (code.Length == 0)
                    {
                        continue;
                    }

                    var hitLines = SplitLines(code).Where(ln => ln.ToLowerInvariant().Contains(needle)).ToList();
                    if (hitLines.Count > 0)
                    {
                        matches.Add((block, hitLines));
                    }
                }

                if (matches.Count == 0)
                {
                    return $"No blocks match '{name}'.";
                }

                var lines = new List<string> { $"## Code search '{name}': {matches.Count} block(s)" };
                foreach (var (block, hitLines) in matches)
                {
                    lines.Add($"- **{block.BlockName}** ({block.BlockType} {block.BlockNumber})");
                    foreach (var hit in hitLines.Take(MaxSearchLinesPerBlock))
                    {
                        lines.Add("    " + hit.Trim());
                    }
                }

                return string.Join("\n", lines);
            }

            case "mermaid":
            {
                var root = string.IsNullOrEmpty(name) ? null : name.Trim();
                var rendered = MermaidCallGraph(extraction, root is { Length: > 0 } ? root : null);
                return rendered ?? $"Block '{name}' not found. Available blocks (first {MaxSuggestions}): {AvailableBlocks(extraction)}";
            }

            case "cycles":
            {
                var (groups, selfLoops) = FindCallCycles(extraction);
                if (groups.Count == 0 && selfLoops.Count == 0)
                {
                    return "No call cycles found — the call graph is acyclic (no mutual recursion).";
                }

                var lines = new List<string>();
                if (groups.Count > 0)
                {
                    lines.Add($"## Call cycles (mutually-recursive block groups): {groups.Count}");
                    foreach (var group in groups)
                    {
                        lines.Add("- " + string.Join(" <-> ", group));
                    }
                }

                if (selfLoops.Count > 0)
                {
                    lines.Add($"## Self-recursive blocks (call themselves): {selfLoops.Count}");
                    lines.Add(string.Join(", ", selfLoops));
                }

                lines.Add("\n(Cyclic FB/FC calls are a PLC anti-pattern — they can cause scan-time issues or are rejected by the compiler. Review these.)");
                return string.Join("\n", lines);
            }
        }

        // block / calls / callers / tag / path all require a name
        if (string.IsNullOrWhiteSpace(name))
        {
            return $"Error: detail '{normalized}' requires a block or tag name (pass the 'name' argument).";
        }

        var target = name.Trim();
        var notFound = $"Block '{target}' not found. Available blocks (first {MaxSuggestions}): {AvailableBlocks(extraction)}";

        if (normalized == "tag")
        {
            if (!extraction.TagXref.TryGetValue(target, out var info))
            {
                var lower = target.ToLowerInvariant();
                foreach (var pair in extraction.TagXref)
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
                return $"Tag '{target}' not found in tag_xref. Available (first {MaxSuggestions}): {AvailableTags(extraction)} - if you are after a hard-coded hardware identifier (an HW_LADDR-style literal), try list_system_constants to name it and search_code to find its uses.";
            }

            return FormatTagUsage(target, info);
        }

        if (normalized == "path")
        {
            // Trace a call chain from a no-caller entry point (an OB) down to the target by walking
            // called_by upward (BFS, shortest path). Cycle-safe via a visited set.
            var block = FindBlock(extraction, target);
            if (block is null)
            {
                return notFound;
            }

            var start = block.BlockName;
            var queue = new Queue<List<string>>();
            queue.Enqueue(new List<string> { start });
            var visited = new HashSet<string>(StringComparer.Ordinal) { start };
            List<string>? found = null;
            while (queue.Count > 0)
            {
                var path = queue.Dequeue();
                var callers = extraction.CalledBy.TryGetValue(path[^1], out var c) ? c : new List<string>();
                if (callers.Count == 0)
                {
                    found = path;
                    break;
                }

                foreach (var caller in callers)
                {
                    if (visited.Add(caller))
                    {
                        var next = new List<string>(path) { caller };
                        queue.Enqueue(next);
                    }
                }
            }

            if (found is null)
            {
                return $"No entry-point path to {start} found (cycle or no OB root).";
            }

            var chain = string.Join(" -> ", Enumerable.Reverse(found));
            return $"## Call path to {start} ({found.Count} block(s))\n{chain}";
        }

        // block / calls / callers all key off a block
        {
            var block = FindBlock(extraction, target);
            if (block is null)
            {
                return notFound;
            }

            if (normalized == "calls")
            {
                var callees = extraction.CallTree.TryGetValue(block.BlockName, out var fromTree) && fromTree.Count > 0 ? fromTree : block.Calls;
                var joined = callees.Count > 0 ? string.Join(", ", callees) : "(none)";
                return $"{block.BlockName} calls: {joined}";
            }

            if (normalized == "callers")
            {
                var callers = extraction.CalledBy.TryGetValue(block.BlockName, out var c) ? c : new List<string>();
                var joined = callers.Count > 0 ? string.Join(", ", callers) : "(nobody / top-level)";
                return $"{block.BlockName} is called by: {joined}";
            }

            // normalized == "block"
            var lines = new List<string> { $"## {block.BlockName} ({block.BlockType} {block.BlockNumber}, {block.ProgrammingLanguage})" };
            if (block.BlockTitle.Length > 0)
            {
                lines.Add("**Title:** " + block.BlockTitle);
            }

            if (block.Comment.Length > 0)
            {
                lines.Add("**Comment:** " + block.Comment);
            }

            var iface = InterfaceLines(block.Interface);
            if (iface.Count > 0)
            {
                lines.Add("**Interface:**");
                lines.AddRange(iface);
            }

            var code = BlockCode(block);
            if (code.Length > 0)
            {
                if (code.Length > MaxBlockCodeChars)
                {
                    code = Cut(code, MaxBlockCodeChars) + "\n... (truncated)";
                }

                lines.Add("**Code:**");
                lines.Add("```\n" + code + "\n```");
            }
            else
            {
                lines.Add("**Code:** (none reconstructed)");
            }

            if (block.Calls.Count > 0)
            {
                lines.Add("**Calls:** " + string.Join(", ", block.Calls));
            }

            return string.Join("\n", lines);
        }
    }
}
