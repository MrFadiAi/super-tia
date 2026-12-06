using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Siemens.Engineering;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using SuperTia.Contracts;

namespace SuperTia.Openness.Openness;

/// <summary>
/// SHIELD MODE — "download only the changed blocks" invented around the Openness API gap:
/// a software download only reinitializes DBs that are IN the offline software, and a
/// normal download never deletes online blocks that are missing offline
/// (SelectiveDeleteDownload defaults to NoAction — that config exists precisely because
/// plain downloads don't delete). So: export the global DBs, DELETE them offline (they
/// leave the download scope), download the program (FC/FB/OB changes transfer; online DBs
/// and their live values are untouched), then re-import the DBs to restore the offline
/// project. No values are ever read or written — the DBs are simply not in the payload.
///
/// Safety: every DB is exported to disk BEFORE deletion; the download runs inside
/// try/finally with the re-import in finally, so even a failed download restores the
/// project. The shield folder path is reported for manual recovery in the worst case.
/// </summary>
public static class PlcDbShield
{
    public sealed class ShieldedDb
    {
        public string Name = "";
        public int Number;
        public string GroupPath = "";
        public PlcBlockGroup Group = null!;
        public string File = "";
    }

    public sealed class ShieldReport
    {
        public int Shielded;
        public int Reimported;
        public List<string> FailedToExport = new();
        public List<string> FailedToReimport = new();
        public string? Folder;
    }

    /// <summary>Export every global DB (per group, preserving folder location) to a temp
    /// folder, then delete it offline. Know-how-protected DBs cannot be exported — they are
    /// skipped and named (they stay in the download scope). Instance DBs are never shielded
    /// (they belong to their FBs; deleting them breaks the FB instance).
    /// <paramref name="shouldShield"/> gates per DB (null = shield all) — the changed-only
    /// download passes "unchanged since the last download marker".</summary>
    public static ShieldReport Shield(PlcSoftware plcSoftware, out List<ShieldedDb> shielded, Func<GlobalDB, bool>? shouldShield = null)
    {
        var report = new ShieldReport();
        var folder = Path.Combine(Path.GetTempPath(), "supertia-shield-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        report.Folder = folder;

        shielded = new List<ShieldedDb>();
        var candidates = new List<(PlcBlockGroup Group, string GroupPath, GlobalDB Db)>();
        CollectGlobalDbs(plcSoftware.BlockGroup, "", candidates);

        foreach (var (group, groupPath, db) in candidates)
        {
            string name;
            int number;
            try
            {
                name = db.Name;
                number = db.Number;
            }
            catch (EngineeringException)
            {
                continue;
            }

            if (shouldShield is not null && !shouldShield(db))
            {
                continue; // changed (or first baseline) — stays in the download scope
            }

            var file = Path.Combine(folder, $"{number:D5}_{Sanitize(name)}.xml");
            try
            {
                db.Export(new FileInfo(file), ExportOptions.WithDefaults);
            }
            catch (Exception)
            {
                report.FailedToExport.Add(name + " (export failed — left in download scope)");
                continue;
            }

            shielded.Add(new ShieldedDb { Name = name, Number = number, GroupPath = groupPath, Group = group, File = file });
        }

        // Delete only AFTER every export succeeded for the batch — a mid-list failure
        // would otherwise leave a half-shielded project.
        foreach (var item in shielded)
        {
            // Resolve fresh by name: the object references from collection time are used
            // only for metadata; Find gives the live object to delete.
            var block = FindBlockByName(plcSoftware, item.Name);
            if (block is null)
            {
                report.FailedToReimport.Add(item.Name + " (vanished before deletion)");
                continue;
            }
            block.Delete();
            report.Shielded++;
        }

        return report;
    }

    /// <summary>Re-import the shielded DBs into their original groups. Called in a finally
    /// block — the offline project must be restored regardless of the download outcome.</summary>
    public static void Unshield(List<ShieldedDb> shielded, ShieldReport report)
    {
        foreach (var item in shielded)
        {
            try
            {
                item.Group.Blocks.Import(new FileInfo(item.File), ImportOptions.Override);
                report.Reimported++;
            }
            catch (Exception ex)
            {
                report.FailedToReimport.Add($"{item.Name} (re-import failed: {ex.Message} — XML kept at {item.File})");
            }
        }
    }

    private static void CollectGlobalDbs(
        PlcBlockGroup group,
        string groupPath,
        List<(PlcBlockGroup, string, GlobalDB)> into)
    {
        foreach (var block in group.Blocks)
        {
            if (block is GlobalDB db)
            {
                into.Add((group, groupPath, db));
            }
        }

        foreach (var child in group.Groups)
        {
            CollectGlobalDbs(child, string.IsNullOrEmpty(groupPath) ? child.Name : groupPath + "/" + child.Name, into);
        }
    }

    private static PlcBlock? FindBlockByName(PlcSoftware plcSoftware, string name)
    {
        return FindInGroup(plcSoftware.BlockGroup, name);
    }

    private static PlcBlock? FindInGroup(PlcBlockGroup group, string name)
    {
        foreach (var block in group.Blocks)
        {
            try
            {
                if (string.Equals(block.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return block;
                }
            }
            catch (EngineeringException) { /* disposed/skip */ }
        }

        foreach (var child in group.Groups)
        {
            var found = FindInGroup(child, name);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static string Sanitize(string name)
    {
        var chars = name.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (Path.GetInvalidFileNameChars().Contains(chars[i]) || chars[i] == ' ')
            {
                chars[i] = '_';
            }
        }

        return new string(chars);
    }
}
