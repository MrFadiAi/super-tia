using System.Text.Json;
using System.Text.Json.Nodes;
using SuperTia.Contracts;
using SuperTia.McpServer.Merge;

namespace SuperTia.McpServer.Worker;

public partial class OpennessWorkerClient
{
    // TiaMerge measured a reading of one PLC group at 3 to 4 minutes and a list of 48 PLCs at 57 s;
    // long jobs (reading, copying, undoing) run inside the worker and are polled, so a single
    // request stays well under this.
    private static readonly TimeSpan MergeTimeout = TimeSpan.FromMinutes(10);

    /// <summary>
    /// One action of the roll-out engine. <paramref name="action"/> names it, <paramref name="argsJson"/>
    /// holds its arguments as a JSON object. Returns the engine's JSON, or "Error: ..." (the host's convention).
    /// The identity guard (see <see cref="IdentityGuard"/>) is enforced here - the one seam every merge
    /// action crosses: cli.sync and win.copy refuse when identity-risk rows exist and the arguments do not
    /// carry acceptIdentityRisk=true, and every Review reply is annotated with the same rows so the review
    /// surface can show them before any write.
    /// </summary>
    public async Task<string> MergeAsync(string action, string? argsJson, int? tiaVersion = null)
    {
        try
        {
            if (action is "cli.sync" or "win.copy")
            {
                var refusal = await IdentityRefusalAsync(action, argsJson, tiaVersion).ConfigureAwait(false);
                if (refusal != null) return refusal;
            }
            var reply = await RawMergeAsync(action, argsJson, tiaVersion).ConfigureAwait(false);
            return AnnotateIdentityRisk(reply);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException or System.Text.Json.JsonException)
        {
            return $"Error: {ex.Message}";
        }
    }

    /// <summary>The engine transport without guard processing - the guard's own win.status reads use it, so annotation never re-triggers detection.</summary>
    private async Task<string> RawMergeAsync(string action, string? argsJson, int? tiaVersion)
    {
        var response = await SendAsync(
            new WorkerRequest
            {
                Method = "merge",
                MergeAction = action,
                MergeArgs = string.IsNullOrWhiteSpace(argsJson) ? "{}" : argsJson,
                TiaVersion = tiaVersion
            },
            MergeTimeout).ConfigureAwait(false);

        return response.Success
            ? response.Payload ?? "{}"
            : $"Error: {response.Error ?? $"The roll-out action '{action}' failed."}";
    }

    /// <summary>
    /// The pre-check for cli.sync and win.copy: assess the current identity risk and refuse with the
    /// named rows unless the arguments carry acceptIdentityRisk=true. The cli.sync plan file may be a
    /// path or a plan id; anything unreadable counts as no rows (fail-open) - the engine's own
    /// fingerprints still guard staleness.
    /// </summary>
    private async Task<string?> IdentityRefusalAsync(string action, string? argsJson, int? tiaVersion)
    {
        var accepted = false;
        if (!string.IsNullOrWhiteSpace(argsJson)
            && JsonDocument.Parse(argsJson).RootElement.TryGetProperty("acceptIdentityRisk", out var flag)
            && flag.ValueKind == JsonValueKind.True)
            accepted = true;
        if (accepted) return null;

        var assessment = action == "win.copy"
            ? await AssessFromLiveScreen(tiaVersion).ConfigureAwait(false)
            : await AssessFromSyncArgs(argsJson).ConfigureAwait(false);
        return assessment.HasRisk ? "Error: " + IdentityGuard.RefusalText(assessment.Rows) : null;
    }

    /// <summary>Plan-mode assessment from cli.sync arguments (planFile = path or plan id; id resolution fail-opens to no rows).</summary>
    private static Task<IdentityGuard.Assessment> AssessFromSyncArgs(string? argsJson)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(argsJson)) return Task.FromResult(NoRows);
            using var document = JsonDocument.Parse(argsJson);
            var root = document.RootElement;
            if (!root.TryGetProperty("planFile", out var planProperty) || planProperty.ValueKind != JsonValueKind.String) return Task.FromResult(NoRows);
            var planFile = planProperty.GetString() ?? "";
            if (!File.Exists(planFile)) return Task.FromResult(NoRows);
            var planJson = File.ReadAllText(planFile);
            var manifest = ReadManifest(planJson);
            return Task.FromResult(IdentityGuard.AssessPlan(planJson, manifest));
        }
        catch (System.Text.Json.JsonException)
        {
            return Task.FromResult(NoRows);
        }
    }

    /// <summary>Screen-mode assessment from a fresh win.status read through the raw transport (ticks may have changed since the last annotated reply).</summary>
    private async Task<IdentityGuard.Assessment> AssessFromLiveScreen(int? tiaVersion)
    {
        var screen = await RawMergeAsync("win.status", "{}", tiaVersion).ConfigureAwait(false);
        return AssessScreenReply(screen);
    }

    /// <summary>Screen-mode assessment of any win.status-shaped reply JSON.</summary>
    internal static IdentityGuard.Assessment AssessScreenReply(string screen)
    {
        try
        {
            using var document = JsonDocument.Parse(screen);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("snapshotDir", out var dirProperty)
                || dirProperty.ValueKind != JsonValueKind.String) return NoRows;
            var manifestPath = Path.Combine(dirProperty.GetString() ?? "", "manifest.csv");
            var manifest = File.Exists(manifestPath) ? File.ReadAllText(manifestPath) : null;
            return IdentityGuard.AssessScreen(screen, manifest);
        }
        catch (System.Text.Json.JsonException)
        {
            return NoRows;
        }
    }

    /// <summary>Reads the manifest.csv named by a plan JSON's snapshotDir; null when absent (fail-open).</summary>
    private static string? ReadManifest(string planJson)
    {
        try
        {
            using var document = JsonDocument.Parse(planJson);
            if (!document.RootElement.TryGetProperty("snapshotDir", out var dirProperty) || dirProperty.ValueKind != JsonValueKind.String) return null;
            var manifestPath = Path.Combine(dirProperty.GetString() ?? "", "manifest.csv");
            return File.Exists(manifestPath) ? File.ReadAllText(manifestPath) : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>Adds identityRisk / identityRiskText (and per-object flags) to a Review-state reply; other replies pass through byte-identical.</summary>
    internal static string AnnotateIdentityRisk(string reply)
    {
        try
        {
            using var document = JsonDocument.Parse(reply);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("state", out var state)
                || !string.Equals(state.GetString(), "Review", StringComparison.Ordinal))
                return reply;
            var assessment = AssessScreenReply(reply);
            if (!assessment.HasRisk) return reply;
            if (JsonNode.Parse(reply) is not JsonObject node) return reply;
            var rows = new JsonArray();
            foreach (var row in assessment.Rows)
            {
                var objectNode = new JsonObject
                {
                    ["name"] = row.Name,
                    ["kind"] = row.Kind,
                    ["plcs"] = new JsonArray(row.Plcs.Select(p => JsonValue.Create(p)).ToArray()),
                    ["versions"] = row.Versions,
                };
                rows.Add(objectNode);
            }
            node["identityRisk"] = rows;
            node["identityRiskText"] = IdentityGuard.RefusalText(assessment.Rows);
            foreach (var row in assessment.Rows)
                if (node["objects"] is JsonArray objects)
                    foreach (var objectNode in objects.OfType<JsonObject>().Where(o => string.Equals((o["name"] as JsonValue)?.GetValue<string>(), row.Name, StringComparison.OrdinalIgnoreCase)))
                        objectNode["identityRisk"] = true;
            return node.ToJsonString(JsonSerializerOptions);
        }
        catch (System.Text.Json.JsonException)
        {
            return reply;
        }
    }

    private static readonly IdentityGuard.Assessment NoRows = new(Array.Empty<IdentityGuard.RiskRow>(), "");

    private static readonly JsonSerializerOptions JsonSerializerOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
}
