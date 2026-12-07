namespace SuperTia.Contracts;

public class ProjectLifecycleResultInfo
{
    public bool Success { get; set; } = true;

    public string Operation { get; set; } = string.Empty;

    public string? ProjectPath { get; set; }

    public ProjectStatusInfo? Project { get; set; }

    /// <summary>The archive file TIA actually wrote (the requested name plus the version
    /// extension, e.g. name.zap18), when the operation produced one.</summary>
    public string? ArchiveFile { get; set; }

    public long? ArchiveFileBytes { get; set; }
}
