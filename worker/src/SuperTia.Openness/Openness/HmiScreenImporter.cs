using System.Collections;
using System.Reflection;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;

namespace SuperTia.Openness.Openness;

/// <summary>
/// Imports XML content into an HMI screen in TIA Portal via the Openness API.
/// Uses reflection because HMI types vary by TIA Portal version.
/// </summary>
public static class HmiScreenImporter
{
    private const string FileSeparatorPrefix = "--- FILE:";

    public static string Import(Project project, string deviceName, string screenName, string? folderPath, string xmlContent, bool allowReplace)
    {
        if (project is null) throw new ArgumentNullException(nameof(project));
        if (deviceName is null) throw new ArgumentNullException(nameof(deviceName));
        if (screenName is null) throw new ArgumentNullException(nameof(screenName));
        if (xmlContent is null) throw new ArgumentNullException(nameof(xmlContent));

        // Find the target screen container via reflection
        var target = FindScreenContainer(project, deviceName, folderPath);

        // Unified compositions cannot import XML at all - fail fast and honest.
        if (HmiScreenGate.IsUnifiedContainer(target.ContainerType))
        {
            throw new InvalidOperationException(HmiScreenGate.UnifiedImportRefusal(deviceName, target.ContainerType.Name));
        }

        // Replace is never silent again: a screen with the target name must be explicitly
        // allowed for replacement, and a backup of it is exported first when replacing.
        string? backupNote = null;
        var existing = FindScreenByNameSafe(target.Container, screenName);
        if (existing is not null)
        {
            if (!allowReplace)
            {
                throw new InvalidOperationException(HmiScreenGate.ReplaceRefusalMessage(screenName, deviceName));
            }

            backupNote = " Backup of the previous screen written to: " + WriteBackup(deviceName, screenName, existing);
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "supertia-hmi-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            WriteContentToTempDir(tempDir, screenName, xmlContent);

#if LEGACY_TIA
            // Route by what the container type actually exposes (V16/V18 classic):
            // classic ScreenComposition.Import(FileInfo, ImportOptions) - single-file XML import.
            var importFile = Directory.GetFiles(tempDir).FirstOrDefault()
                ?? throw new InvalidOperationException("No file was written to temp directory.");

            var importMethod = target.ContainerType.GetMethod("Import", new[] { typeof(FileInfo), typeof(ImportOptions) })
                ?? throw new InvalidOperationException(
                    "Screen container type '" + target.ContainerType.Name + "' does not have an Import(FileInfo, ImportOptions) method." + backupNote);

            var fileInfo = new FileInfo(importFile);
            importMethod.Invoke(target.Container, new object[] { fileInfo, ImportOptions.Override });

            return "Import succeeded: screen '" + screenName + "' imported into device '" + deviceName + "'." + backupNote;
#else
            // V21 (no classic WinCC.dll reference): route purely by reflection.
            // 1. classic Import(FileInfo, ImportOptions) - ImportOptions resolved from the Siemens assembly.
            var importFile = Directory.GetFiles(tempDir).FirstOrDefault()
                ?? throw new InvalidOperationException("No file was written to temp directory.");

            var importOptionsType = target.ContainerType.Assembly.GetTypes()
                .FirstOrDefault(t => t.Name == "ImportOptions");
            var importMethod = importOptionsType is null
                ? null
                : target.ContainerType.GetMethod("Import", new[] { typeof(FileInfo), importOptionsType });
            if (importMethod is not null)
            {
                var overrideValue = Enum.Parse(importOptionsType!, "Override");
                importMethod.Invoke(target.Container, new object[] { new FileInfo(importFile), overrideValue });
                return "Import succeeded: screen '" + screenName + "' imported into device '" + deviceName + "'." + backupNote;
            }

            // 2. ImportFromDocuments(DirectoryInfo, string, ImportDocumentOptions) fallback.
            var importDocOptionsType = target.ContainerType.Assembly.GetTypes()
                .FirstOrDefault(t => t.Name == "ImportDocumentOptions");
            var importFromDocsMethod = importDocOptionsType is null
                ? null
                : target.ContainerType.GetMethod("ImportFromDocuments", new[] { typeof(DirectoryInfo), typeof(string), importDocOptionsType });
            if (importFromDocsMethod is not null)
            {
                var overrideValue = Enum.Parse(importDocOptionsType!, "Override");
                var result = importFromDocsMethod.Invoke(target.Container, new object[] { new DirectoryInfo(tempDir), screenName, overrideValue });
                var state = ReadPropertySafe(result, "State")?.ToString();
                if (state is not null && state != "Success")
                {
                    throw new InvalidOperationException("Import failed with state: " + state + "." + backupNote);
                }
                return "Import succeeded: screen '" + screenName + "' imported into device '" + deviceName + "'." + backupNote;
            }

            throw new InvalidOperationException(
                "Screen container type '" + target.ContainerType.Name + "' supports neither Import(FileInfo, ImportOptions) nor ImportFromDocuments - XML import is not available for this HMI software on this TIA version." + backupNote);
#endif
        }
        catch (TargetInvocationException ex)
        {
            throw ex.InnerException ?? ex;
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }


    /// <summary>Finds a screen with the given name directly in a screens composition (no folder recursion); null when absent. Reflection-only, so unit-testable.</summary>
    internal static object? FindScreenByNameSafe(object screensCollection, string screenName)
    {
        foreach (var screen in EnumerateSafe(screensCollection, "screens"))
        {
            var name = ReadPropertySafe(screen, "Name")?.ToString();
            if (string.Equals(name, screenName, StringComparison.OrdinalIgnoreCase))
                return screen;
        }
        return null;
    }

    /// <summary>
    /// Exports a backup of an existing screen to a caller-visible folder and returns the path.
    /// Uses the same reflection export chain as export_hmi_screen.
    /// </summary>
    private static string WriteBackup(string deviceName, string screenName, object existingScreen)
    {
        var xml = HmiScreenExporter.ExportScreenToXml(existingScreen, screenName);
        var dir = Path.Combine(Path.GetTempPath(), "supertia-hmi-backups");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, deviceName + "-" + screenName + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".xml");
        File.WriteAllText(file, xml);
        return file;
    }

    /// <summary>
    /// Creates an EMPTY screen via Create(name) on the resolved screens composition (a WinCC
    /// Unified capability; classic compositions do not expose Create). Item population is NOT
    /// part of this method.
    /// </summary>
    public static string CreateScreen(Project project, string deviceName, string? folderPath, string screenName)
    {
        if (project is null) throw new ArgumentNullException(nameof(project));
        if (deviceName is null) throw new ArgumentNullException(nameof(deviceName));
        if (screenName is null) throw new ArgumentNullException(nameof(screenName));

        var target = FindScreenContainer(project, deviceName, folderPath);
        var createMethod = target.ContainerType.GetMethod("Create", new[] { typeof(string) });
        if (createMethod is null)
        {
            throw new InvalidOperationException(HmiScreenGate.CreateUnsupportedMessage(target.ContainerType.Name));
        }

        createMethod.Invoke(target.Container, new object[] { screenName });
        var where = string.IsNullOrEmpty(folderPath) ? "at the root screens composition" : "in screen group '" + folderPath + "'";
        return "Screen '" + screenName + "' created as an EMPTY screen on device '" + deviceName + "' " + where + ". " +
               "It contains no items yet; import_hmi_screen targets classic panels, and item population for Unified screens is not available via Openness.";
    }

    private static (object Container, Type ContainerType) FindScreenContainer(Project project, string deviceName, string? folderPath)
    {
        foreach (Device device in project.Devices)
        {
            if (!string.Equals(device.Name, deviceName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                var container = FindDeviceScreenContainer(device, folderPath);
                if (container is not null)
                {
                    return container.Value;
                }
            }
            catch (EngineeringException ex)
            {
                Console.Error.WriteLine($"Error finding screen container in device '{device.Name}': {ex.Message}");
            }
        }

        throw new InvalidOperationException(
            $"Could not find HMI screen container for device '{deviceName}'" +
            (folderPath is not null ? $" at folder path '{folderPath}'." : ".") +
            " Ensure the device exists, contains HMI software, and the folder path is correct.");
    }

    private static (object Container, Type ContainerType)? FindDeviceScreenContainer(Device device, string? folderPath)
    {
        foreach (DeviceItem item in device.DeviceItems)
        {
            try
            {
                var swContainer = item.GetService<SoftwareContainer>();
                if (swContainer?.Software is null)
                {
                    continue;
                }

                var software = swContainer.Software;
                var softwareType = software.GetType();

                if (!IsHmiSoftware(softwareType))
                {
                    continue;
                }

                // Try to find the Screens collection directly on the software object
                var screensCollection = ReadPropertySafe(software, "Screens");
                if (screensCollection is not null)
                {
                    if (string.IsNullOrEmpty(folderPath))
                    {
                        return (screensCollection, screensCollection.GetType());
                    }

                    // Unified panels group screens under ScreenGroups: folderPath segments match
                    // group names (nested, '/'-separated) and the matched group's Screens is the
                    // import container.
                    var groupContainer = FindScreenGroup(software, folderPath);
                    if (groupContainer is not null)
                    {
                        return groupContainer.Value;
                    }

                    // Classic folder tree (Comfort panels and folder-capable software)
                    var targetFolder = FindScreenFolder(screensCollection, folderPath);
                    if (targetFolder is not null)
                    {
                        return (targetFolder, targetFolder.GetType());
                    }

                    // The folderPath matched nothing: fail instead of silently importing at root
                    // (the old root-fallthrough landed screens in the wrong place without a word).
                    throw new InvalidOperationException(BuildUnknownFolderPathError(software, folderPath));
                }

                // Try ScreenFolder or Folders as the root container
                var screenFolder = ReadPropertySafe(software, "ScreenFolder")
                                   ?? ReadPropertySafe(software, "Folders");

                if (screenFolder is not null)
                {
                    if (string.IsNullOrEmpty(folderPath))
                    {
                        // Try to get Screens from the root folder
                        var rootScreens = ReadPropertySafe(screenFolder, "Screens")
                                          ?? ReadPropertySafe(screenFolder, "ScreenItems");

                        if (rootScreens is not null)
                        {
                            return (rootScreens, rootScreens.GetType());
                        }

                        // The folder itself may support Import
                        return (screenFolder, screenFolder.GetType());
                    }

                    // Walk folder tree to find the target folder
                    var targetFolder = FindScreenFolder(screenFolder, folderPath);
                    if (targetFolder is not null)
                    {
                        var folderScreens = ReadPropertySafe(targetFolder, "Screens")
                                            ?? ReadPropertySafe(targetFolder, "ScreenItems");

                        if (folderScreens is not null)
                        {
                            return (folderScreens, folderScreens.GetType());
                        }

                        // The folder itself may support Import
                        return (targetFolder, targetFolder.GetType());
                    }
                }
            }
            catch (EngineeringException ex)
            {
                Console.Error.WriteLine($"Skipping device item while finding HMI screen container in device '{device.Name}': {ex.Message}");
            }
        }

        return null;
    }

    private static object? FindScreenFolder(object rootContainer, string folderPath)
    {
        // Split the folder path into segments and walk the tree
        var segments = folderPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return null;
        }

        // Start at the root container's Folders collection
        var currentFolders = ReadPropertySafe(rootContainer, "Folders")
                             ?? ReadPropertySafe(rootContainer, "Subfolders");

        if (currentFolders is null)
        {
            return null;
        }

        object? currentFolder = null;

        foreach (var segment in segments)
        {
            var found = false;

            foreach (var folder in EnumerateSafe(currentFolders, $"folders at segment '{segment}'"))
            {
                var folderName = ReadPropertySafe(folder, "Name")?.ToString();
                if (string.Equals(folderName, segment, StringComparison.OrdinalIgnoreCase))
                {
                    currentFolder = folder;
                    currentFolders = ReadPropertySafe(folder, "Folders")
                                     ?? ReadPropertySafe(folder, "Subfolders");
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return null;
            }
        }

        return currentFolder;
    }

    // Resolves a '/'- or '\'-separated group path under ScreenGroups; each segment matches a
    // group name and the matched group's Screens composition is the import container. Null
    // when the software has no ScreenGroups or a segment does not match.
    private static (object Container, Type ContainerType)? FindScreenGroup(object software, string folderPath)
    {
        var groups = ReadPropertySafe(software, "ScreenGroups");
        if (groups is null)
        {
            return null;
        }

        var segments = folderPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return null;
        }

        object? matchedGroup = null;
        var current = groups;
        foreach (var segment in segments)
        {
            matchedGroup = null;
            foreach (var group in EnumerateSafe(current, $"screen groups at segment '{segment}'"))
            {
                var name = ReadPropertySafe(group, "Name")?.ToString();
                if (string.Equals(name, segment, StringComparison.OrdinalIgnoreCase))
                {
                    matchedGroup = group;
                    break;
                }
            }

            if (matchedGroup is null)
            {
                return null;
            }

            current = ReadPropertySafe(matchedGroup, "Groups") ?? Array.Empty<object>();
        }

        var groupScreens = ReadPropertySafe(matchedGroup!, "Screens");
        return groupScreens is null ? null : (groupScreens, groupScreens.GetType());
    }

    // Names the screen groups the panel actually has, so the failure tells the caller what to
    // use as folderPath instead of a silent root import.
    private static string BuildUnknownFolderPathError(object software, string folderPath)
    {
        var names = new List<string>();
        foreach (var group in EnumerateSafe(ReadPropertySafe(software, "ScreenGroups"), "screen groups"))
        {
            var name = ReadPropertySafe(group, "Name")?.ToString();
            if (!string.IsNullOrEmpty(name))
            {
                names.Add(name!);
            }
        }

        var found = names.Count > 0 ? string.Join(", ", names) : "none";
        return $"No screen folder or group named '{folderPath}' exists on this panel. Screen groups found: {found}.";
    }

    private static void WriteContentToTempDir(string tempDir, string screenName, string xmlContent)
    {
        if (!xmlContent.Contains(FileSeparatorPrefix))
        {
            File.WriteAllText(Path.Combine(tempDir, screenName), xmlContent);
            return;
        }

        string[] lines = xmlContent.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

        string? currentFileName = null;
        var sectionLines = new System.Collections.Generic.List<string>();

        foreach (string line in lines)
        {
            if (line.StartsWith(FileSeparatorPrefix, StringComparison.Ordinal))
            {
                FlushSection(tempDir, currentFileName, sectionLines);
                currentFileName = ExtractFileName(line);
                sectionLines.Clear();
            }
            else
            {
                sectionLines.Add(line);
            }
        }

        FlushSection(tempDir, currentFileName, sectionLines);
    }

    private static string ExtractFileName(string separatorLine)
    {
        // Expected format: "--- FILE: filename ---"
        string inner = separatorLine.Substring(FileSeparatorPrefix.Length).TrimEnd();
        if (inner.EndsWith("---", StringComparison.Ordinal))
        {
            inner = inner.Substring(0, inner.Length - 3);
        }

        return inner.Trim();
    }

    private static void FlushSection(
        string tempDir,
        string? fileName,
        System.Collections.Generic.List<string> lines)
    {
        if (fileName is null || lines.Count == 0)
        {
            return;
        }

        string content = string.Join(Environment.NewLine, lines);
        File.WriteAllText(Path.Combine(tempDir, fileName), content);
    }

    // --- Reflection helpers (same pattern as HmiScreenReader) ---

    private static bool IsHmiSoftware(Type type)
    {
        var name = type.Name;
        return name.Contains("HmiSoftware") ||
               name.Contains("HmiTarget") ||
               name.Contains("UnifiedHmiSoftware") ||
               name.Contains("ScreenProvider");
    }

    private static object? ReadPropertySafe(object instance, string propertyName)
    {
        try
        {
            return instance.GetType()
                .GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public)
                ?.GetValue(instance);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is EngineeringException)
        {
            Console.Error.WriteLine($"Skipping property '{propertyName}': {ex.InnerException!.Message}");
            return null;
        }
        catch (EngineeringException ex)
        {
            Console.Error.WriteLine($"Skipping property '{propertyName}': {ex.Message}");
            return null;
        }
    }

    private static IEnumerable<object> EnumerateSafe(object? enumerable, string description)
    {
        if (enumerable is null) yield break;
        if (enumerable is not IEnumerable ie) yield break;

        IEnumerator enumerator;
        try
        {
            enumerator = ie.GetEnumerator();
        }
        catch (EngineeringException ex)
        {
            Console.Error.WriteLine($"Skipping {description}: {ex.Message}");
            yield break;
        }

        while (true)
        {
            object? current;
            try
            {
                if (!enumerator.MoveNext()) yield break;
                current = enumerator.Current;
            }
            catch (EngineeringException ex)
            {
                Console.Error.WriteLine($"Skipping an entry in {description}: {ex.Message}");
                continue;
            }

            if (current is not null)
            {
                yield return current;
            }
        }
    }
}
