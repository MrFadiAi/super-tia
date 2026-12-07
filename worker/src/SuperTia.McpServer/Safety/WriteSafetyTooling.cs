using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using SuperTia.Merge.Diff;

namespace SuperTia.McpServer.Safety;

public static class WriteSafetyTooling
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public static async Task<WriteSafetyApplyContext> ValidateForApplyAsync(
        string? safetyToken,
        string previewToolName,
        string toolName,
        string? projectPath,
        object target,
        object requestedInput,
        Func<Task<string>> readCurrentState)
    {
        if (string.IsNullOrWhiteSpace(safetyToken))
        {
            return WriteSafetyApplyContext.Invalid(
                $"Safety token required. Call {previewToolName} first, review the preview, then pass its safetyToken with confirm=true.");
        }

        var currentState = await readCurrentState().ConfigureAwait(false);
        if (currentState.StartsWith("Error:", StringComparison.OrdinalIgnoreCase))
        {
            return WriteSafetyApplyContext.Invalid(
                $"Could not read current state before write. {currentState}");
        }

        var validation = WriteSafetyService.Shared.ValidateAndConsume(
            safetyToken,
            toolName,
            projectPath,
            target,
            requestedInput,
            currentState);

        return validation.IsValid
            ? WriteSafetyApplyContext.Valid(currentState)
            : WriteSafetyApplyContext.Invalid(validation.Error);
    }

    public static string CreatePreview(
        string toolName,
        string? projectPath,
        object target,
        string summary,
        object requestedInput,
        string currentState,
        string? diff = null,
        IReadOnlyList<string>? warnings = null)
    {
        if (currentState.StartsWith("Error:", StringComparison.OrdinalIgnoreCase))
        {
            return $"Could not read current state before preview. {currentState}";
        }

        return WriteSafetyService.Shared.CreatePreview(
            toolName,
            projectPath,
            target,
            summary,
            requestedInput,
            currentState,
            diff,
            warnings);
    }

    public static string BuildApplyResult(
        string toolName,
        string operationResult,
        string? verificationName = null,
        string? verificationResult = null)
    {
        return JsonSerializer.Serialize(
            new
            {
                toolName,
                success = !operationResult.StartsWith("Error:", StringComparison.OrdinalIgnoreCase),
                operationResult,
                verification = verificationName is null
                    ? null
                    : new
                    {
                        name = verificationName,
                        result = verificationResult
                    }
            },
            JsonOptions);
    }

    /// <summary>
    /// Insertion-aware line diff via the merge core's LCS engine: an inserted line renders as one
    /// "+ " hunk instead of pairing every following unchanged line as remove+re-add. before (the
    /// current state) is the "-" side, after (the requested content) the "+" side; unchanged lines
    /// appear only as two-line context, and DiffLimits caps huge blocks with an honest tail line.
    /// </summary>
    public static string CreateLineDiff(string before, string after)
    {
        var beforeLines = before.Replace("\r\n", "\n").Split('\n');
        var afterLines = after.Replace("\r\n", "\n").Split('\n');
        var changes = TextLineDiff.Diff(afterLines, beforeLines);
        var body = LineDiffFormatter.Format(changes, context: 2, maxLines: 200);
        var builder = new StringBuilder();
        builder.AppendLine("--- current");
        builder.AppendLine("+++ requested");
        builder.Append(string.Join("\n", body));
        return builder.ToString();
    }

    public static string DescribePathState(string path)
    {
        var normalized = WriteSafetyService.NormalizeProjectPath(path);
        if (File.Exists(path))
        {
            var file = new FileInfo(path);
            return JsonSerializer.Serialize(new
            {
                path = normalized,
                exists = true,
                length = file.Length,
                lastWriteTimeUtc = file.LastWriteTimeUtc
            }, JsonOptions);
        }

        if (Directory.Exists(path))
        {
            var directory = new DirectoryInfo(path);
            return JsonSerializer.Serialize(new
            {
                path = normalized,
                exists = true,
                isDirectory = true,
                lastWriteTimeUtc = directory.LastWriteTimeUtc
            }, JsonOptions);
        }

        return JsonSerializer.Serialize(new
        {
            path = normalized,
            exists = false
        }, JsonOptions);
    }

    public static string DescribeProjectCreationState(string projectDirectory, string projectName)
    {
        var targetDirectory = Path.Combine(projectDirectory, projectName);
        return JsonSerializer.Serialize(new
        {
            projectDirectory = WriteSafetyService.NormalizeProjectPath(projectDirectory),
            projectName,
            targetDirectory = WriteSafetyService.NormalizeProjectPath(targetDirectory),
            parentExists = Directory.Exists(projectDirectory),
            targetExists = Directory.Exists(targetDirectory)
        }, JsonOptions);
    }
}

public sealed record WriteSafetyApplyContext(bool IsValid, string? Error, string CurrentState)
{
    public static WriteSafetyApplyContext Valid(string currentState)
    {
        return new(true, null, currentState);
    }

    public static WriteSafetyApplyContext Invalid(string error)
    {
        return new(false, error, string.Empty);
    }
}
