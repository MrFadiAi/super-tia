using SuperTia.Contracts;
using Xunit;

namespace SuperTia.Tests;

/// <summary>
/// The binding contract after the swarm findings: a binding must be a project file that EXISTS on disk
/// (a mangled client string is used for one call but never persisted), a binding whose file has vanished
/// self-heals at the next check, and refusals name the remedy. Every test uses a real temp file.
/// </summary>
public class ProjectSessionBindingTests
{
    private static string TempProject(string ext = ".ap18")
    {
        var file = Path.Combine(Path.GetTempPath(), "supertia-bind-" + Guid.NewGuid().ToString("N")[..8] + ext);
        File.WriteAllText(file, "probe");
        return file;
    }

    private static void Cleanup(string file) => File.Delete(file);

    [Fact]
    public void FirstExplicitProjectPathBindsSession()
    {
        var project = TempProject();
        try
        {
            var binding = new ProjectSessionBinding(null);

            Assert.True(binding.TryResolve(project, out var effectivePath, out var error));

            Assert.Equal(project, effectivePath);
            Assert.Null(error);
            Assert.Equal(project, binding.BoundProjectPath);
        }
        finally { Cleanup(project); }
    }

    [Fact]
    public void MangledPathIsUsedForOneCallButNeverPersisted()
    {
        var binding = new ProjectSessionBinding(null);

        // A path that looks like a project file but is not on disk (the escape-mangled swarm poison):
        // used for the one call, never persisted as the binding.
        var mangled = "D:\\Test\\Test-projects\\<0x99>24NAM PLATFORMEN.ap18";

        Assert.True(binding.TryResolve(mangled, out var effectivePath, out var error));

        Assert.Equal(mangled, effectivePath);
        Assert.Null(error);
        Assert.Null(binding.BoundProjectPath);
    }

    [Fact]
    public void BindingToAVanishedFileReleasesItself()
    {
        var project = TempProject();
        var binding = new ProjectSessionBinding(null);
        binding.TryResolve(project, out _, out _);
        File.Delete(project);

        // The file is gone: the next check releases the binding instead of vetoing correct calls.
        Assert.True(binding.TryResolve(null, out var effectivePath, out var error));

        Assert.Null(effectivePath);
        Assert.Null(error);
        Assert.Null(binding.BoundProjectPath);
    }

    [Fact]
    public void RepeatedSameProjectPathIsAccepted()
    {
        var project = TempProject();
        try
        {
            var binding = new ProjectSessionBinding(null);
            binding.TryResolve(project, out _, out _);

            Assert.True(binding.TryResolve(project, out var effectivePath, out var error));

            Assert.Equal(project, effectivePath);
            Assert.Null(error);
        }
        finally { Cleanup(project); }
    }

    [Fact]
    public void DifferentExistingProjectPathFollows()
    {
        var line = TempProject();
        var other = TempProject(".ap21");
        try
        {
            var binding = new ProjectSessionBinding(null);
            binding.TryResolve(line, out _, out _);

            Assert.True(binding.TryResolve(other, out var effectivePath, out var error));

            Assert.Equal(other, effectivePath);
            Assert.Null(error);
            Assert.Equal(other, binding.BoundProjectPath);
        }
        finally { Cleanup(line); Cleanup(other); }
    }

    [Fact]
    public void NonexistentDifferentProjectPathRefusesAndStaysBound()
    {
        var line = TempProject();
        try
        {
            var binding = new ProjectSessionBinding(null);
            binding.TryResolve(line, out _, out _);

            Assert.False(binding.TryResolve("D:\\No\\Such\\Mangled.ap18", out var effectivePath, out var error));

            Assert.Null(effectivePath);
            Assert.Contains("does not exist on disk", error);
            Assert.Equal(line, binding.BoundProjectPath);
        }
        finally { Cleanup(line); }
    }

    [Fact]
    public void OmittedProjectPathUsesStartupProjectPath()
    {
        var project = TempProject();
        try
        {
            var binding = new ProjectSessionBinding(project);

            Assert.True(binding.TryResolve(null, out var effectivePath, out var error));

            Assert.Equal(project, effectivePath);
            Assert.Null(error);
        }
        finally { Cleanup(project); }
    }

    [Fact]
    public void BindSetsUnboundProjectPath()
    {
        var project = TempProject();
        try
        {
            var binding = new ProjectSessionBinding(null);

            Assert.True(binding.Bind(project, forceRebind: false, out var error));

            Assert.Null(error);
            Assert.Equal(project, binding.BoundProjectPath);
        }
        finally { Cleanup(project); }
    }

    [Fact]
    public void BindRejectsAPathThatIsNotOnDisk()
    {
        var binding = new ProjectSessionBinding(null);

        Assert.False(binding.Bind("D:\\No\\Such\\Mangled.ap18", forceRebind: false, out var error));

        Assert.Contains("does not exist on disk", error);
        Assert.Null(binding.BoundProjectPath);
    }

    [Fact]
    public void BindRejectsDifferentProjectPathWithoutForce()
    {
        var line = TempProject();
        var other = TempProject(".ap21");
        try
        {
            var binding = new ProjectSessionBinding(line);

            Assert.False(binding.Bind(other, forceRebind: false, out var error));

            Assert.Contains("already bound", error);
            Assert.Equal(line, binding.BoundProjectPath);
        }
        finally { Cleanup(line); Cleanup(other); }
    }

    [Fact]
    public void BindForceRebindsDifferentProjectPath()
    {
        var line = TempProject();
        var other = TempProject(".ap21");
        try
        {
            var binding = new ProjectSessionBinding(line);

            Assert.True(binding.Bind(other, forceRebind: true, out var error));

            Assert.Null(error);
            Assert.Equal(other, binding.BoundProjectPath);
        }
        finally { Cleanup(line); Cleanup(other); }
    }

    [Fact]
    public void ClearRemovesMatchingProjectBinding()
    {
        var project = TempProject();
        try
        {
            var binding = new ProjectSessionBinding(project);

            Assert.True(binding.Clear(project, out var error));

            Assert.Null(error);
            Assert.Null(binding.BoundProjectPath);
        }
        finally { Cleanup(project); }
    }

    [Fact]
    public void ClearRejectsDifferentProjectPath()
    {
        var line = TempProject();
        var other = TempProject(".ap21");
        try
        {
            var binding = new ProjectSessionBinding(line);

            Assert.False(binding.Clear(other, out var error));

            Assert.Contains("already bound", error);
            Assert.Equal(line, binding.BoundProjectPath);
        }
        finally { Cleanup(line); Cleanup(other); }
    }

    [Fact]
    public void PlcDeviceNameDoesNotAutoBind()
    {
        var binding = new ProjectSessionBinding(null);

        Assert.True(binding.TryResolve("PLF_01A_PLC_SNIJTOOL", out var effectivePath, out var error));

        Assert.Equal("PLF_01A_PLC_SNIJTOOL", effectivePath);
        Assert.Null(error);
        Assert.Null(binding.BoundProjectPath);
    }

    [Fact]
    public void PlcDeviceNameDoesNotBlockLaterProjectBinding()
    {
        var project = TempProject(".ap18");
        try
        {
            var binding = new ProjectSessionBinding(null);
            binding.TryResolve("PLF_01A_PLC_SNIJTOOL", out _, out _);

            Assert.True(binding.TryResolve(project, out var effectivePath, out var error));

            Assert.Equal(project, effectivePath);
            Assert.Null(error);
            Assert.Equal(project, binding.BoundProjectPath);
        }
        finally { Cleanup(project); }
    }

    [Fact]
    public void ProjectFileAutoBinds()
    {
        var project = TempProject(".ap21");
        try
        {
            var binding = new ProjectSessionBinding(null);

            Assert.True(binding.TryResolve(project, out var effectivePath, out var error));

            Assert.Equal(project, effectivePath);
            Assert.Null(error);
            Assert.Equal(project, binding.BoundProjectPath);
        }
        finally { Cleanup(project); }
    }

    [Fact]
    public void NonProjectPathDoesNotBlockOtherPaths()
    {
        var project = TempProject(".ap21");
        try
        {
            var binding = new ProjectSessionBinding(null);

            Assert.True(binding.TryResolve("PLF_01A_PLC_SNIJTOOL", out _, out _));
            Assert.True(binding.TryResolve("PLF-01A-PLC", out _, out _));
            Assert.Null(binding.BoundProjectPath);

            Assert.True(binding.TryResolve(project, out _, out _));
            Assert.Equal(project, binding.BoundProjectPath);
        }
        finally { Cleanup(project); }
    }
}
