namespace SuperTia.Merge.Planning;

/// <summary>
/// Finds the groups of a PLC. A group name can contain a "/" itself (the project has "AAN / AFVOER REGISTER"), and a
/// path joins names with "/": so a path cannot simply be split at every "/". (Splitting at every "/" made two new
/// groups, "AAN" and "AFVOER REGISTER", for a block that lives in "AAN / AFVOER REGISTER", and the copy was put there.)
/// <see cref="ByNames{T}"/> is used when the groups are known on the PLC with the change (an object that is new on
/// the target), <see cref="At{T}"/> when only the path is known.
/// </summary>
public static class GroupPath
{
    /// <summary>
    /// The group with these names, the outermost first, starting at root. The names are read on the PLC with the
    /// change, where the groups are known: so "AAN / AFVOER REGISTER" stays one group, also when it has to be made
    /// on the target. find gives the child group with that exact name, or null; create makes a child group with that
    /// name; created is told of every group that had to be made, with the path of its parent.
    /// </summary>
    public static T ByNames<T>(IReadOnlyList<string> names, T root, Func<T, string, T?> find, Func<T, string, T> create, Action<string, string> created) where T : class
    {
        var group = root;
        var walked = "";
        foreach (var name in names)
        {
            var next = find(group, name);
            if (next == null)
            {
                next = create(group, name);
                created(walked, name);
            }
            walked = walked.Length == 0 ? name : walked + "/" + name;
            group = next;
        }
        return group;
    }

    /// <summary>
    /// The group at a path of names joined with "/", starting at root, when the real groups are not known: at every
    /// level the longest name made of the next parts is taken that the group has, and only a name it does not have at
    /// all is made, part by part (so a group that has to be made and has a "/" in its name becomes two groups: use
    /// <see cref="ByNames{T}"/> where the PLC with the change can be asked). find gives the child group with that exact
    /// name, or null; create makes a child group with that name; created is told of every group that had to be made,
    /// with the path of its parent.
    /// </summary>
    public static T At<T>(string path, T root, Func<T, string, T?> find, Func<T, string, T> create, Action<string, string> created) where T : class
    {
        var parts = path.Split('/');
        var group = root;
        var walked = "";
        var index = 0;
        while (index < parts.Length)
        {
            // A slash at the start, at the end or twice in a row gives an empty part.
            if (parts[index].Trim().Length == 0)
            {
                index++;
                continue;
            }
            var parent = walked;
            T? next = null;
            var count = parts.Length - index;
            for (; count >= 1; count--)
            {
                next = find(group, string.Join("/", parts.Skip(index).Take(count)));
                if (next != null) break;
            }
            var name = parts[index].Trim();
            if (next == null)
            {
                count = 1;
                next = create(group, name);
                created(parent, name);
            }
            else name = string.Join("/", parts.Skip(index).Take(count));
            walked = walked.Length == 0 ? name : walked + "/" + name;
            index += count;
            group = next;
        }
        return group;
    }
}
