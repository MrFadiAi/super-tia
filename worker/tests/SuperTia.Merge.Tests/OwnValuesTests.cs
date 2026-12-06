using SuperTia.Merge.Config;
using SuperTia.Merge.Model;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Tests;

/// <summary>
/// Which objects seem to hold each PLC's own values, and so are proposed to be never written (design of 1 December
/// 2026, rule 3.3). The reading is of five platform PLCs.
/// </summary>
public class OwnValuesTests
{
    private static readonly string[] Cells = { "01A", "02A", "03A", "04A", "05A" };

    private static string Plc(string cell) => "PLF-" + cell + "-PLC";

    private static FamilyConfig Family() => new() { Name = "platform", PlcNamePattern = "^PLF", Protected = { "DB_PROTECTED" } };

    /// <summary>
    /// A reading of the five PLCs in a folder of its own under temp. Every line says which fixture an object has on
    /// which cells ( "01A,02B" ); "*" stands for every PLC, and a later line wins from an earlier one for its cells.
    /// </summary>
    private static string Reading(string temp, params (ObjectKind Kind, string Name, string Fixture, string Cells)[] lines)
    {
        var root = Path.Combine(temp, "snap");
        Directory.CreateDirectory(root);
        var specs = Cells.Select(cell => PlcSpec.Create(Plc(cell), "platform")).ToArray();
        foreach (var group in lines.GroupBy(l => (l.Kind, l.Name)))
        {
            var kind = group.Last().Kind;
            var name = group.Last().Name;
            for (var i = 0; i < Cells.Length; i++)
            {
                var line = group.LastOrDefault(l => l.Cells == "*" || l.Cells.Split(',').Contains(Cells[i]));
                if (line == default) continue;
                specs[i].Objects.Add((kind, "", name, line.Fixture));
            }
        }
        return SnapshotBuilder.Build(root, specs);
    }

    /// <summary>Gives an object a version of its own on every PLC: a copy of db_a with another digit before every start value.</summary>
    private static void OwnVersions(string root, string name)
    {
        var copies = Path.Combine(Path.GetDirectoryName(root)!, "copies");
        Directory.CreateDirectory(copies);
        for (var i = 0; i < Cells.Length; i++)
        {
            var path = SnapshotBuilder.Copy(copies, name + "-" + i + ".xml", Fixtures.File("db_a.xml"), text => text.Replace("<StartValue>", "<StartValue>" + (i + 1)));
            SnapshotBuilder.SetContent(root, Plc(Cells[i]), name, path);
        }
    }

    private static IReadOnlyList<string> ProposedOf(string root)
    {
        var proposed = OwnValues.Propose(Family(), Snapshot.Load(root));
        return proposed.Select(p => p.Name).ToList();
    }

    [Fact]
    public void An_object_with_a_version_of_its_own_on_every_PLC_is_proposed()
    {
        using var dir = new TempDir();
        var root = Reading(dir.Path, (ObjectKind.Block, "DB_OWN", "db_a.xml", "*"), (ObjectKind.Block, "FC_SAME", "stl_a.xml", "*"));
        OwnVersions(root, "DB_OWN");

        var proposed = OwnValues.Propose(Family(), Snapshot.Load(root));

        var own = Assert.Single(proposed);
        Assert.Equal("DB_OWN", own.Name);
        Assert.Equal(5, own.Versions);
        Assert.Equal(5, own.WithObject);
        Assert.Equal(5, own.Plcs);
    }
    [Fact]
    public void An_object_with_two_versions_is_not_proposed()
    {
        using var dir = new TempDir();
        var root = Reading(dir.Path, (ObjectKind.Block, "FC_TWO", "stl_a.xml", "*"), (ObjectKind.Block, "FC_TWO", "stl_b.xml", "05A"));

        Assert.Empty(ProposedOf(root));
    }

    [Fact]
    public void Of_three_versions_one_must_not_be_on_half_of_the_PLCs_or_more()
    {
        using var dir = new TempDir();
        // 3, 1 and 1: not proposed. 2, 2 and 1: proposed. On four PLCs 2, 1 and 1 is half: not proposed.
        var root = Reading(dir.Path,
            (ObjectKind.Block, "FC_MOSTLY_ONE", "scl_a.xml", "01A,02A,03A"), (ObjectKind.Block, "FC_MOSTLY_ONE", "stl_a.xml", "04A"), (ObjectKind.Block, "FC_MOSTLY_ONE", "stl_b.xml", "05A"),
            (ObjectKind.Block, "FC_HALF_HALF", "scl_a.xml", "01A,02A"), (ObjectKind.Block, "FC_HALF_HALF", "stl_a.xml", "03A,04A"), (ObjectKind.Block, "FC_HALF_HALF", "stl_b.xml", "05A"),
            (ObjectKind.Block, "FC_ON_HALF", "scl_a.xml", "01A,02A"), (ObjectKind.Block, "FC_ON_HALF", "stl_a.xml", "03A"), (ObjectKind.Block, "FC_ON_HALF", "stl_b.xml", "04A,05A"));
        SnapshotBuilder.SetStatus(root, Plc("05A"), "FC_ON_HALF", ExportStatus.Inconsistent, "inconsistent (not compiled)");

        Assert.Equal(new[] { "FC_HALF_HALF" }, ProposedOf(root));
    }

    [Fact]
    public void A_PLC_on_which_the_object_is_not_compiled_does_not_count()
    {
        using var dir = new TempDir();
        var root = Reading(dir.Path,
            (ObjectKind.Block, "FC_UNREADABLE", "scl_a.xml", "01A"), (ObjectKind.Block, "FC_UNREADABLE", "scl_b.xml", "02A"),
            (ObjectKind.Block, "FC_UNREADABLE", "stl_a.xml", "03A"), (ObjectKind.Block, "FC_UNREADABLE", "stl_b.xml", "04A,05A"));
        SnapshotBuilder.SetStatus(root, Plc("05A"), "FC_UNREADABLE", ExportStatus.Inconsistent, "inconsistent (not compiled)");

        var own = Assert.Single(OwnValues.Propose(Family(), Snapshot.Load(root)));

        Assert.Equal("FC_UNREADABLE", own.Name);
        Assert.Equal(4, own.Versions);
        Assert.Equal(4, own.WithObject);
        Assert.Equal(5, own.Plcs);
    }

    [Fact]
    public void Tags_and_constants_are_never_proposed()
    {
        using var dir = new TempDir();
        var root = Reading(dir.Path,
            (ObjectKind.TagTable, "Default tag table", "tags_a.xml", "01A"), (ObjectKind.TagTable, "Default tag table", "tags_b.xml", "02A"),
            (ObjectKind.TagTable, "Default tag table", "tags_algemeen.xml", "03A"), (ObjectKind.TagTable, "Default tag table", "tags_comments.xml", "04A"),
            (ObjectKind.TagTable, "Default tag table", "tags_other_t606.xml", "05A"));

        Assert.Empty(ProposedOf(root));
    }

    [Fact]
    public void A_protected_object_is_among_them_so_that_it_can_be_unticked_and_an_object_of_one_PLC_is_not()
    {
        using var dir = new TempDir();
        var root = Reading(dir.Path,
            (ObjectKind.Block, "DB_PROTECTED", "db_a.xml", "*"), (ObjectKind.Block, "FC_ONE", "stl_a.xml", "01A"));
        OwnVersions(root, "DB_PROTECTED");

        Assert.Equal(new[] { "DB_PROTECTED" }, ProposedOf(root));
    }

    [Fact]
    public void The_objects_of_a_group_are_listed_once_with_what_they_are_and_what_is_protected_first()
    {
        using var dir = new TempDir();
        var root = Reading(dir.Path,
            (ObjectKind.Block, "FC_TWO", "stl_a.xml", "*"), (ObjectKind.Block, "FC_TWO", "stl_b.xml", "05A"),
            (ObjectKind.Block, "DB_OWN", "db_a.xml", "*"), (ObjectKind.Block, "FB_SCL", "scl_a.xml", "*"),
            (ObjectKind.Type, "UDT_TEST", "udt_a.xml", "*"), (ObjectKind.TagTable, "Default tag table", "tags_a.xml", "*"));

        var objects = OwnValues.ObjectsOf(Family(), Snapshot.Load(root), name => name == "DB_OWN");

        Assert.Equal(new[] { "DB_OWN", "Default tag table", "FB_SCL", "FC_TWO", "UDT_TEST" }, objects.Select(o => o.Name));
        Assert.Equal(new[] { "GlobalDB 5", "Tag table", "SCL FB 20", "STL FC 10", "PLC data type" }, objects.Select(o => o.What));
    }

    [Fact]
    public void On_the_readings_of_the_project_it_proposes_exactly_DB_LIJN()
    {
        // The readings of the working project of 1 December 2026, in state\snapshots of this repository. They are not
        // in git: on another PC this test has nothing to check and passes.
        var readings = Path.Combine(Repo(), "state", "snapshots");
        Proposes(readings, "20261201-092804-414", "platform", "DB_LIJN");
        Proposes(readings, "20261201-092443-791", "carrousel");
        Proposes(readings, "20261130-143633-174", "platform", "DB_LIJN");
    }

    private static void Proposes(string readings, string reading, string family, params string[] expected)
    {
        var folder = Path.Combine(readings, reading);
        if (!File.Exists(Path.Combine(folder, Snapshot.InfoFileName))) return;
        var proposed = OwnValues.Propose(new FamilyConfig { Name = family, PlcNamePattern = ".*" }, Snapshot.Load(folder));
        Assert.Equal(expected, proposed.Select(p => p.Name).ToList());
    }

    private static string Repo()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "tiamerge.example.json"))) return folder.FullName;
        return AppContext.BaseDirectory;
    }
}
