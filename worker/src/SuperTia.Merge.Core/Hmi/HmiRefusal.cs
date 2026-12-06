namespace SuperTia.Merge.Hmi;

/// <summary>What the window says when it refuses to copy HMI tags because panels are not as they were read.</summary>
public static class HmiRefusal
{
    private const string ReadAgain = "Read the HMIs again and make a new plan. Nothing was written.";

    /// <summary>
    /// The refusal for the panels that changed since the reading. What changed is said in so many words for the
    /// first two panels; the rest are counted, because the red bar of the window has room for a few lines.
    /// </summary>
    public static string Stale(IReadOnlyList<(string Hmi, string What)> changed)
    {
        if (changed.Count == 0) return "";
        var text = string.Join("  ", changed.Take(2).Select(c => c.Hmi + " changed since the reading: " + c.What + "."));
        var rest = changed.Count - Math.Min(changed.Count, 2);
        if (rest > 0) text += "  And " + rest + (rest == 1 ? " panel" : " panels") + " more.";
        return text + " " + ReadAgain;
    }

    /// <summary>
    /// The reason in what TIA Portal says when it refuses something. It says what it was doing ("Error when
    /// calling method 'set_PlcTag' of type '...'") and, on the last line, why. The last line is what a person needs.
    /// </summary>
    public static string LastLine(string said)
    {
        var last = said.Replace("\r", "").Split('\n').Select(line => line.Trim())
            .LastOrDefault(line => line.Length > 0 && !line.StartsWith("at ", StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrEmpty(last)) return "";
        if (!last.EndsWith(".") && !last.EndsWith("!")) last += ".";
        return char.ToUpperInvariant(last[0]) + last.Substring(1);
    }
}
