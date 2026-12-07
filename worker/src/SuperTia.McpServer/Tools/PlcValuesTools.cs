using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using ModelContextProtocol.Server;
using SuperTia.Contracts;
using SuperTia.McpServer.Worker;

namespace SuperTia.McpServer.Tools;

/// <summary>
/// Read-only live CPU values over S7comm (Sharp7). Openness cannot read live values (verified
/// against the installed V18/V21 API XMLs); these tools read over port 102 exactly like TIA's
/// online view. Read-only by construction: the client wrapper exposes no write surface, session
/// passwords are read-enabling only, and explicit CPU targeting is mandatory - the tools never
/// guess a CPU or scan a network.
/// </summary>
[McpServerToolType]
public static class PlcValuesTools
{
    [McpServerTool(Name = "test_plc_connection")]
    [Description("Test a live S7 connection to a CPU over port 102 (read-only, no TIA session needed when ip is given): reachability, CPU status (run/stop), order code and protection level. Explicit CPU targeting only - never scans a network. When protection level 2+ keeps reads out, supply the session password (read-enabling only; writes stay impossible).")]
    public static async Task<string> TestPlcConnection(
        OpennessWorkerClient workerClient,
        [Description("The CPU to test: device or software name (resolved against the open project), or pass ip/rack/slot explicitly.")] string? cpu = null,
        [Description("Explicit CPU IP override - skips the TIA session entirely.")] string? ip = null,
        [Description("Explicit rack (default 0).")] int? rack = null,
        [Description("Explicit slot (default 1).")] int? slot = null,
        [Description("S7 session password for protection levels 2+ (read-enabling only; writes stay impossible).")] string? password = null,
        [Description("Optional project path (needed when cpu is a project name and no session is bound).")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
    {
        return await workerClient.TestPlcConnectionAsync(cpu, ip, rack, slot, password, projectPath, tiaVersion).ConfigureAwait(false);
    }

    [McpServerTool(Name = "read_plc_values")]
    [Description("Read live values from a CPU over port 102 (read-only S7comm, like TIA's online view; Openness cannot read values). Items are ABSOLUTE addresses: %M10.0 bit, %MW10 word, %MD4 double word, %I4.0/%Q4.0 process image, DB5.DBD0 or %DB5.DBX0.1/DBB0/DBW2/DBD4 data blocks. Up to 20 items per call, per-item success/error. Explicit CPU targeting only - never scans a network. When protection level 2+ keeps reads out, supply the session password (read-enabling only). Optimized (non-standard) DBs and symbolic-only addresses cannot be read; resolve tag names via find_tags or export_tag_table_json first (they return the logical address to use here).")]
    public static async Task<string> ReadPlcValues(
        OpennessWorkerClient workerClient,
        [Description("The absolute addresses to read, each with an optional decode type (Bool, Byte, Word, Int, DInt, UDInt, Real, LReal, Char, S5Time, String, DTL) overriding the address-implied decoding.")] List<PlcValueItemInfo> items,
        [Description("The CPU to read: device or software name (resolved against the open project), or pass ip/rack/slot explicitly.")] string? cpu = null,
        [Description("Explicit CPU IP override - skips the TIA session entirely.")] string? ip = null,
        [Description("Explicit rack (default 0).")] int? rack = null,
        [Description("Explicit slot (default 1).")] int? slot = null,
        [Description("S7 session password for protection levels 2+ (read-enabling only; writes stay impossible).")] string? password = null,
        [Description("Optional project path (needed when cpu is a project name and no session is bound).")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
    {
        return await workerClient.ReadPlcValuesAsync(cpu, ip, rack, slot, password, items, projectPath, tiaVersion);
    }
}
