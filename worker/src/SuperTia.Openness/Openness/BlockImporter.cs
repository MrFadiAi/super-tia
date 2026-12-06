using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Siemens.Engineering;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using SuperTia.Contracts;

namespace SuperTia.Openness.Openness;

public static class BlockImporter
{
    public static string Import(Project project, string blockPath, string yamlContent)
    {
        if (project is null) throw new ArgumentNullException(nameof(project));
        if (blockPath is null) throw new ArgumentNullException(nameof(blockPath));
        if (yamlContent is null) throw new ArgumentNullException(nameof(yamlContent));

        var address = BlockAddress.Parse(blockPath);
        var target = BlockTargetResolver.ResolveForImport(project, address);
        var existedBefore = target.Block is not null;

        string tempDir = Path.Combine(Path.GetTempPath(), "supertia-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            BlockImporterHelpers.WriteContentToTempDir(tempDir, target.DocumentName, yamlContent);

#if LEGACY_TIA
            // V16-V18: legacy XML import. The 3-arg overload carries SWImportOptions; when the
            // import fails with the default options (interface-changing content), retry once with
            // IgnoreStructuralChanges exactly like the merge writer does - the failure then fails
            // loudly AFTER the retry instead of as a bare TIA error.
            var importPath = Path.Combine(tempDir, target.DocumentName);
            var file = new FileInfo(importPath);
            try
            {
                target.Group.Blocks.Import(file, ImportOptions.Override, SWImportOptions.None);
            }
            catch (Exception ex) when (CanRetry(ex))
            {
                target.Group.Blocks.Import(file, ImportOptions.Override, SWImportOptions.IgnoreStructuralChanges);
            }
            return ImportResultText(target, existedBefore, yamlContent);
#else
            var result = target.Group.Blocks.ImportFromDocuments(
                new DirectoryInfo(tempDir),
                target.DocumentName,
                ImportDocumentOptions.Override);

            if (result.State != DocumentResultState.Success)
            {
                throw new InvalidOperationException($"Import failed with state: {result.State}");
            }

            return ImportResultText(target, existedBefore, yamlContent);
#endif
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    /// <summary>Import succeeded: state honestly whether the block was created or updated and
    /// the ACTUAL number TIA gave it (TIA keeps a free stated number, assigns the next free one
    /// when it is taken, and some kinds renumber freely - the read-back is the truth).</summary>
    private static string ImportResultText(ResolvedBlockTarget target, bool existedBefore, string yamlContent)
    {
        var readBack = target.Group.Blocks.Find(target.DocumentName);
        if (readBack is null)
        {
            return existedBefore
                ? "Import succeeded; the block '" + target.DocumentName + "' could not be read back to confirm."
                : "Import succeeded; the new block '" + target.DocumentName + "' could not be read back to confirm its number - verify with list_blocks.";
        }

        var kind = ReadDeclaredKind(yamlContent) ?? "block";
        var verb = existedBefore ? "updated" : "created";
        var text = $"Import succeeded: {verb} {kind} '{readBack.Name}', number {readBack.Number}.";
        var requestedNumber = ReadDeclaredNumber(yamlContent);
        if (requestedNumber is int stated && stated != readBack.Number)
        {
            text += $" TIA assigned {readBack.Number} (the XML stated {stated}, which was taken).";
        }
        return text;
    }

    private static string? ReadDeclaredKind(string yamlContent)
    {
        foreach (var match in System.Text.RegularExpressions.Regex.Matches(
            yamlContent, @"<(SW\.Blocks\.[A-Za-z]+)[\s>]")
            .Cast<System.Text.RegularExpressions.Match>())
        {
            return match.Groups[1].Value;

        }
        return null;
    }

    private static int? ReadDeclaredNumber(string yamlContent)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            yamlContent, @"<Number>(\d+)</Number>");
        return match.Success && int.TryParse(match.Groups[1].Value, out var value) && value > 0
            ? value
            : null;
    }

    /// <summary>Only exceptions that say nothing about the state of the connection are worth a
    /// second attempt (the merge writer's rule).</summary>
    private static bool CanRetry(Exception ex) =>
        !(ex is OutOfMemoryException || ex is StackOverflowException
            || ex is System.Threading.ThreadAbortException
            || ex is ObjectDisposedException);
}

// The multi-file content writer (restored: content may carry "--- FILE: name ---" sections).
internal static partial class BlockImporterHelpers
{
    private const string FileSeparatorPrefix = "--- FILE:";

    internal static void WriteContentToTempDir(string tempDir, string blockName, string yamlContent)
    {
        if (!yamlContent.Contains("--- FILE:"))
        {
            File.WriteAllText(Path.Combine(tempDir, blockName), yamlContent);
            return;
        }

        string[] lines = yamlContent.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
        string? currentFileName = null;
        var sectionLines = new System.Collections.Generic.List<string>();
        foreach (string line in lines)
        {
            if (line.StartsWith("--- FILE:", StringComparison.Ordinal))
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
        string inner = separatorLine.Substring(FileSeparatorPrefix.Length).TrimEnd();
        if (inner.EndsWith("---", StringComparison.Ordinal))
        {
            inner = inner.Substring(0, inner.Length - 3);
        }
        return inner.Trim();
    }

    private static void FlushSection(string tempDir, string? fileName, System.Collections.Generic.List<string> lines)
    {
        if (fileName is null || lines.Count == 0)
        {
            return;
        }
        File.WriteAllText(Path.Combine(tempDir, fileName), string.Join(Environment.NewLine, lines));
    }
}
