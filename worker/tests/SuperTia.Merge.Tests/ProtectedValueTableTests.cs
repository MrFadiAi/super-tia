using SuperTia.Merge.Diff;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Tests;

public class ProtectedValueTableTests
{
    [Fact]
    public void Lists_only_the_values_that_differ_between_plcs()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "DB_LIJN", "db_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "DB_LIJN", "db_b.xml")),
            PlcSpec.Create("PLF-03A-PLC", "platform", (ObjectKind.Block, "", "DB_LIJN", "db_a.xml"))));

        var table = ProtectedValueTable.Build("DB_LIJN", snapshot, new[] { "PLF-01A-PLC", "PLF-02A-PLC", "PLF-03A-PLC" });

        Assert.Equal(new[] { "PLATFORM_NUMMER", "OPTIES.VISCON", "OPTIES.ROBOT" }, table.Columns);
        Assert.Equal("1", table.Cells["PLF-01A-PLC"]["PLATFORM_NUMMER"]);
        Assert.Equal("5", table.Cells["PLF-02A-PLC"]["PLATFORM_NUMMER"]);
        Assert.Equal("true", table.Cells["PLF-02A-PLC"]["OPTIES.VISCON"]);
        Assert.Equal("false", table.Cells["PLF-03A-PLC"]["OPTIES.VISCON"]);
        Assert.Equal("(not set)", table.Cells["PLF-01A-PLC"]["OPTIES.ROBOT"]);
    }
}
