using SuperTia.Contracts;
using Xunit;

namespace SuperTia.Tests;

/// <summary>
/// TIA Portal trusts the worker starter by its path, so an installed Super Tia keeps the starter where it is
/// while its builds change: the host runs from <c>worker\builds\&lt;build&gt;\</c> and the starter lies two folders
/// above. The host finds it there, and so do the approval (which must name the file TIA Portal sees) and the
/// doctor.
/// </summary>
public class WorkerLayoutFindTests
{
    private const string Kept = @"C:\Users\me\AppData\Local\SuperTia\worker";
    private const string Build = Kept + @"\builds\3fc2fb94e257";

    [Fact]
    public void Beside_The_Host_Wins_As_Before()
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Build + @"\SuperTia.Worker.exe", Kept + @"\SuperTia.Worker.exe" };

        Assert.Equal(Build + @"\SuperTia.Worker.exe", WorkerLayout.FindStarter(Build, files.Contains));
    }

    [Fact]
    public void In_The_Stable_Copy_The_Starter_Is_Two_Folders_Above_The_Build()
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Kept + @"\SuperTia.Worker.exe" };

        Assert.Equal(Kept + @"\SuperTia.Worker.exe", WorkerLayout.FindStarter(Build, files.Contains));
        // Also with the separator of a folder that a host was started from.
        Assert.Equal(Kept + @"\SuperTia.Worker.exe", WorkerLayout.FindStarter(Build + Path.DirectorySeparatorChar, files.Contains));
    }

    [Fact]
    public void Nothing_Is_Found_When_Neither_Has_The_Starter()
    {
        Assert.Null(WorkerLayout.FindStarter(Build, _ => false));

        // The search ends at the root of a drive: a starter there is found, nothing above it is tried.
        var root = Path.GetPathRoot(Build)!;
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root + "SuperTia.Worker.exe" };

        Assert.Equal(root + "SuperTia.Worker.exe", WorkerLayout.FindStarter(root + @"builds\x", files.Contains));
    }

    [Fact]
    public void The_Version_Assemblies_Come_From_The_Folder_The_Host_Named_Else_From_The_Starter_s()
    {
        Assert.Equal(Build, WorkerLayout.VersionHome(Kept, Build));
        Assert.Equal(Build, WorkerLayout.VersionHome(Kept, "  " + Build + "  "));
        Assert.Equal(Kept, WorkerLayout.VersionHome(Kept, null));
        Assert.Equal(Kept, WorkerLayout.VersionHome(Kept, ""));
        Assert.Equal(Kept, WorkerLayout.VersionHome(Kept, "   "));
    }

    [Fact]
    public void The_Starter_s_Name_And_The_Host_s_Variable_Are_The_Ones_In_Use()
    {
        Assert.Equal("SuperTia.Worker.exe", WorkerLayout.StarterExeName);
        Assert.Equal("SUPERTIA_WORKER_HOME", WorkerLayout.HomeVariable);
    }
}
