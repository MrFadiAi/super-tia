using SuperTia.Openness.Openness;
using Xunit;

namespace SuperTia.Tests
{

/// <summary>
/// The HMI screen gate: the honest refusals around WinCC Unified screens (no XML export/import
/// in the Openness API V16-V21) and the replace gate of import_hmi_screen.
/// </summary>
public class HmiScreenGateTests
{
    private sealed class ClassicScreen
    {
        public string Name { get; set; } = "";
    }

    private sealed class ClassicScreens
    {
        public List<ClassicScreen> Screens { get; } = new()
        {
            new ClassicScreen { Name = "START" },
            new ClassicScreen { Name = "REPLACE_ME" },
        };
    }

    // For the Unified detection: a type that pretends to live in the Unified namespace.
    private sealed class PlainScreen
    {
        public string Name { get; set; } = "";
    }

    [Fact]
    public void Unified_Screen_Type_Is_Detected_By_Namespace()
    {
        var unified = new Siemens.Engineering.HmiUnified.UI.Screens.FakeUnifiedScreen();
        Assert.True(HmiScreenGate.IsUnifiedScreen(unified.GetType()));
        Assert.False(HmiScreenGate.IsUnifiedScreen(typeof(PlainScreen)));
        Assert.True(HmiScreenGate.IsUnifiedContainer(typeof(Siemens.Engineering.HmiUnified.UI.Screens.FakeUnifiedScreens)));
        Assert.False(HmiScreenGate.IsUnifiedContainer(typeof(ClassicScreens)));
    }
    [Fact]
    public void Export_Failure_Message_Lists_What_Was_Tried()
    {
        var msg = HmiScreenGate.BuildExportFailureMessage("S1", "HmiScreen",
            new List<string> { "ExportAsDocuments: not present on type HmiScreen", "Export(FileInfo, ExportOptions): failed: nope" });
        Assert.Contains("S1", msg);
        Assert.Contains("HmiScreen", msg);
        Assert.Contains("ExportAsDocuments: not present", msg);
        Assert.Contains("Export(FileInfo, ExportOptions): failed", msg);
    }

    [Fact]
    public void Export_Failure_Without_Entries_Names_That_Nothing_Was_Tried()
    {
        var msg = HmiScreenGate.BuildExportFailureMessage("S1", "HmiScreen", new List<string>());
        Assert.Contains("nothing (the screen type exposes no XML export method)", msg);
    }

    [Fact]
    public void Replace_Gate_Refusal_Names_The_Gated_Path()
    {
        var msg = HmiScreenGate.ReplaceRefusalMessage("START", "HMI_1");
        Assert.Contains("allowReplace=true", msg);
        Assert.Contains("already exists", msg);
        Assert.Contains("backup", msg);
    }

    [Fact]
    public void Create_Unsupported_Refusal_Is_Unified_Only()
    {
        var msg = HmiScreenGate.CreateUnsupportedMessage("ScreenComposition");
        Assert.Contains("WinCC Unified capability", msg);
        Assert.Contains("ScreenComposition", msg);
    }

    [Fact]
    public void Unified_Refusals_Name_The_Alternatives()
    {
        var ex = HmiScreenGate.UnifiedExportRefusal("S1", "HmiScreen");
        Assert.Contains("browse_hmi_screens", ex);
        Assert.Contains("V16-V21", ex);
        var im = HmiScreenGate.UnifiedImportRefusal("HMI_1", "HmiScreenComposition");
        Assert.Contains("create_hmi_screen", im);
        Assert.Contains("classic HMI panel", im);
    }
}


}

namespace Siemens.Engineering.HmiUnified.UI.Screens
{
    // Exist only to give the gate tests types whose namespace matches WinCC Unified.
    internal sealed class FakeUnifiedScreen
    {
    }

    internal sealed class FakeUnifiedScreens
    {
    }
}
