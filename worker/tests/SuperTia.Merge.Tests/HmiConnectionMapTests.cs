using SuperTia.Merge.Hmi;

namespace SuperTia.Merge.Tests;

public class HmiConnectionMapTests
{
    [Fact]
    public void The_same_name_is_taken_first()
    {
        var source = new HmiInfo { Name = "SOURCE" };
        source.Connections.Add(new HmiConnectionInfo { Name = "PLC_1", Partner = "PLC_A" });
        source.Connections.Add(new HmiConnectionInfo { Name = "Other", Partner = "PLC_X" });
        var target = new HmiInfo { Name = "TARGET" };
        target.Connections.Add(new HmiConnectionInfo { Name = "Other", Partner = "PLC_SOMETHING_ELSE" });
        target.Connections.Add(new HmiConnectionInfo { Name = "PLC_1", Partner = "PLC_B" });

        var map = HmiConnectionMap.Between(source, target);

        Assert.Equal("PLC_1", map.For("PLC_1"));
        Assert.Equal("Other", map.For("Other"));
        Assert.Empty(map.Unmatched);
    }

    [Fact]
    public void The_partner_apart_from_the_cell_code_is_taken_next()
    {
        var map = HmiConnectionMap.Between(HmiTestData.Panel("01A"), HmiTestData.Panel("03B"));

        Assert.Equal("HMI_PLF_03B_MTP700", map.For("HMI_PLF_01A_MTP700"));
        Assert.Equal("HMI_PLF_03B CARROU_MTP", map.For("HMI_PLF_01A CARROU_MTP"));
        Assert.Empty(map.Unmatched);
    }

    [Fact]
    public void One_left_on_both_sides_is_taken_last()
    {
        var source = HmiTestData.Panel("01A");
        source.Connections[1].Partner = "PLF_01A_SOMETHING_ELSE";
        var target = HmiTestData.Panel("03B");
        target.Connections[1].Partner = "PLF_03B_QUITE_ANOTHER";

        var map = HmiConnectionMap.Between(source, target);

        Assert.Equal("HMI_PLF_03B_MTP700", map.For("HMI_PLF_01A_MTP700"));
        Assert.Equal("HMI_PLF_03B CARROU_MTP", map.For("HMI_PLF_01A CARROU_MTP"));
    }

    [Fact]
    public void A_connection_with_no_match_stays_unmatched()
    {
        var source = HmiTestData.Panel("01A");
        source.Connections.Add(new HmiConnectionInfo { Name = "HMI_THIRD", Partner = "PLC_THIRD" });

        var map = HmiConnectionMap.Between(source, HmiTestData.Panel("03B"));

        Assert.Null(map.For("HMI_THIRD"));
        Assert.Equal(new[] { "HMI_THIRD" }, map.Unmatched);
        Assert.Equal("HMI_PLF_03B_MTP700", map.For("HMI_PLF_01A_MTP700"));
    }

    [Fact]
    public void An_internal_tag_needs_no_connection()
    {
        var map = HmiConnectionMap.Between(HmiTestData.Panel("01A"), HmiTestData.Panel("03B"));

        Assert.Equal(HmiTagInfo.Internal, map.For(HmiTagInfo.Internal));
    }

    [Fact]
    public void WithoutCellCode_takes_out_the_cell_code_and_nothing_else()
    {
        Assert.Equal("PLF-#-PLC", HmiConnectionMap.WithoutCellCode("PLF-01A-PLC"));
        Assert.Equal("PLF_#_PLC_CARROUSEL", HmiConnectionMap.WithoutCellCode("PLF_01A_PLC_CARROUSEL"));
        Assert.Equal("PLC_1", HmiConnectionMap.WithoutCellCode("PLC_1"));
        Assert.Equal("LINE1A", HmiConnectionMap.WithoutCellCode("LINE1A"));
        Assert.Equal("PLF-#-PLC_2", HmiConnectionMap.WithoutCellCode("PLF-12B-PLC_2"));
    }

    [Fact]
    public void No_connection_is_used_twice()
    {
        // Two source connections to PLCs with the same name apart from the cell code: the second gets the one connection left.
        var source = HmiTestData.Panel("01A");
        source.Connections.RemoveAt(1);
        source.Connections.Add(new HmiConnectionInfo { Name = "SECOND", Partner = "PLF-01A-PLC" });

        var map = HmiConnectionMap.Between(source, HmiTestData.Panel("03B"));

        var first = map.For("HMI_PLF_01A_MTP700");
        var second = map.For("SECOND");
        Assert.Contains("HMI_PLF_03B_MTP700", new[] { first, second });
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void With_two_left_on_both_sides_nothing_is_guessed()
    {
        var source = HmiTestData.Panel("01A");
        source.Connections[0].Partner = "PLC_ONE";
        source.Connections[1].Partner = "PLC_TWO";
        var target = HmiTestData.Panel("03B");
        target.Connections[0].Partner = "PLC_THREE";
        target.Connections[1].Partner = "PLC_FOUR";

        var map = HmiConnectionMap.Between(source, target);

        Assert.Equal(2, map.Unmatched.Count);
        Assert.Null(map.For("HMI_PLF_01A_MTP700"));
    }
}
