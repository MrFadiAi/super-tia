using SuperTia.Merge.Hmi;

namespace SuperTia.Merge.Tests;

public class HmiTagCompareTests
{
    [Fact]
    public void Two_panels_with_the_same_tag_have_the_same_key_although_their_connections_differ()
    {
        var a = HmiTestData.Panel("01A");
        var b = HmiTestData.Panel("03B");

        Assert.Equal(HmiTagCompare.ContentKey(a, HmiTestData.Tag("TAG_1", "01A")), HmiTagCompare.ContentKey(b, HmiTestData.Tag("TAG_1", "03B")));
        Assert.Equal(HmiTagCompare.ContentKey(a, HmiTestData.CarrouselTag("TAG_1", "01A")), HmiTagCompare.ContentKey(b, HmiTestData.CarrouselTag("TAG_1", "03B")));
        Assert.Equal(HmiTagCompare.ContentKey(a, HmiTestData.InternalTag("T")), HmiTagCompare.ContentKey(b, HmiTestData.InternalTag("T")));
    }

    [Fact]
    public void Another_property_or_comment_or_kind_of_PLC_gives_another_key()
    {
        var panel = HmiTestData.Panel("01A");
        var tag = HmiTestData.Tag("TAG_1", "01A");
        var key = HmiTagCompare.ContentKey(panel, tag);

        var otherCycle = tag.Clone();
        otherCycle.AcquisitionCycle = "T1s";
        Assert.NotEqual(key, HmiTagCompare.ContentKey(panel, otherCycle));

        var commented = tag.Clone();
        commented.Comment["de-DE"] = "Kommentar";
        Assert.NotEqual(key, HmiTagCompare.ContentKey(panel, commented));

        Assert.NotEqual(key, HmiTagCompare.ContentKey(panel, HmiTestData.CarrouselTag("TAG_1", "01A")));
    }

    [Fact]
    public void Differences_names_every_property_that_differs_as_old_and_new()
    {
        var source = HmiTestData.Tag("TAG_1", "01A");
        source.Comment["de-DE"] = "neu";
        var target = HmiTestData.Tag("TAG_1", "03B");
        target.AcquisitionCycle = "T1s";
        target.PlcTag = "OLD_NAME";
        target.Comment["de-DE"] = "alt";
        target.Comment["fr-FR"] = "seulement ici";

        var changes = HmiTagCompare.Differences(source, target, "HMI_PLF_03B_MTP700");

        Assert.Equal(4, changes.Count);
        Assert.Contains(changes, c => c.Property == "PlcTag" && c.Old == "OLD_NAME" && c.New == "TAG_1");
        Assert.Contains(changes, c => c.Property == "AcquisitionCycle" && c.Old == "T1s" && c.New == "T100ms");
        Assert.Contains(changes, c => c.Property == "Comment:de-DE" && c.Old == "alt" && c.New == "neu");
        Assert.Contains(changes, c => c.Property == "Comment:fr-FR" && c.Old == "seulement ici" && c.New == "");
        Assert.DoesNotContain(changes, c => c.Property == "Connection");
    }

    [Fact]
    public void A_tag_on_another_connection_of_the_target_is_a_difference()
    {
        var source = HmiTestData.Tag("TAG_1", "01A");
        var target = HmiTestData.Tag("TAG_1", "03B");
        target.Connection = "HMI_PLF_03B CARROU_MTP";

        var changes = HmiTagCompare.Differences(source, target, "HMI_PLF_03B_MTP700");

        var change = Assert.Single(changes);
        Assert.Equal("Connection", change.Property);
        Assert.Equal("HMI_PLF_03B CARROU_MTP", change.Old);
        Assert.Equal("HMI_PLF_03B_MTP700", change.New);
    }

    [Fact]
    public void No_differences_when_all_is_the_same()
    {
        Assert.Empty(HmiTagCompare.Differences(HmiTestData.Tag("TAG_1", "01A"), HmiTestData.Tag("TAG_1", "03B"), "HMI_PLF_03B_MTP700"));
        Assert.Empty(HmiTagCompare.Differences(HmiTestData.InternalTag("T"), HmiTestData.InternalTag("T"), HmiTagInfo.Internal));
    }

    [Fact]
    public void Wanted_is_the_tag_of_the_source_with_the_connection_and_the_table_given()
    {
        var wanted = HmiTagCompare.Wanted(HmiTestData.Tag("TAG_1", "01A"), "HMI_PLF_03B_MTP700", "Another table");

        Assert.Equal("TAG_1", wanted.Name);
        Assert.Equal("HMI_PLF_03B_MTP700", wanted.Connection);
        Assert.Equal("Another table", wanted.Table);
        Assert.Equal("TAG_1", wanted.PlcTag);
        Assert.Equal(HmiTagInfo.Internal, HmiTagCompare.Wanted(HmiTestData.InternalTag("T"), null, "Default tag table").Connection);
    }

    [Fact]
    public void PartnerRole_names_the_PLC_apart_from_the_cell_code()
    {
        var panel = HmiTestData.Panel("01A");

        Assert.Equal("PLF-#-PLC", HmiTagCompare.PartnerRole(panel, "HMI_PLF_01A_MTP700"));
        Assert.Equal(HmiTagInfo.Internal, HmiTagCompare.PartnerRole(panel, HmiTagInfo.Internal));
        Assert.Equal("HMI_UNKNOWN", HmiTagCompare.PartnerRole(panel, "HMI_UNKNOWN"));
    }

    [Fact]
    public void Only_what_V18_can_set_counts_as_a_difference()
    {
        // The acquisition of an internal tag cannot be set (measured on the project copy): it does not count.
        var internalA = HmiTestData.InternalTag("T");
        var internalB = HmiTestData.InternalTag("T");
        internalB.AcquisitionCycle = "T1s";
        internalB.AcquisitionMode = "CyclicContinuous";
        internalB.MaxLength = "5";
        var a = HmiTestData.Panel("01A");
        var b = HmiTestData.Panel("03B");
        Assert.Empty(HmiTagCompare.Differences(internalA, internalB, HmiTagInfo.Internal));
        Assert.Equal(HmiTagCompare.ContentKey(a, internalA), HmiTagCompare.ContentKey(b, internalB));
        internalB.DataType = "Int";
        Assert.Single(HmiTagCompare.Differences(internalA, internalB, HmiTagInfo.Internal));

        // The scope and the maximum length of an external tag cannot be set: they do not count. Its cycle can: it counts.
        var externalA = HmiTestData.Tag("T", "01A");
        var externalB = HmiTestData.Tag("T", "03B");
        externalB.Scope = "Session";
        externalB.MaxLength = "9";
        Assert.Empty(HmiTagCompare.Differences(externalA, externalB, "HMI_PLF_03B_MTP700"));
        externalB.AcquisitionCycle = "T1s";
        var change = Assert.Single(HmiTagCompare.Differences(externalA, externalB, "HMI_PLF_03B_MTP700"));
        Assert.Equal("AcquisitionCycle", change.Property);
        Assert.Equal("T1s", change.Old);
        Assert.Equal("T100ms", change.New);
    }

    [Fact]
    public void The_fingerprint_is_the_same_for_another_order_and_changes_with_a_tag_or_a_connection()
    {
        var a = HmiTestData.Panel("01A");
        a.Tags.Add(HmiTestData.Tag("TAG_A", "01A"));
        a.Tags.Add(HmiTestData.Tag("TAG_B", "01A"));
        var b = HmiTestData.Panel("01A");
        b.Tags.Add(HmiTestData.Tag("TAG_B", "01A"));
        b.Tags.Add(HmiTestData.Tag("TAG_A", "01A"));
        var fingerprint = HmiFingerprint.Of(a);
        Assert.Equal(64, fingerprint.Length);
        Assert.Equal(fingerprint, HmiFingerprint.Of(b));

        b.Tags[0].AcquisitionCycle = "T1s";
        Assert.NotEqual(fingerprint, HmiFingerprint.Of(b));
        b.Tags[0].AcquisitionCycle = "T100ms";
        Assert.Equal(fingerprint, HmiFingerprint.Of(b));

        b.Connections[0].Partner = "PLF-01B-PLC";
        Assert.NotEqual(fingerprint, HmiFingerprint.Of(b));
        b.Connections[0].Partner = "PLF-01A-PLC";
        b.Tags[1].Comment["de-DE"] = "Kommentar";
        Assert.NotEqual(fingerprint, HmiFingerprint.Of(b));
    }
}
