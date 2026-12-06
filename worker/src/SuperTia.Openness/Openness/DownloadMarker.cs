using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace SuperTia.Openness.Openness;

/// <summary>
/// Per-PLC "last successful download" timestamps, persisted across worker restarts
/// (%LOCALAPPDATA%\SuperTia\download-markers.json). A block counts as CHANGED for a
/// download when any of its modification timestamps (code/interface/creation) is newer
/// than the marker — i.e. it was touched offline since the last download THIS tool
/// performed. The changed-only download shields (leaves out) every global DB that is NOT
/// changed; DBs the user edited stay in scope and reinitialize, exactly the requested
/// semantics. First download of a PLC has no marker: nothing is shielded (baseline).
/// </summary>
public static class DownloadMarker
{
    private static readonly string StateDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SuperTia");
    private static readonly string StateFile = Path.Combine(StateDir, "download-markers.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static Dictionary<string, string>? _cache;

    public static DateTime? Get(string projectName, string plcName)
    {
        var markers = Load();
        if (markers.TryGetValue(Key(projectName, plcName), out var raw)
            && DateTime.TryParse(raw, null, System.Globalization.DateTimeStyles.RoundtripKind, out var stamp))
        {
            return stamp.ToLocalTime();
        }

        return null;
    }

    public static void Set(string projectName, string plcName)
    {
        var markers = Load();
        markers[Key(projectName, plcName)] = DateTime.Now.ToString("O");
        Directory.CreateDirectory(StateDir);
        File.WriteAllText(StateFile, JsonSerializer.Serialize(markers, JsonOptions));
        _cache = markers;
    }

    private static Dictionary<string, string> Load()
    {
        if (_cache is not null)
        {
            return _cache;
        }

        try
        {
            if (File.Exists(StateFile))
            {
                return _cache = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(StateFile)) ?? new();
            }
        }
        catch
        {
            /* corrupt/unreadable state = no markers (baseline download) */
        }

        return _cache = new Dictionary<string, string>();
    }

    private static string Key(string projectName, string plcName)
        => $"{projectName}|{plcName}";
}
