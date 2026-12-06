using System.Xml.Linq;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Exports;

namespace SuperTia.Merge.Tests;

public class StlDiffTests
{
    private static StlProgram A() => StlRenderer.Read(XDocument.Load(Fixtures.File("stl_a.xml")));
    private static StlProgram B() => StlRenderer.Read(XDocument.Load(Fixtures.File("stl_b.xml")));

    [Fact]
    public void Identical_programs_have_no_differences()
    {
        Assert.Empty(StlDiff.Describe(A(), A()));
    }

    [Fact]
    public void Lists_added_and_changed_statements_with_their_ids()
    {
        var lines = StlDiff.Describe(B(), A());

        Assert.Equal(
            new[]
            {
                "network 1 \"MOTOR AAN\":",
                "  + AN STOP",
                "  ~ = MOTOR_RUN    was: = MOTOR",
                "network 2 \"MOTOR UIT\":",
                "  + A( X",
                "  + O Y // LET OP",
                "  + )"
            },
            lines);
    }

    [Fact]
    public void The_other_direction_lists_removals()
    {
        var lines = StlDiff.Describe(A(), B());

        Assert.Contains("network 1 \"MOTOR AAN\":", lines);
        Assert.Contains("  ~ = MOTOR    was: = MOTOR_RUN", lines);
        Assert.Contains("  - AN STOP", lines);
        Assert.Contains("  - O Y // LET OP", lines);
    }

    [Fact]
    public void Networks_present_on_one_side_only_are_reported()
    {
        var source = B();
        var target = A();
        target.Networks.RemoveAt(1);

        Assert.Contains("+ network 2 \"MOTOR UIT\" (only in source, 5 statements)", StlDiff.Describe(source, target));
        Assert.Contains("- network 2 \"MOTOR UIT\" (only in target, 5 statements)", StlDiff.Describe(target, source));
    }

    [Fact]
    public void A_network_inserted_in_the_middle_does_not_rewrite_the_following_networks()
    {
        var source = B();
        var extra = new StlNetwork { Title = "EXTRA" };
        extra.Statements.Add(new StlStatement { UId = "90", Text = "SET" });
        source.Networks.Insert(1, extra);

        var lines = StlDiff.Describe(source, A());

        Assert.Equal(
            new[]
            {
                "network 1 \"MOTOR AAN\":",
                "  + AN STOP",
                "  ~ = MOTOR_RUN    was: = MOTOR",
                "+ network 2 \"EXTRA\" (only in source, 1 statement)",
                "network 3 (source) / 2 (target) \"MOTOR UIT\":",
                "  + A( X",
                "  + O Y // LET OP",
                "  + )"
            },
            lines);
    }

    [Fact]
    public void A_replaced_network_with_the_same_title_is_compared_statement_by_statement()
    {
        // The statements of network 2 were all retyped, so no statement text is equal any more.
        var target = A();
        var rewritten = new StlNetwork { Title = "MOTOR UIT" };
        rewritten.Statements.Add(new StlStatement { UId = "91", Text = "AN STOP" });
        rewritten.Statements.Add(new StlStatement { UId = "92", Text = "= MOTOR_AAN" });
        target.Networks[1] = rewritten;

        var lines = StlDiff.Describe(B(), target);

        Assert.Contains("network 2 \"MOTOR UIT\":", lines);
        Assert.Contains("  + A STOP", lines);
        Assert.Contains("  - AN STOP", lines);
        Assert.DoesNotContain(lines, l => l.Contains("only in"));
    }

    [Fact]
    public void A_retyped_statement_is_aligned_by_text_not_by_id()
    {
        // Real case from the project: the same statement "A SCANNING" has UId 73 on one PLC and 127 on the
        // other, because it was retyped there. The only real change is the added "O POINTING_AUTO".
        var target = new StlNetwork { Title = "N" };
        target.Statements.Add(new StlStatement { UId = "72", Text = "(empty line)" });
        target.Statements.Add(new StlStatement { UId = "73", Text = "A SCANNING" });
        target.Statements.Add(new StlStatement { UId = "74", Text = "= SPEED" });
        var source = new StlNetwork { Title = "N" };
        source.Statements.Add(new StlStatement { UId = "72", Text = "(empty line)" });
        source.Statements.Add(new StlStatement { UId = "127", Text = "A SCANNING" });
        source.Statements.Add(new StlStatement { UId = "73", Text = "O POINTING_AUTO" });
        source.Statements.Add(new StlStatement { UId = "74", Text = "= SPEED" });
        var sourceProgram = new StlProgram();
        sourceProgram.Networks.Add(source);
        var targetProgram = new StlProgram();
        targetProgram.Networks.Add(target);

        var lines = StlDiff.Describe(sourceProgram, targetProgram);

        Assert.Equal(new[] { "network 1 \"N\":", "  + O POINTING_AUTO" }, lines);
    }
}
