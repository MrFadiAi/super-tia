using System;
using System.Collections.Generic;

namespace SuperTia.Contracts;

/// <summary>
/// Which requests of the worker change a TIA Portal project or a PLC, and so may only run one at a time on the
/// whole computer (<see cref="MachineWriteLock"/>): writes, compiles, downloads, start and stop, and everything
/// that opens, saves or closes a project. Reading requests run side by side with those of other sessions.
/// </summary>
public static class WriteGate
{
    private static readonly HashSet<string> ExclusiveMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        // The project
        "open_project", "create_project", "save_project", "save_project_as", "archive_project", "retrieve_project", "close_project", "knowhow_unlock",
        // Blocks and types
        "update_block_logic", "duplicate_block", "delete_block", "create_block_group", "delete_block_group", "update_type_content", "compile_check",
        // Tags, tables and constants
        "create_tag_table", "delete_tag_table", "create_tag", "update_tag", "delete_tag",
        "create_user_constant", "update_user_constant", "delete_user_constant",
        // Hardware and networks
        "add_network_device", "configure_network_device", "create_subnet", "update_subnet", "delete_subnet",
        // HMI
        "import_hmi_screen",
        "create_hmi_screen",
        "create_hmi_tag", "update_hmi_tag", "delete_hmi_tag", "delete_hmi_screen",
        // The PLC
        "start_plc", "stop_plc", "download_plc",
    };

    /// <summary>The request of the worker's <c>merge</c> method: only its writing actions need the lock.</summary>
    public const string MergeMethod = "merge";

    /// <summary>True when the request may only run while no other session changes a project or a PLC.</summary>
    public static bool Exclusive(string? method) => method != null && ExclusiveMethods.Contains(method);

    /// <summary>The exclusive methods, in the order of the list.</summary>
    public static IReadOnlyList<string> Methods { get; } = new List<string>(ExclusiveMethods);
}
