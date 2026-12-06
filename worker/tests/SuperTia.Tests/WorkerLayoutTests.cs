using System.Reflection;
using System.Xml.Linq;
using Xunit;

namespace SuperTia.Tests;

/// <summary>
/// What the built worker folder must be like for the roll-out engine to run inside the worker (.NET Framework):
/// the binding redirects of the starter's config name the versions of the files in the version folders, and
/// every version folder is complete on its own, because the version assembly runs in a domain whose base is that
/// folder. The checks read the build output; a checkout without a build skips them.
/// </summary>
public class WorkerLayoutTests
{
    private static string? Layout()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "SuperTia.Worker.sln"))) directory = directory.Parent;
        if (directory == null) return null;
        foreach (var configuration in new[] { "Release", "Debug" })
        {
            var layout = Path.Combine(directory.FullName, "bin", configuration);
            if (File.Exists(Path.Combine(layout, "SuperTia.Worker.exe"))) return layout;
        }

        return null;
    }

    private static string Version()
    {
        var layout = Layout();
        Assert.True(layout != null, "build the worker first: dotnet build worker\\SuperTia.Worker.sln -c Release");
        return layout!;
    }

    [Fact]
    public void The_Starter_s_Config_Redirects_To_The_Versions_In_The_Version_Folders()
    {
        var layout = Version();
        var config = XDocument.Load(Path.Combine(layout, "SuperTia.Worker.exe.config"));
        foreach (var name in new[] { "System.Text.Json", "System.Memory" })
        {
            // The elements lie in the assembly-binding namespace; they are found by their local names.
            var redirect = config.Descendants()
                .Where(e => e.Name.LocalName == "dependentAssembly")
                .Where(e => (string?)e.Elements().FirstOrDefault(x => x.Name.LocalName == "assemblyIdentity")?.Attribute("name") == name)
                .Select(e => (string?)e.Elements().FirstOrDefault(x => x.Name.LocalName == "bindingRedirect")?.Attribute("newVersion")).Single();
            var file = Path.Combine(layout, "v18", name + ".dll");
            Assert.True(File.Exists(file), file + " is missing from the version folder");
            var actual = AssemblyName.GetAssemblyName(file).Version.ToString();
            Assert.True(redirect == actual, $"SuperTia.Worker\\app.config redirects {name} to {redirect}, but the version folders hold {actual}: update app.config.");
        }
    }

    [Fact]
    public void Every_Version_Folder_Is_Complete_On_Its_Own()
    {
        var layout = Version();
        foreach (var folder in new[] { "v16", "v18", "v21" })
        {
            foreach (var file in new[] { "SuperTia.Openness.dll", "SuperTia.Contracts.dll", "SuperTia.Merge.Core.dll", "System.Text.Json.dll", "System.Memory.dll", "System.Text.Encodings.Web.dll" })
                Assert.True(File.Exists(Path.Combine(layout, folder, file)), $"{folder}\\{file} is missing");
            Assert.Empty(Directory.GetFiles(Path.Combine(layout, folder), "Siemens.Engineering*.dll")); // they come from the installed TIA Portal
        }
    }

    [Fact]
    public void The_Starter_Follows_The_Files_Of_The_Host_In_The_Shared_Folder()
    {
        // The starter lies next to Super Tia's host (.NET 8), whose libraries have the same names as the worker's.
        // The worker therefore runs the version assembly in a domain whose base is the version folder; the files
        // of the host may stay where they are.
        var layout = Version();
        Assert.True(File.Exists(Path.Combine(layout, "SuperTia.McpServer.exe")), "the host lies next to the starter");
        Assert.True(File.Exists(Path.Combine(layout, "System.Text.Json.dll")), "the host's System.Text.Json (for .NET 8) lies there too");
        var host = AssemblyName.GetAssemblyName(Path.Combine(layout, "System.Text.Json.dll"));
        Assert.Equal("System.Text.Json", host.Name);
    }
}
