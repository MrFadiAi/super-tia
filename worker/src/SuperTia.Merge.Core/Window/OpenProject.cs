namespace SuperTia.Merge.Window;

/// <summary>A running TIA Portal instance and the project it has open, found without connecting to the instance.</summary>
public sealed class OpenProject
{
    public OpenProject(int processId, string portalPath, bool withUserInterface, string projectPath)
    {
        ProcessId = processId;
        PortalPath = portalPath;
        WithUserInterface = withUserInterface;
        ProjectPath = projectPath;
    }

    public int ProcessId { get; }

    /// <summary>Path of the TIA Portal program of this instance; empty when it does not tell.</summary>
    public string PortalPath { get; }

    /// <summary>False for an instance that was started without a user interface, for example by a program.</summary>
    public bool WithUserInterface { get; }

    /// <summary>Full path of the project file this instance has open; empty when it has none or does not tell.</summary>
    public string ProjectPath { get; }

    public bool HasProject => !string.IsNullOrEmpty(ProjectPath);

    /// <summary>The project file name, for example PLATVORMSTELLING.ap18.</summary>
    public string ProjectName => HasProject ? Path.GetFileName(ProjectPath) : "(no project open)";

    /// <summary>The folder of the project file; empty when there is no project.</summary>
    public string ProjectFolder => HasProject ? Path.GetDirectoryName(ProjectPath) ?? "" : "";

    public override string ToString() =>
        "TIA Portal instance " + ProcessId + (WithUserInterface ? "" : " without user interface") + ": " + (HasProject ? ProjectPath : "no project open");
}
