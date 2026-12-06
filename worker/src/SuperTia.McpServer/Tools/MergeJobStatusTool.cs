using System.ComponentModel;
using ModelContextProtocol.Server;
using SuperTia.McpServer.Worker;

namespace SuperTia.McpServer.Tools;

[McpServerToolType]
public static class MergeJobStatusTool
{
    [McpServerTool(Name = "merge_job_status")]
    [Description("The progress and the result of a roll-out job (merge_list, merge_init, merge_snapshot, merge_diff, merge_plan, merge_sync, merge_rollback, merge_copy, merge_undo, merge_hmi_copy, merge_hmi_undo, and the reading actions through merge_action): the lines after the cursor, state running | done | failed | stopped, and when it ended the result (the screen, or the command's output and code; a refusal says its reason). Call with after = cursor of the last answer until the state is no longer running.")]
    public static Task<string> JobStatus(
        OpennessWorkerClient workerClient,
        [Description("The job id.")] string id,
        [Description("Give only the lines after this cursor (the cursor of the last answer); 0 for all.")] int after = 0,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        => workerClient.MergeAsync("job.status", MergeToolSupport.ArgsJson(new Dictionary<string, object?> { ["id"] = id, ["after"] = after }), tiaVersion);
}
