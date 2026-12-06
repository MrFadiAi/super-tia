using SuperTia.Merge.Hmi;

namespace SuperTia.Merge.Tests;

/// <summary>Panels and tags as the project has them, for every test of the HMI tags.</summary>
internal static class HmiTestData
{
    /// <summary>The connection of a panel to its platform PLC: HMI_PLF_01A_MTP700 to PLF-01A-PLC.</summary>
    internal static HmiConnectionInfo Platform(string cell) =>
        new() { Name = "HMI_PLF_" + cell + "_MTP700", Partner = "PLF-" + cell + "-PLC", Station = "PLF_01B-PLC_2" };

    /// <summary>The connection of a panel to its carrousel PLC: HMI_PLF_01A CARROU_MTP to PLF_01A_PLC_CARROUSEL.</summary>
    internal static HmiConnectionInfo Carrousel(string cell) =>
        new() { Name = "HMI_PLF_" + cell + " CARROU_MTP", Partner = "PLF_" + cell + "_PLC_CARROUSEL", Station = "PLF_01B_PLC_CARROUSEL_2" };

    /// <summary>A panel with its two connections and no tags: PLF-01A-HMI_MTP700.</summary>
    internal static HmiInfo Panel(string cell)
    {
        var panel = new HmiInfo { Name = "PLF-" + cell + "-HMI_MTP700", SoftwareName = "HMI_RT_" + cell };
        panel.Connections.Add(Platform(cell));
        panel.Connections.Add(Carrousel(cell));
        return panel;
    }

    /// <summary>A tag on the platform connection of a cell, bound to the PLC tag of the same name.</summary>
    internal static HmiTagInfo Tag(string name, string cell = "01A") => new()
    {
        Name = name, Table = "Default tag table", DataType = "Bool", AccessMode = "SymbolicAccess",
        Connection = "HMI_PLF_" + cell + "_MTP700", PlcTag = name, Scope = "System",
        AcquisitionMode = "CyclicOnUse", AcquisitionCycle = "T100ms", MaxLength = "0", TagType = "Simple"
    };

    /// <summary>A tag on the carrousel connection of a cell.</summary>
    internal static HmiTagInfo CarrouselTag(string name, string cell = "01A")
    {
        var tag = Tag(name, cell);
        tag.Connection = "HMI_PLF_" + cell + " CARROU_MTP";
        tag.DataType = "Int";
        return tag;
    }

    /// <summary>An internal tag of a cell: no connection, no PLC tag.</summary>
    internal static HmiTagInfo InternalTag(string name)
    {
        var tag = Tag(name);
        tag.Connection = HmiTagInfo.Internal;
        tag.PlcTag = "";
        return tag;
    }

    /// <summary>
    /// A reading as the project is on 2026-11-27, in small: 01A and 02A have the tags A to F and the internal tag
    /// T; 03B and 06A lack F; every tag is otherwise the same. All tags are on the platform connection except
    /// A, which is on the carrousel connection.
    /// </summary>
    internal static HmiReading Project()
    {
        var reading = new HmiReading { ProjectPath = @"D:\Proj\Test.ap18", ReadUtc = "2026-11-27T10:00:00Z", ToolVersion = "0.4.0" };
        foreach (var cell in new[] { "01A", "02A", "03B", "06A" })
        {
            var panel = Panel(cell);
            for (var i = 0; i < 6; i++)
            {
                var name = "TAG_" + (char)('A' + i);
                panel.Tags.Add(i == 0 ? CarrouselTag(name, cell) : Tag(name, cell));
            }
            if (cell == "01A" || cell == "02A") panel.Tags.Add(InternalTag("T_INTERNAL"));
            reading.Hmis.Add(panel);
        }
        return reading;
    }
}

public class HmiModelTests
{
    [Fact]
    public void A_tag_gives_and_takes_every_compared_property_by_name()
    {
        var tag = HmiTestData.Tag("TAG_1");

        Assert.Equal("T100ms", tag.Get("AcquisitionCycle"));
        Assert.Equal("TAG_1", tag.Get("PlcTag"));
        tag.Set("AcquisitionCycle", "T2s");
        tag.Set("PlcTag", "OTHER");
        Assert.Equal("T2s", tag.AcquisitionCycle);
        Assert.Equal("OTHER", tag.Get("PlcTag"));
        Assert.Throws<ArgumentException>(() => tag.Get("Nope"));
    }

    [Fact]
    public void A_clone_is_equal_and_independent_of_the_original()
    {
        var tag = HmiTestData.Tag("TAG_1");
        tag.Comment["de-DE"] = "Kommentar";

        var clone = tag.Clone();

        Assert.Equal("Bool", clone.DataType);
        Assert.Equal("Kommentar", clone.Comment["de-DE"]);
        clone.Comment["de-DE"] = "anders";
        clone.DataType = "Int";
        Assert.Equal("Kommentar", tag.Comment["de-DE"]);
        Assert.Equal("Bool", tag.DataType);
    }

    [Fact]
    public void A_reading_is_saved_and_loaded_again_with_everything()
    {
        using var dir = new TempDir();
        var reading = HmiTestData.Project();
        reading.Hmis[0].Tags[1].Comment["de-DE"] = "Kommentar";
        reading.Hmis[0].Tags[1].Comment["en-US"] = "Comment";

        reading.Save(dir.Path);

        var again = HmiReading.Load(dir.Path);
        Assert.Equal(reading.ProjectPath, again.ProjectPath);
        Assert.Equal(reading.ReadUtc, again.ReadUtc);
        Assert.Equal(reading.ToolVersion, again.ToolVersion);
        var panel = again.Hmis.First(h => h.Name == "PLF-01A-HMI_MTP700");
        Assert.Equal(2, panel.Connections.Count);
        Assert.Equal("PLF-01A-PLC", panel.Connections[0].Partner);
        Assert.Equal(7, panel.Tags.Count);
        Assert.Equal("Kommentar", panel.Tags[1].Comment["de-DE"]);
        Assert.Equal("Comment", panel.Tags[1].Comment["en-US"]);
        Assert.Empty(panel.Tags[2].Comment);
    }

    [Fact]
    public void A_reading_folder_without_the_file_cannot_be_loaded()
    {
        using var dir = new TempDir();

        Assert.Throws<InvalidDataException>(() => HmiReading.Load(dir.Path));
    }

    [Fact]
    public void The_tags_of_a_panel_are_found_by_name_in_any_letter_case()
    {
        var panel = HmiTestData.Panel("01A");
        panel.Tags.Add(HmiTestData.Tag("TAG_1"));

        var byName = panel.TagsByName();

        Assert.Equal("TAG_1", byName["tag_1"].Name);
        Assert.Equal("PLF-01A-PLC", panel.PartnerOf("HMI_PLF_01A_MTP700"));
        Assert.Equal("", panel.PartnerOf("HMI_PLF_09Z_MTP700"));
    }
}
