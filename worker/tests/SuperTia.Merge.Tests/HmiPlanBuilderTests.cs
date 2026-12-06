using SuperTia.Merge.Hmi;

namespace SuperTia.Merge.Tests;

public class HmiPlanBuilderTests
{
    private const string Source = "PLF-01A-HMI_MTP700";
    private const string Target = "PLF-03B-HMI_MTP700";

    private static HmiPlanTarget Target03B(HmiPlan plan) => plan.Targets.Single(t => t.Hmi == Target);

    private static HmiInfo Panel(HmiReading reading, string cell) => reading.Find("PLF-" + cell + "-HMI_MTP700")!;

    private static HmiTagInfo Tag(HmiReading reading, string cell, string name) => Panel(reading, cell).Tags.Single(t => t.Name == name);

    [Fact]
    public void A_tag_the_target_lacks_is_made_with_the_connection_of_the_target()
    {
        var reading = HmiTestData.Project();
        Panel(reading, "03B").Tags.RemoveAll(t => t.Name == "TAG_F");

        var plan = HmiPlanBuilder.Build(reading, Source, "20261127-100000");

        var made = Target03B(plan).Operations.Single(o => o.Name == "TAG_F");
        Assert.True(made.Create);
        Assert.Null(made.Before);
        Assert.Equal("HMI_PLF_03B_MTP700", made.Wanted.Connection);
        Assert.Equal("TAG_F", made.Wanted.PlcTag);
        Assert.Equal("Default tag table", made.Wanted.Table);
        Assert.Contains(made.Changes, c => c.Property == "PlcTag" && c.Old == "" && c.New == "TAG_F");
        Assert.True(made.TickedByDefault);
    }

    [Fact]
    public void A_tag_with_other_values_is_changed_and_the_changes_say_old_and_new()
    {
        var reading = HmiTestData.Project();
        reading.Hmis.RemoveAll(h => h.Name == "PLF-02A-HMI_MTP700");
        Tag(reading, "03B", "TAG_B").AcquisitionCycle = "T1s";
        Tag(reading, "06A", "TAG_B").AcquisitionCycle = "T1s";

        var plan = HmiPlanBuilder.Build(reading, Source, "20261127-100000");

        var changed = Target03B(plan).Operations.Single(o => o.Name == "TAG_B");
        Assert.False(changed.Create);
        Assert.Equal("T1s", changed.Before!.AcquisitionCycle);
        Assert.Equal("T100ms", changed.Wanted.AcquisitionCycle);
        Assert.Equal("HMI_PLF_03B_MTP700", changed.Wanted.Connection);
        var change = Assert.Single(changed.Changes);
        Assert.Equal("AcquisitionCycle", change.Property);
        Assert.Equal("T1s", change.Old);
        Assert.Equal("T100ms", change.New);
        Assert.False(changed.OwnVersion);
        Assert.True(changed.TickedByDefault);
    }

    [Fact]
    public void A_tag_that_is_the_same_is_not_in_the_plan()
    {
        var reading = HmiTestData.Project();

        var plan = HmiPlanBuilder.Build(reading, Source, "20261127-100000");

        Assert.Empty(plan.Targets.Single(t => t.Hmi == "PLF-02A-HMI_MTP700").Operations);
        Assert.Equal(3, plan.Targets.Count);
        Assert.Equal(reading.ProjectPath, plan.ProjectPath);
        Assert.Equal(Source, plan.Source);
        Assert.Equal("20261127-100000", plan.PlanId);
        Assert.NotEqual("", plan.CreatedUtc);
    }

    [Fact]
    public void A_tag_on_a_connection_without_a_match_is_not_copied_and_is_listed()
    {
        var reading = HmiTestData.Project();
        Panel(reading, "03B").Connections.RemoveAt(1);

        var row = Target03B(HmiPlanBuilder.Build(reading, Source, "20261127-100000"));

        Assert.Equal(new[] { "TAG_A" }, row.NotCopied);
        Assert.Equal(new[] { "HMI_PLF_01A CARROU_MTP" }, row.Unmatched);
        Assert.DoesNotContain(row.Operations, o => o.Name == "TAG_A");
        Assert.Contains(row.Operations, o => o.Name == "T_INTERNAL");
        Assert.False(row.TickedByDefault);
    }

    [Fact]
    public void A_target_with_a_version_of_its_own_is_not_ticked()
    {
        var reading = HmiTestData.Project();
        Tag(reading, "03B", "TAG_C").Comment["de-DE"] = "anders";

        var operation = Target03B(HmiPlanBuilder.Build(reading, Source, "20261127-100000")).Operations.Single(o => o.Name == "TAG_C");

        Assert.True(operation.OwnVersion);
        Assert.False(operation.TickedByDefault);
        Assert.Contains(operation.Changes, c => c.Property == "Comment:de-DE" && c.Old == "anders" && c.New == "");
    }

    [Fact]
    public void The_same_version_as_the_source_on_a_few_panels_is_not_a_version_of_its_own()
    {
        // The source and one other panel have T500ms, two have T100ms: the targets have what most other panels have.
        var reading = HmiTestData.Project();
        Tag(reading, "01A", "TAG_B").AcquisitionCycle = "T500ms";
        Tag(reading, "02A", "TAG_B").AcquisitionCycle = "T500ms";

        var operations = HmiPlanBuilder.Build(reading, Source, "20261127-100000").Targets.SelectMany(t => t.Operations).Where(o => o.Name == "TAG_B").ToList();

        Assert.Equal(2, operations.Count);
        Assert.All(operations, o => Assert.False(o.OwnVersion));
    }

    [Fact]
    public void Another_data_type_with_the_same_PLC_tag_is_a_problem()
    {
        var reading = HmiTestData.Project();
        Tag(reading, "03B", "TAG_B").DataType = "Int";

        var operation = Target03B(HmiPlanBuilder.Build(reading, Source, "20261127-100000")).Operations.Single(o => o.Name == "TAG_B");

        Assert.NotEqual("", operation.Problem);
        Assert.False(operation.TickedByDefault);
    }

    [Fact]
    public void Tags_only_the_target_has_are_counted_and_never_in_the_plan()
    {
        var reading = HmiTestData.Project();
        Panel(reading, "03B").Tags.Add(HmiTestData.Tag("TAG_Z", "03B"));

        var row = Target03B(HmiPlanBuilder.Build(reading, Source, "20261127-100000"));

        Assert.Equal(1, row.ExtraInTarget);
        Assert.DoesNotContain(row.Operations, o => o.Name == "TAG_Z");
    }

    [Fact]
    public void Every_target_has_its_fingerprint_and_the_connections_its_tags_will_use()
    {
        var reading = HmiTestData.Project();

        var plan = HmiPlanBuilder.Build(reading, Source, "20261127-100000");

        foreach (var row in plan.Targets) Assert.Equal(HmiFingerprint.Of(reading.Find(row.Hmi)!), row.Fingerprint);
        Assert.Equal(new[] { "HMI_PLF_03B_MTP700 (PLF-03B-PLC)", "HMI_PLF_03B CARROU_MTP (PLF_03B_PLC_CARROUSEL)" }, Target03B(plan).ConnectionsUsed);
    }

    [Fact]
    public void An_internal_tag_that_differs_only_in_what_cannot_be_set_is_not_in_the_plan()
    {
        var reading = HmiTestData.Project();
        Panel(reading, "01A").Tags.Add(HmiTestData.InternalTag("T_LOCAL"));
        var other = HmiTestData.InternalTag("T_LOCAL");
        // A new internal tag gets another cycle from V18, and a program cannot change it.
        other.AcquisitionCycle = "T1s";
        Panel(reading, "03B").Tags.Add(other);

        var row = Target03B(HmiPlanBuilder.Build(reading, Source, "20261127-100000"));

        Assert.DoesNotContain(row.Operations, o => o.Name == "T_LOCAL");
    }

    [Fact]
    public void A_panel_that_is_not_in_the_reading_cannot_be_the_source()
    {
        Assert.Throws<ArgumentException>(() => HmiPlanBuilder.Build(HmiTestData.Project(), "PLF-99Z-HMI_MTP700", "20261127-100000"));
    }
}
