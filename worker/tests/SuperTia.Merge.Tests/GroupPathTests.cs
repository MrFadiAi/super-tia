using SuperTia.Merge.Planning;
using Xunit;

namespace SuperTia.Merge.Tests;

/// <summary>
/// A group name can contain a "/" itself (the project has "AAN / AFVOER REGISTER"), and the path joins names with "/".
/// Splitting the path at every "/" made two new groups for such a name and put the copy of a block there (found on the
/// project copy). At every level the longest name made of the next parts is taken that the PLC has.
/// </summary>
public class GroupPathTests
{
    /// <summary>A tree of groups as TIA Portal has it: names are compared without letter case.</summary>
    private sealed class Group
    {
        public string Name { get; }
        public IReadOnlyList<Group> Children { get; }
        private readonly List<Group> _children = new();

        public Group(string name = "")
        {
            Name = name;
            Children = _children;
        }

        public Group Make(string name)
        {
            var group = new Group(name);
            _children.Add(group);
            return group;
        }

        public Group? At(string path, List<string> made) =>
            GroupPath.At(path, this, (group, name) => group.Find(name), (group, name) => group.Make(name),
                (parent, name) => made.Add(parent.Length == 0 ? name : parent + "/" + name));

        public Group? ByNames(IReadOnlyList<string> names, List<string> made) =>
            GroupPath.ByNames(names, this, (group, name) => group.Find(name), (group, name) => group.Make(name),
                (parent, name) => made.Add(parent.Length == 0 ? name : parent + "/" + name));

        private Group? Find(string name) => _children.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_group_whose_name_contains_a_slash_is_found_and_nothing_is_made()
    {
        var root = new Group();
        var registers = root.Make("AAN / AFVOER REGISTER");
        var stuks = registers.Make("STUKS REGISTREREN");
        var made = new List<string>();

        Assert.Same(stuks, root.At("AAN / AFVOER REGISTER/STUKS REGISTREREN", made));
        Assert.Empty(made);
    }

    [Fact]
    public void Ordinary_nested_groups_are_found_and_nothing_is_made()
    {
        var root = new Group();
        var c = root.Make("KETTING").Make("SUB").Make("C");
        var made = new List<string>();

        Assert.Same(c, root.At("KETTING/SUB/C", made));
        Assert.Same(root, root.At("", made));
        Assert.Same(root, root.At("/", made));
        Assert.Empty(made);
    }

    [Fact]
    public void The_longest_name_the_PLC_has_is_taken_and_letter_case_does_not_matter()
    {
        var root = new Group();
        var inSlash = root.Make("X / Y").Make("W");
        var inPlain = root.Make("x").Make("Z");
        var made = new List<string>();

        Assert.Same(inSlash, root.At("X / Y/W", made));
        Assert.Same(inPlain, root.At("X/Z", made));
        Assert.Empty(made);
    }

    [Fact]
    public void A_group_that_does_not_exist_is_made_where_the_path_says_it_belongs()
    {
        var root = new Group();
        var b = root.Make("A").Make("B");
        var made = new List<string>();

        var d = root.At("A/B/C/D", made);

        Assert.Equal("D", d!.Name);
        Assert.Equal(new[] { "A/B/C", "A/B/C/D" }, made);
        Assert.Equal("C", b.Children.Single().Name);
    }

    [Fact]
    public void From_a_path_alone_a_name_with_a_slash_that_the_PLC_does_not_have_is_made_part_by_part()
    {
        // A path cannot say whether "NIEUW / GROEP" is one group or two: as before, the parts are made one inside the
        // other. Where it matters (an object that is new on the target) the names are read on the PLC with the change.
        var root = new Group();
        var made = new List<string>();

        var group = root.At("NIEUW / GROEP", made);

        Assert.Equal("GROEP", group!.Name);
        Assert.Equal(new[] { "NIEUW", "NIEUW/GROEP" }, made);
    }

    [Fact]
    public void From_the_names_of_the_PLC_with_the_change_a_group_with_a_slash_is_made_as_one_group()
    {
        var root = new Group();
        var registers = root.Make("AAN / AFVOER REGISTER");
        var made = new List<string>();

        // The group exists: found, nothing made.
        Assert.Same(registers, root.ByNames(new[] { "AAN / AFVOER REGISTER" }, made));
        Assert.Empty(made);
        // It does not exist: made with that name, as one group; and what lies inside it is made inside it.
        var block = root.ByNames(new[] { "NIEUW / GROEP", "DAAR" }, made);
        Assert.Equal("DAAR", block!.Name);
        Assert.Equal(new[] { "NIEUW / GROEP", "NIEUW / GROEP/DAAR" }, made);
        Assert.Equal("NIEUW / GROEP", root.Children.Single(g => g.Name != "AAN / AFVOER REGISTER").Name);
        // No names: the root.
        Assert.Same(root, root.ByNames(Array.Empty<string>(), made));
    }
}
