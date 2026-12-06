using System.Text.Json;
using SuperTia.McpServer.Merge;
using SuperTia.McpServer.Worker;
using Xunit;

namespace SuperTia.Tests;

/// <summary>
/// The identity guard: a group roll-out that writes ONE source version over per-machine values that
/// differ across the targets must refuse until explicitly accepted. Synthetic plan/screen payloads
/// and manifest CSVs - no engine, no TIA Portal.
/// </summary>
public class IdentityGuardTests
{
    private const string Header = "plc,device,family,kind,blockType,language,number,groupPath,name,modified,status,message,hash,bytes,contentHash";

    private static string Manifest(params (string Plc, string Name, string Hash)[] rows) =>
        Header + "\n" + string.Join("\n", rows.Select(r => SuperTia.Merge.Csv.FormatLine(new[]
            { r.Plc, "dev", "platform", "Block", "", "", "1", "", r.Name, "2026-12-06", "Ok", "", "raw-" + r.Plc, "100", r.Hash })));

    /// <summary>A plan JSON with one DB_LIJN import per named target; changes are the operation's change lines, warnings the target's.</summary>
    private static string Plan(string source, params (string Plc, string[] Changes, string[] Warnings)[] targets)
    {
        var list = new List<string>();
        foreach (var (plc, changes, warnings) in targets)
        {
            var ops = "{\"kind\":\"importBlock\",\"name\":\"DB_LIJN\",\"changes\":[" +
                      string.Join(",", changes.Select(c => JsonSerializer.Serialize(c))) + "]}";
            var w = "{\"kind\":\"valueChange\",\"message\":" + JsonSerializer.Serialize(warnings.Length > 0 ? warnings[0] : "") + "}";
            list.Add("{\"plc\":" + JsonSerializer.Serialize(plc) + ",\"operations\":[" + ops + "],\"warnings\":[" + w + "]}");
        }
        return "{\"sourcePlc\":" + JsonSerializer.Serialize(source) + ",\"snapshotDir\":\"D:/s/x\",\"targets\":[" + string.Join(",", list) + "]}";
    }

    private static (string, string[], string[]) T(string plc, string[]? changes = null, string[]? warnings = null) =>
        (plc, changes ?? Array.Empty<string>(), warnings ?? Array.Empty<string>());

    private static string Screen(string source, string[] tickedTargets, string[] tickedObjects, params (string Name, string[] Values)[] objects)
    {
        var os = new List<string>();
        foreach (var (name, values) in objects)
        {
            var vc = string.Join(",", values.Select(v => JsonSerializer.Serialize(v.Split('|')[0] + " : start value " + (v.Length > v.IndexOf('|') + 1 ? v.Split('|')[1] : "?"))));
            os.Add("{\"name\":" + JsonSerializer.Serialize(name) + ",\"same\":false,\"valueChanges\":[" + vc + "]}");
        }
        var tt = string.Join(",", tickedTargets.Select(t => JsonSerializer.Serialize(t)));
        var to = string.Join(",", tickedObjects.Select(o => JsonSerializer.Serialize(o)));
        return "{\"state\":\"Review\",\"snapshotDir\":\"D:/s/x\",\"source\":{\"plc\":" + JsonSerializer.Serialize(source) +
               "},\"tickedTargets\":[" + tt + "],\"tickedObjects\":[" + to + "],\"objects\":[" + string.Join(",", os) + "]}";
    }

    [Fact]
    public void A_write_over_per_machine_values_is_flagged()
    {
        var manifest = Manifest(
            ("PLF-01A-PLC", "DB_LIJN", "h_s"),
            ("PLF-02A-PLC", "DB_LIJN", "h_a"),
            ("PLF-03A-PLC", "DB_LIJN", "h_b"));
        var plan = Plan("PLF-01A-PLC",
            T("PLF-02A-PLC", new[] { "X : start value 5" }),
            T("PLF-03A-PLC", new[] { "X : start value 5" }));

        var result = IdentityGuard.AssessPlan(plan, manifest);

        Assert.True(result.HasRisk, result.Note);
        var row = Assert.Single(result.Rows);
        Assert.Equal("DB_LIJN", row.Name);
        Assert.Equal(2, row.Plcs.Count);
        Assert.Equal(2, row.Versions);
        Assert.Contains("DB_LIJN", IdentityGuard.RefusalText(result.Rows));
    }

    [Fact]
    public void Uniform_targets_are_not_flagged()
    {
        var manifest = Manifest(
            ("PLF-01A-PLC", "DB_LIJN", "h_s"),
            ("PLF-02A-PLC", "DB_LIJN", "h_old"),
            ("PLF-03A-PLC", "DB_LIJN", "h_old"));
        var plan = Plan("PLF-01A-PLC",
            T("PLF-02A-PLC", new[] { "X : start value 5" }),
            T("PLF-03A-PLC", new[] { "X : start value 5" }));

        Assert.Empty(IdentityGuard.AssessPlan(plan, manifest).Rows);
    }

    [Fact]
    public void A_stepped_rollout_is_not_flagged()
    {
        var manifest = Manifest(
            ("PLF-01A-PLC", "DB_LIJN", "h_new"),
            ("PLF-02A-PLC", "DB_LIJN", "h_new"),
            ("PLF-03A-PLC", "DB_LIJN", "h_old"),
            ("PLF-04A-PLC", "DB_LIJN", "h_old"));
        var plan = Plan("PLF-01A-PLC",
            T("PLF-02A-PLC", new[] { "X : start value 5" }),
            T("PLF-03A-PLC", new[] { "X : start value 5" }),
            T("PLF-04A-PLC", new[] { "X : start value 5" }));

        Assert.Empty(IdentityGuard.AssessPlan(plan, manifest).Rows);
    }

    [Fact]
    public void Structure_only_changes_and_single_target_writes_are_not_flagged()
    {
        var manifest = Manifest(
            ("PLF-01A-PLC", "DB_LIJN", "h_s"),
            ("PLF-02A-PLC", "DB_LIJN", "h_a"),
            ("PLF-03A-PLC", "DB_LIJN", "h_b"));
        var structure = Plan("PLF-01A-PLC",
            T("PLF-02A-PLC", new[] { "A X" }),
            T("PLF-03A-PLC", new[] { "A Y" }));
        Assert.Empty(IdentityGuard.AssessPlan(structure, manifest).Rows);

        var single = Plan("PLF-01A-PLC", T("PLF-02A-PLC", new[] { "X : start value 5" }));
        Assert.Empty(IdentityGuard.AssessPlan(single, manifest).Rows);

        var byWarning = Plan("PLF-01A-PLC",
            T("PLF-02A-PLC", warnings: new[] { "start values change: X" }),
            T("PLF-03A-PLC", warnings: new[] { "start values change: X" }));
        var flagged = IdentityGuard.AssessPlan(byWarning, manifest);
        var row = Assert.Single(flagged.Rows);
        Assert.Equal("DB_LIJN", row.Name);
    }

    [Fact]
    public void Screen_mode_flags_the_same_way()
    {
        var manifest = Manifest(
            ("PLF-01A-PLC", "DB_LIJN", "h_s"),
            ("PLF-02A-PLC", "DB_LIJN", "h_a"),
            ("PLF-03A-PLC", "DB_LIJN", "h_b"));
        var risky = Screen("PLF-01A-PLC",
            new[] { "PLF-02A-PLC", "PLF-03A-PLC" },
            new[] { "DB_LIJN" },
            ("DB_LIJN", new[] { "X|5" }));
        var result = IdentityGuard.AssessScreen(risky, manifest);
        var row = Assert.Single(result.Rows);
        Assert.Equal("DB_LIJN", row.Name);

        var uniform = Screen("PLF-01A-PLC",
            new[] { "PLF-02A-PLC", "PLF-03A-PLC" },
            new[] { "DB_LIJN" },
            ("DB_LIJN", new[] { "X|5" }));
        var uniformManifest = Manifest(
            ("PLF-01A-PLC", "DB_LIJN", "h_s"),
            ("PLF-02A-PLC", "DB_LIJN", "h_old"),
            ("PLF-03A-PLC", "DB_LIJN", "h_old"));
        Assert.Empty(IdentityGuard.AssessScreen(uniform, uniformManifest).Rows);
    }

    [Fact]
    public void A_review_reply_gets_the_risk_annotation()
    {
        var manifest = Manifest(
            ("PLF-01A-PLC", "DB_LIJN", "h_s"),
            ("PLF-02A-PLC", "DB_LIJN", "h_a"),
            ("PLF-03A-PLC", "DB_LIJN", "h_b"));
        var reply = Screen("PLF-01A-PLC",
            new[] { "PLF-02A-PLC", "PLF-03A-PLC" },
            new[] { "DB_LIJN" },
            ("DB_LIJN", new[] { "X|5" }));
        // The funnel's manifest reader takes the screen's snapshotDir; write the manifest there.
        var dir = Path.Combine(Path.GetTempPath(), "TiaMerge", "tests", Guid.NewGuid().ToString("N"), "snapshots", "x");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "manifest.csv"), manifest);
        var withRealDir = reply.Replace("D:/s/x", dir.Replace(Path.DirectorySeparatorChar, '/'));

        var annotated = OpennessWorkerClient.AnnotateIdentityRisk(withRealDir);

        using var doc = System.Text.Json.JsonDocument.Parse(annotated);
        Assert.True(doc.RootElement.TryGetProperty("identityRiskText", out var text));
        Assert.Contains("DB_LIJN", text.GetString());
        Assert.True(doc.RootElement.TryGetProperty("identityRisk", out var rows));
        Assert.Equal(1, rows.GetArrayLength());
        // A healthy reply passes through byte-identical.
        Assert.Equal(reply, OpennessWorkerClient.AnnotateIdentityRisk(reply));
    }

    [Fact]
    public void Fail_open_on_unreadable_state()
    {
        Assert.Empty(IdentityGuard.AssessPlan("not json at all", null).Rows);
        Assert.Empty(IdentityGuard.AssessPlan("{\"sourcePlc\":\"P\"}", "garbage,\"csv").Rows);
    }

    [Fact]
    public void The_cli_accepts_the_switch_for_sync_only()
    {
        var parsed = SuperTia.McpServer.Merge.MergeCommandLine.Parse(new[] { "sync", "--plan", "p.json", "--yes", "--accept-identity-risk" });
        Assert.Equal(true, parsed.Arguments["acceptIdentityRisk"]);
        var forPlan = SuperTia.McpServer.Merge.MergeCommandLine.Parse(new[] { "plan", "--source", "A", "--targets", "B", "--accept-identity-risk" });
        Assert.Contains(forPlan.Problems, p => p.Contains("accept-identity-risk"));
    }
}
