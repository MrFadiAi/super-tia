using SuperTia.Merge;
using SuperTia.Merge.Config;

namespace SuperTia.Merge.Tests;

public class ConfigTests
{
    [Fact]
    public void Loads_families_and_resolves_names()
    {
        using var dir = new TempDir();
        var path = System.IO.Path.Combine(dir.Path, "tiamerge.json");
        File.WriteAllText(path,
            "{\"projectPath\":\"D:\\\\p\\\\x.ap18\",\"stateDir\":\"state\",\"families\":[" +
            "{\"name\":\"platform\",\"plcNamePattern\":\"^PLF-\\\\d{2}[AB]-PLC$\",\"protected\":[\"DB_LIJN\"],\"exclude\":[]}," +
            "{\"name\":\"carrousel\",\"plcNamePattern\":\"CARROUSEL$\"}]}");

        var config = TiaMergeConfig.Load(path);

        Assert.Equal(@"D:\p\x.ap18", config.ProjectPath);
        Assert.Equal("platform", config.FamilyOf("PLF-02A-PLC"));
        Assert.Equal("carrousel", config.FamilyOf("PLF_02A_PLC_CARROUSEL"));
        Assert.Equal("", config.FamilyOf("PLC_1"));
        Assert.True(config.GetFamily("platform")!.IsProtected("db_lijn"));
        Assert.False(config.GetFamily("platform")!.IsProtected("FC_X"));
        Assert.Equal(System.IO.Path.Combine(dir.Path, "state"), config.ResolveStateDir());
    }

    [Fact]
    public void Save_and_load_round_trip()
    {
        using var dir = new TempDir();
        var path = System.IO.Path.Combine(dir.Path, "tiamerge.json");
        var config = new TiaMergeConfig
        {
            ProjectPath = @"D:\p\x.ap18",
            Families = { new FamilyConfig { Name = "platform", PlcNamePattern = "^PLF", Protected = { "DB_LIJN" } } }
        };

        config.Save(path);
        var loaded = TiaMergeConfig.Load(path);

        Assert.Equal(config.ProjectPath, loaded.ProjectPath);
        Assert.Single(loaded.Families);
        Assert.Equal("^PLF", loaded.Families[0].PlcNamePattern);
        Assert.Contains("DB_LIJN", File.ReadAllText(path));
    }

    [Fact]
    public void Rejects_a_family_without_pattern()
    {
        using var dir = new TempDir();
        var path = System.IO.Path.Combine(dir.Path, "tiamerge.json");
        File.WriteAllText(path, "{\"families\":[{\"name\":\"x\"}]}");

        Assert.Throws<ConfigException>(() => TiaMergeConfig.Load(path));
    }

    [Fact]
    public void Rejects_an_invalid_pattern()
    {
        using var dir = new TempDir();
        var path = System.IO.Path.Combine(dir.Path, "tiamerge.json");
        File.WriteAllText(path, "{\"families\":[{\"name\":\"x\",\"plcNamePattern\":\"(\"}]}");

        Assert.Throws<ConfigException>(() => TiaMergeConfig.Load(path));
    }

    [Fact]
    public void Every_character_is_allowed_in_a_protected_or_excluded_name()
    {
        // TIA Portal allows ( ) [ ] | . and more in object names; in a glob they are literal characters.
        using var dir = new TempDir();
        var path = System.IO.Path.Combine(dir.Path, "tiamerge.json");
        File.WriteAllText(path, "{\"families\":[{\"name\":\"x\",\"plcNamePattern\":\"^PLF\",\"protected\":[\"[\"],\"exclude\":[\"*\"],\"sync\":null}]}");

        var config = TiaMergeConfig.Load(path);

        Assert.True(config.Families[0].IsProtected("["));
        Assert.False(config.Families[0].IsProtected("x"));
        Assert.True(config.Families[0].IsExcluded("anything"));
        Assert.NotNull(config.Sync);
    }

    [Fact]
    public void A_parenthesis_in_a_protected_name_still_protects_that_name()
    {
        var config = new TiaMergeConfig
        {
            Families = { new FamilyConfig { Name = "platform", PlcNamePattern = "^PLF", Protected = { "DB_LIJN (1)" } } }
        };

        config.Validate();

        Assert.True(config.Families[0].IsProtected("db_lijn (1)"));
        Assert.False(config.Families[0].IsProtected("DB_LIJN 1"));
    }

    [Fact]
    public void Save_writes_only_the_configuration_not_internal_fields()
    {
        using var dir = new TempDir();
        var path = System.IO.Path.Combine(dir.Path, "tiamerge.json");
        var config = new TiaMergeConfig { ProjectPath = @"D:\p\x.ap18" };
        config.Families.Add(new FamilyConfig { Name = "platform", PlcNamePattern = "^PLF" });

        config.Save(path);

        Assert.DoesNotContain("configFilePath", File.ReadAllText(path));
        Assert.Single(TiaMergeConfig.Load(path).Families);
    }
}
