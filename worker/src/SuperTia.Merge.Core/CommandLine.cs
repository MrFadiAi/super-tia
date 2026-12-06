using System.Text.RegularExpressions;

namespace SuperTia.Merge;

/// <summary>A parsed command line: one command, --options with values, --flags and positional words.</summary>
public sealed class CommandLine
{
    private readonly Dictionary<string, List<string>> _values = new(StringComparer.OrdinalIgnoreCase);

    private CommandLine() { }

    /// <summary>The command: the first word that is not an option, wherever it stands.</summary>
    public string Command { get; private set; } = "";

    /// <summary>The arguments as they were given, for the log.</summary>
    public IReadOnlyList<string> OriginalArguments { get; private set; } = Array.Empty<string>();
    public List<string> Positional { get; } = new();

    /// <summary>Every option name that was given, with a value or as a flag.</summary>
    public IEnumerable<string> Names => _values.Keys;

    /// <summary>Options that were given without a value.</summary>
    public HashSet<string> Flags { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The last value of the option, or null when the option was not given or had no value.</summary>
    public string? Option(string name) =>
        _values.TryGetValue(name, out var values) && values.Count > 0 ? values[values.Count - 1] : null;

    /// <summary>True when the option was given at all.</summary>
    public bool Flag(string name) => _values.ContainsKey(name);

    /// <summary>All values of all occurrences of the option, each split at commas, trimmed, without empty parts.</summary>
    public IReadOnlyList<string> OptionList(string name) =>
        (_values.TryGetValue(name, out var values) ? values : new List<string>())
            .SelectMany(v => v.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            .Select(v => v.Trim()).Where(v => v.Length > 0).ToList();

    /// <summary>
    /// The options among the given names that need a value but were given without one (a forgotten path, an
    /// empty variable in a .cmd file). The caller must treat them as a usage error instead of guessing.
    /// </summary>
    public IReadOnlyList<string> MissingValues(params string[] valueOptions) =>
        valueOptions.Where(Flags.Contains).ToList();

    /// <summary>Options that were given but are not allowed for the command, in the order of their first appearance.</summary>
    public IReadOnlyList<string> UnknownOptions(params string[] allowed) =>
        _values.Keys.Where(name => !allowed.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList();

    /// <summary>Throws a UsageException that lists everything that is wrong with the options of the command.</summary>
    public void Require(string[] flags, params string[] valueOptions)
    {
        var unknown = UnknownOptions(valueOptions.Concat(flags).Append("config").ToArray());
        if (unknown.Count > 0)
            throw new UsageException("Unknown option" + (unknown.Count > 1 ? "s" : "") + " " + string.Join(", ", unknown.Select(u => "--" + u))
                + ". Allowed: " + string.Join(", ", valueOptions.Append("config").Select(o => "--" + o)) + ".");
        var missing = MissingValues(valueOptions);
        if (missing.Count > 0)
            throw new UsageException("Option " + string.Join(" and ", missing.Select(m => "--" + m)) + " needs a value.");
    }

    public static CommandLine Parse(IEnumerable<string> args)
    {
        var result = new CommandLine { OriginalArguments = args.ToList() };
        var words = new List<string>();
        var list = args.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            var arg = list[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                words.Add(arg);
                continue;
            }
            var equal = arg.IndexOf('=');
            string name;
            string? value = null;
            if (equal > 2)
            {
                name = arg.Substring(2, equal - 2);
                value = arg.Substring(equal + 1);
            }
            else
            {
                name = arg.Substring(2);
                // A value never starts with "--"; what follows an option without "=" is its value, unless it is the command.
                if (i + 1 < list.Count && !list[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    value = list[i + 1];
                    i++;
                }
            }
            if (!result._values.TryGetValue(name, out var values))
                result._values[name] = values = new List<string>();
            if (value == null) result.Flags.Add(name);
            else values.Add(value);
        }
        if (words.Count > 0)
        {
            result.Command = words[0];
            result.Positional.AddRange(words.Skip(1));
        }
        return result;
    }
}
