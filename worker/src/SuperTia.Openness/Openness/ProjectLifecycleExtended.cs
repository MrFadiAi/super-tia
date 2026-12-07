using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Siemens.Engineering;
using Siemens.Engineering.Library;
using Siemens.Engineering.Library.Types;
using SuperTia.Contracts;

namespace SuperTia.Openness.Openness;

/// <summary>Headless project lifecycle: archive of a CLOSED project, retrieve of a .zapNN,
/// and read-only global-library listing. Runs in a scoped WithoutUserInterface instance
/// (HeadlessTiaPortal) unless an attached session is supplied. Exclusivity guards live in
/// ProjectLifecycleGuards and are enforced by the host handlers before these run.</summary>
public static class ProjectLifecycleExtended
{
    /// <summary>Archive a CLOSED project headless: a scoped instance opens the .apNN, archives,
    /// closes the project and disposes. The caller must refuse when any running instance holds
    /// the project. saveBeforeArchive is meaningless here: the file on disk is the saved state.</summary>
    public static ProjectLifecycleResultInfo ArchiveClosedProject(
        string projectPath,
        string archiveDirectory,
        string archiveName,
        string archiveMode)
    {
        if (!File.Exists(projectPath))
            throw new InvalidOperationException($"Project file does not exist: '{projectPath}'.");
        if (!Directory.Exists(archiveDirectory))
            throw new InvalidOperationException($"Archive directory must exist: '{archiveDirectory}'.");
        if (string.IsNullOrWhiteSpace(archiveName))
            throw new InvalidOperationException("ArchiveName is required.");
        if (!ArchiveModeNames.TryNormalize(archiveMode, out var normalized, out var modeError))
            throw new InvalidOperationException($"Invalid archive mode '{archiveMode}': {modeError}");
        var mode = (ProjectArchivationMode)Enum.Parse(typeof(ProjectArchivationMode), normalized, ignoreCase: true);

        using var headless = new HeadlessTiaPortal();
        var project = headless.Portal.Projects.Open(new FileInfo(projectPath));
        try
        {
            project.Archive(new DirectoryInfo(archiveDirectory), archiveName, mode);
        }
        finally
        {
            CloseQuiet(project);
        }

        var closed = new ProjectLifecycleResultInfo
        {
            Operation = "archive_project",
            ProjectPath = projectPath,
            Project = new ProjectStatusInfo { IsOpen = false }
        };
        FillArchiveFile(closed, archiveDirectory, archiveName);
        return closed;
    }

    /// <summary>Retrieve a .zapNN into a folder, headless: TIA's own Retrieve (RetrieveWithUpgrade
    /// when the archive is older than this worker's version), then Close so the folder is never
    /// left locked, then dispose.</summary>
    public static ProjectLifecycleResultInfo RetrieveProject(string zapPath, string retrieveDirectory)
    {
        var zapError = ProjectLifecycleGuards.ValidateRetrieveZap(zapPath);
        if (zapError is not null) throw new InvalidOperationException(zapError);
        var destError = ProjectLifecycleGuards.ValidateRetrieveDestination(retrieveDirectory);
        if (destError is not null) throw new InvalidOperationException(destError);

        var zapVersion = ProjectLifecycleGuards.ZapVersion(zapPath);
        var hostVersion = AssemblyResolver.DetectedVersion?.MajorVersion ?? 0;
        var upgraded = zapVersion is not null && hostVersion > 0 && zapVersion.Value < hostVersion;

        using var headless = new HeadlessTiaPortal();
        var projects = headless.Portal.Projects;
        var project = upgraded
            ? projects.RetrieveWithUpgrade(new FileInfo(zapPath), new DirectoryInfo(retrieveDirectory))
            : projects.Retrieve(new FileInfo(zapPath), new DirectoryInfo(retrieveDirectory));
        string? retrievedPath = null;
        try
        {
            retrievedPath = project.Path?.FullName;
        }
        finally
        {
            CloseQuiet(project);
        }
        return new ProjectLifecycleResultInfo
        {
            Operation = "retrieve_project",
            ProjectPath = retrievedPath,
            Project = new ProjectStatusInfo { IsOpen = false }
        };
    }

    /// <summary>List the type entries of a global library (.alNN), read-only: OpenMode.ReadOnly
    /// always, OpenWithUpgrade when older than this worker's version. Opens in the supplied
    /// attached session when connected, otherwise in a scoped headless instance.</summary>
    public static string ListGlobalLibrary(TiaPortalSession? attached, string libraryPath)
    {
        if (string.IsNullOrWhiteSpace(libraryPath))
            throw new InvalidOperationException("LibraryPath is required: the .alNN file to list.");
        if (!File.Exists(libraryPath))
            throw new InvalidOperationException($"Library file does not exist: '{libraryPath}'.");

        if (attached is { IsConnected: true, TiaPortal: not null })
        {
            var lib = OpenLibrary(attached.TiaPortal.GlobalLibraries, libraryPath);
            return RenderLibrary(lib, libraryPath, true);
        }

        using var headless = new HeadlessTiaPortal();
        var lib2 = OpenLibrary(headless.Portal.GlobalLibraries, libraryPath);
        return RenderLibrary(lib2, libraryPath, false);
    }

    private static GlobalLibrary OpenLibrary(GlobalLibraryComposition libraries, string libraryPath)
    {
        var file = new FileInfo(libraryPath);
        try
        {
            return libraries.Open(file, OpenMode.ReadOnly);
        }
        catch (EngineeringException)
        {
            return libraries.OpenWithUpgrade(file);
        }
    }

    private static string RenderLibrary(GlobalLibrary library, string libraryPath, bool attachedUsed)
    {
        var types = new List<object>();
        var masters = new List<string>();
        try
        {
            foreach (LibraryType t in library.TypeFolder.Types)
            {
                types.Add(new
                {
                    name = t.Name,
                    comment = t.Comment,
                    author = t.Author,
                    guid = t.Guid,
                    versions = TryCount(() => t.Versions == null ? (int?)null : t.Versions.Count)
                });
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[LIBRARY] type enumeration failed: " + ex.Message);
        }
        try
        {
            foreach (var f in library.MasterCopyFolder.Folders)
            {
                masters.Add(f.Name);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[LIBRARY] master-copy enumeration failed: " + ex.Message);
        }
        return JsonSerializer.Serialize(new
        {
            operation = "list_global_library",
            libraryPath,
            attached = attachedUsed,
            typeCount = types.Count,
            masterCopyFolders = masters,
            types
        });
    }

    private static int? TryCount(Func<int?> read)
    {
        try { return read(); } catch { return null; }
    }

    private static void CloseQuiet(Project project)
    {
        try { project.Close(); }
        catch
        {
            // Best effort: the project must not stay locked, but a refusal here must not
            // mask the operation's result.
        }
    }

    private static void FillArchiveFile(ProjectLifecycleResultInfo result, string archiveDirectory, string archiveName)
    {
        try
        {
            var picked = ProjectLifecycleGuards.PickArchiveFile(Directory.EnumerateFiles(archiveDirectory), archiveName);
            if (picked != null)
            {
                result.ArchiveFile = picked;
                result.ArchiveFileBytes = new FileInfo(picked).Length;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[ARCHIVE] archive file glob failed: " + ex.Message);
        }
    }
}
