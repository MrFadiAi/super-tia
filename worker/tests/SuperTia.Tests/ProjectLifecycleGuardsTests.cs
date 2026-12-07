using SuperTia.Contracts;
using Xunit;

namespace SuperTia.Tests;

/// <summary>Pure guards of the project lifecycle tools: the open-anywhere precheck, the retrieve
/// destination rules, the archive-file glob, the preview honesty note and the wire membership.</summary>
public class ProjectLifecycleGuardsTests
{
    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lifecycle-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void SamePath_Ignores_Case_And_Separators()
    {
        Assert.True(ProjectLifecycleGuards.SamePath("D:/Test/A.PROJ", @"d:\test\a.proj"));
        Assert.False(ProjectLifecycleGuards.SamePath(null, "D:/x"));
        Assert.False(ProjectLifecycleGuards.SamePath("D:/a", null));
    }

    [Fact]
    public void FindOpenInstance_Returns_The_Holding_Path()
    {
        var paths = new List<string?> { null, "D:/x/other.ap18", @"D:/TEST/PLATFORMEN.AP18" };
        var holder = ProjectLifecycleGuards.FindOpenInstance(paths, "D:/test/platformen.ap18");
        Assert.Equal(@"D:/TEST/PLATFORMEN.AP18", holder);
        Assert.Null(ProjectLifecycleGuards.FindOpenInstance(paths, "D:/elsewhere.ap16"));
    }

    [Fact]
    public void ZapVersion_Parses_Two_Digit_Extensions()
    {
        Assert.Equal(18, ProjectLifecycleGuards.ZapVersion("D:/x/PLATFORMEN.zap18"));
        Assert.Null(ProjectLifecycleGuards.ZapVersion("D:/x/PLATFORMEN.zap1"));
        Assert.Null(ProjectLifecycleGuards.ZapVersion("D:/x/PLATFORMEN.zip18"));
        Assert.Null(ProjectLifecycleGuards.ZapVersion("D:/x/PLATFORMEN.ap18"));
    }

    [Fact]
    public void ValidateRetrieveZap_Fails_On_Missing_File()
    {
        var missing = ProjectLifecycleGuards.ValidateRetrieveZap("D:/nowhere/missing.zap18");
        Assert.Contains("does not exist", missing);
    }

    [Fact]
    public void ValidateRetrieveZap_Fails_On_Wrong_Extension()
    {
        var dir = TempDir();
        var bad = Path.Combine(dir, "archive.zip18");
        File.WriteAllText(bad, "x");
        var err = ProjectLifecycleGuards.ValidateRetrieveZap(bad);
        Assert.Contains("not a TIA Portal archive", err);
        Assert.Contains(".zapNN", err);
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void ValidateRetrieveDestination_Fails_On_NonEmpty()
    {
        var dir = TempDir();
        File.WriteAllText(Path.Combine(dir, "occupied.txt"), "x");
        var err = ProjectLifecycleGuards.ValidateRetrieveDestination(dir);
        Assert.Contains("not empty", err);
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void ValidateRetrieveDestination_Accepts_Fresh_And_Creatable()
    {
        var dir = TempDir();
        Assert.Null(ProjectLifecycleGuards.ValidateRetrieveDestination(dir));
        Directory.Delete(dir);
        Assert.Null(ProjectLifecycleGuards.ValidateRetrieveDestination(Path.Combine(dir, "sub", "new")));
    }

    [Fact]
    public void SameNamedProject_Finds_A_Project_File_With_The_Archive_Stem()
    {
        var dir = TempDir();
        File.WriteAllText(Path.Combine(dir, "PLATFORMEN.ap18"), "not really a project");
        var err = ProjectLifecycleGuards.SameNamedProject(dir, "D:/archives/PLATFORMEN.zap18");
        Assert.Contains("already holds a project", err);
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void PickArchiveFile_Prefers_The_Longest_Matching_Stem()
    {
        var files = new[] { "D:/a/name.zap18", "D:/a/name-20261207.zap18", "D:/a/other.zap18" };
        var picked = ProjectLifecycleGuards.PickArchiveFile(files, "name");
        Assert.Equal("D:/a/name-20261207.zap18", picked);
        Assert.Null(ProjectLifecycleGuards.PickArchiveFile(files, "unrelated"));
    }

    [Fact]
    public void ModifiedProjectWarning_Covers_Both_Semantics()
    {
        Assert.Contains("SAVE those pending changes", ProjectLifecycleGuards.ModifiedProjectWarning(true, saveBeforeArchive: true));
        Assert.Contains("will FAIL", ProjectLifecycleGuards.ModifiedProjectWarning(true, saveBeforeArchive: false));
        Assert.Null(ProjectLifecycleGuards.ModifiedProjectWarning(false, true));
        Assert.Null(ProjectLifecycleGuards.ModifiedProjectWarning(null, true));
    }

    [Fact]
    public void RetrieveProject_Is_In_The_WriteGate()
    {
        Assert.Contains(typeof(WriteGate)
            .GetField("ExclusiveMethods", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .GetValue(null) as HashSet<string>, r => r == "retrieve_project");
    }
}
