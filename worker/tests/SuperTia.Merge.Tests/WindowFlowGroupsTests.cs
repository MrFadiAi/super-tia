using SuperTia.Merge.Config;
using SuperTia.Merge.Model;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Tests;

/// <summary>Part 4 of the course of the window: which PLC groups are read.</summary>
public partial class WindowFlowTests
{
    /// <summary>Settings of two PLC groups. Their state folder lies in the folder of the test, so nothing is written elsewhere.</summary>
    private static TiaMergeConfig Groups(string root) => new()
    {
        ProjectPath = Project,
        Families =
        {
            new FamilyConfig { Name = "platform", PlcNamePattern = "^PLF-\\d{2}[AB]-PLC$" },
            new FamilyConfig { Name = "carrousel", PlcNamePattern = "^PLF_\\d{2}[AB]_PLC_CARROUSEL$" }
        },
        ConfigFilePath = Path.Combine(root, "tiamerge.json")
    };

    /// <summary>Two platform PLCs and two carrousel PLCs, each with the same FC.</summary>
    private static string TwoGroups(string root) => SnapshotBuilder.Build(root,
        PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_ONE", "stl_a.xml")),
        PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_ONE", "stl_a.xml")),
        PlcSpec.Create("PLF_01A_PLC_CARROUSEL", "carrousel", (ObjectKind.Block, "", "FC_ONE", "stl_a.xml")),
        PlcSpec.Create("PLF_02A_PLC_CARROUSEL", "carrousel", (ObjectKind.Block, "", "FC_ONE", "stl_a.xml")));

    [Fact]
    public void Every_group_is_ticked_and_read_until_one_is_unticked()
    {
        using var dir = new TempDir();
        using var rig = new Rig(Groups(dir.Path), TwoGroups);

        rig.Flow.Search();
        Assert.Equal(new[] { "platform", "carrousel" }, rig.Flow.ReadChoices.Select(c => c.Name));
        Assert.All(rig.Flow.ReadChoices, c => Assert.True(c.Ticked));
        rig.Flow.Read();

        Assert.Equal("platform,carrousel", rig.Engine.ReadFamilies);
    }

    [Fact]
    public void An_unticked_group_is_not_read()
    {
        using var dir = new TempDir();
        using var rig = new Rig(Groups(dir.Path), TwoGroups);

        rig.Flow.TickFamily("CARROUSEL", false);
        rig.Flow.Search();
        rig.Flow.Read();

        Assert.Equal("platform", rig.Engine.ReadFamilies);
        Assert.False(rig.Flow.ReadChoices.Single(c => c.Name == "carrousel").Ticked);
    }

    [Fact]
    public void After_a_reading_every_group_says_how_many_PLCs_it_has()
    {
        using var dir = new TempDir();
        using var rig = new Rig(Groups(dir.Path), TwoGroups);
        Assert.All(rig.Flow.ReadChoices, c => Assert.Equal(0, c.Plcs));

        rig.Flow.Search();
        rig.Flow.Read();

        Assert.Equal(2, rig.Flow.ReadChoices.Single(c => c.Name == "platform").Plcs);
        Assert.Equal(2, rig.Flow.ReadChoices.Single(c => c.Name == "carrousel").Plcs);
    }

    [Fact]
    public void With_no_group_ticked_reading_is_switched_off_and_says_why()
    {
        using var dir = new TempDir();
        using var rig = new Rig(Groups(dir.Path), TwoGroups);

        rig.Flow.TickFamily("platform", false);
        rig.Flow.TickFamily("carrousel", false);
        rig.Flow.Search();
        rig.Flow.Read();

        Assert.Equal("Tick at least one group to read.", rig.Flow.ReadRefusal);
        Assert.Null(rig.Engine.ReadProject);
    }

    [Fact]
    public void Settings_without_groups_still_read_every_PLC_as_one_group()
    {
        // A project that was never given groups is read as one group: there is nothing to tick.
        using var dir = new TempDir();
        var config = new TiaMergeConfig { ProjectPath = Project, ConfigFilePath = Path.Combine(dir.Path, "tiamerge.json") };
        using var rig = new Rig(config, AllTheSame);

        rig.Flow.Search();

        Assert.Empty(rig.Flow.ReadChoices);
        Assert.Null(rig.Flow.ReadRefusal);
        rig.Flow.Read();
        Assert.Equal("", rig.Engine.ReadFamilies);
    }

    [Fact]
    public void The_ticks_are_kept_for_the_project()
    {
        using var dir = new TempDir();
        var config = Groups(dir.Path);
        using var rig = new Rig(config, TwoGroups);
        rig.Flow.TickFamily("carrousel", false);
        Assert.True(File.Exists(Path.Combine(config.ResolveStateDir(), WindowSettings.FileName)));

        // The window is started again with the same settings file.
        var again = new WindowFlow(rig.Engine, config, config.ResolveStateDir(), () => "20261127-000001");
        again.Pause = () => { };

        Assert.False(again.ReadChoices.Single(c => c.Name == "carrousel").Ticked);
        again.Search();
        again.Read();
        Assert.Equal("platform", rig.Engine.ReadFamilies);
    }

    [Fact]
    public void A_group_that_is_new_in_the_settings_is_ticked()
    {
        using var dir = new TempDir();
        var config = Groups(dir.Path);
        using var rig = new Rig(config, TwoGroups);
        rig.Flow.TickFamily("carrousel", false);
        config.Families.Add(new FamilyConfig { Name = "extra", PlcNamePattern = "^X" });

        Assert.True(rig.Flow.ReadChoices.Single(c => c.Name == "extra").Ticked);
    }

    [Fact]
    public void Ticking_a_group_drops_what_was_read()
    {
        using var dir = new TempDir();
        using var rig = new Rig(Groups(dir.Path), TwoGroups);
        rig.Flow.Search();
        rig.Flow.Read();
        Assert.NotNull(rig.Flow.ReadAt);

        rig.Flow.TickFamily("carrousel", false);

        Assert.Null(rig.Flow.ReadAt);
        Assert.Equal(WindowState.Start, rig.Flow.State);
        Assert.Equal("", rig.Flow.SnapshotDir);
    }

    [Fact]
    public void The_copy_kind_is_kept_for_the_project()
    {
        using var dir = new TempDir();
        using var rig = new Rig(Groups(dir.Path), TwoGroups);
        Assert.Equal(WindowSettings.CopyKinds.Plcs, rig.Flow.CopyKind);

        rig.Flow.SetCopyKind(WindowSettings.CopyKinds.Hmi);

        Assert.Equal(WindowSettings.CopyKinds.Hmi, WindowSettings.Load(Groups(dir.Path).ResolveStateDir()).CopyKind);
        Assert.Equal(WindowSettings.CopyKinds.Hmi, rig.Flow.CopyKind);
    }

    [Fact]
    public void Another_settings_file_brings_its_own_ticks()
    {
        using var dir = new TempDir();
        using var rig = new Rig(Groups(dir.Path), TwoGroups);
        rig.Flow.TickFamily("carrousel", false);
        var other = Groups(dir.Path);
        other.ConfigFilePath = Path.Combine(dir.Path, "other", "tiamerge.json");

        rig.Flow.UseSettings(other);

        Assert.All(rig.Flow.ReadChoices, c => Assert.True(c.Ticked));
    }
}
