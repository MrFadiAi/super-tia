using System;

namespace SuperTia.Contracts;

/// <summary>
/// Argument validation helpers for the cross-reference tools, mirroring
/// <see cref="CrossReferenceFilterNames.TryNormalize"/>'s two-layer pattern.
/// </summary>
public static class CrossReferenceArgs
{
    /// <summary>
    /// Validates maxSources: null means the default (30); a value below 1 would stop the walk
    /// before reading anything and answer a false "no sources found", so it is rejected with a
    /// clear argument error instead.
    /// </summary>
    public static bool TryValidateMaxSources(int? maxSources, out string? error)
    {
        if (maxSources is null || maxSources >= 1)
        {
            error = null;
            return true;
        }

        error = $"Invalid maxSources '{maxSources}'. It must be at least 1 (it caps the top-level cross-reference sources). Omit it for the default of 30.";
        return false;
    }
}
