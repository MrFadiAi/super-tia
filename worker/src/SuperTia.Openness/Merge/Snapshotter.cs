using System.Diagnostics;
using System.Text;
using SuperTia.Merge;
using SuperTia.Merge.Exports;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Window;

namespace SuperTia.Openness.Merge;

public sealed class SnapshotRunResult
{
    internal SnapshotRunResult(Snapshot snapshot, TimeSpan duration, int reused, string baselineAt, int completed)
    {
        Snapshot = snapshot;
        Duration = duration;
        Reused = reused;
        ReusedBaselineAt = baselineAt;
        Completed = completed;
    }

    public Snapshot Snapshot { get; }
    public TimeSpan Duration { get; }

    /// <summary>How many objects this run took from the baseline reading instead of exporting.</summary>
    public int Reused { get; }

    /// <summary>CreatedUtc of the baseline reading, empty when the run read everything.</summary>
    public string ReusedBaselineAt { get; }

    /// <summary>
    /// How many blocks TIA Portal exported without their "AutoNumber" and "MemoryLayout" lines, which were then
    /// completed with the same block elsewhere (see <see cref="BlockExportCompletion"/>).
    /// </summary>
    public int Completed { get; }
}

/// <summary>The connection to TIA Portal was lost during the export; no snapshot was written.</summary>
public sealed class SnapshotException : Exception
{
    public SnapshotException(string message) : base(message) { }
}

/// <summary>
/// Exports every object of the given PLCs into a snapshot folder. Reads the project; never writes it.
/// A snapshot is only written when every PLC was processed. Objects that cannot be exported are recorded
/// with the reason; a run of failed exports in a row means that TIA Portal stopped responding, and the
/// snapshot is abandoned instead of being written with thousands of failed objects.
/// </summary>
public static class Snapshotter
{
    /// <summary>This many export failures in a row are treated as a lost connection, not as broken objects.</summary>
    private const int ConsecutiveFailuresLimit = 20;


    /// <summary>
    /// earlier holds earlier readings of the project, the newest first (see BaselineReuse.EarlierSnapshots); they
    /// are only loaded when a block that TIA Portal exported without its attribute lines needs one as evidence.
    /// </summary>
    public static SnapshotRunResult Run(string projectPath, string outDir, IReadOnlyList<PlcSoftwareHandle> plcs,
        Action<SnapshotProgress>? progress, Snapshot? baseline = null, IEnumerable<Snapshot>? earlier = null)
    {
        var clock = Stopwatch.StartNew();
        outDir = Path.GetFullPath(outDir);
        // An existing folder given with --out belongs to the user and is never removed; a folder this run
        // created is removed when the run fails, so that no incomplete snapshot is left behind.
        var createdOutDir = !Directory.Exists(outDir);
        var objectsDir = Path.Combine(outDir, "objects");
        var tempDir = Path.Combine(outDir, "temp");
        Directory.CreateDirectory(objectsDir);
        Directory.CreateDirectory(tempDir);

        var objectsByPlc = plcs.Select(plc => new { Plc = plc, Objects = Inventory.ListObjects(plc) }).ToList();
        var total = objectsByPlc.Sum(p => p.Objects.Count);
        var infos = new List<PlcInfo>();
        var entries = new List<ManifestEntry>();
        var done = 0;
        var contentHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var consecutiveFailures = 0;
        var reused = 0;
        var bare = new List<ManifestEntry>();
        var memoryLayout = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var baselineIndex = BaselineReuse.Index(baseline, projectPath);
        string lastFailure = "";
        string lastPlc = "";
        try
        {
            for (var index = 0; index < objectsByPlc.Count; index++)
            {
                var pair = objectsByPlc[index];
                lastPlc = pair.Plc.PlcName;
                infos.Add(new PlcInfo { Plc = pair.Plc.PlcName, Device = pair.Plc.DeviceName, Family = pair.Plc.Family });
                foreach (var handle in pair.Objects)
                {
                    var entry = new ManifestEntry
                    {
                        Plc = pair.Plc.PlcName,
                        Device = pair.Plc.DeviceName,
                        Family = pair.Plc.Family,
                        Kind = handle.Kind,
                        BlockType = handle.BlockType,
                        Language = handle.Language,
                        Number = handle.Number,
                        GroupPath = handle.GroupPath,
                        Name = handle.Name,
                        Modified = handle.Modified
                    };
                    if (!handle.IsExportable)
                    {
                        entry.Status = handle.NotExportableStatus;
                        entry.Message = handle.NotExportableReason;
                    }
                    else if (TryReuse(baseline, baselineIndex, entry, objectsDir))
                    {
                        reused++;
                        // A row that an earlier reading could not complete may find its evidence in this reading.
                        if (handle.Kind == ObjectKind.Block && !string.Equals(handle.BlockType, "InstanceDB", StringComparison.OrdinalIgnoreCase)
                            && !HasMemoryLayout(objectsDir, entry.Hash, memoryLayout))
                            bare.Add(entry);
                    }
                    else
                    {
                        var temp = Path.Combine(tempDir, Guid.NewGuid().ToString("N") + ".xml");
                        try
                        {
                            handle.Export(new FileInfo(temp));
                            // Strip export metadata (V16's <DocumentInfo> with its wall-clock <Created>
                            // stamp, block Created/LastEdit lines) before the file is hashed and stored:
                            // without this, every fresh V16 export flips the logical hash and identical
                            // PLCs compare as changed. Degrades to the raw file on parse failure.
                            ExportCanonical.StripExportMetadata(temp);
                            var bytes = File.ReadAllBytes(temp);
                            entry.Hash = Hashing.Sha256Hex(bytes);
                            entry.Bytes = bytes.Length;
                            entry.Status = ExportStatus.Ok;
                            // TIA Portal does not always write the "AutoNumber" and "MemoryLayout" lines of a block: remember
                            // such an export, it is completed after the whole project was read (BlockExportCompletion).
                            if (handle.Kind == ObjectKind.Block && !string.Equals(handle.BlockType, "InstanceDB", StringComparison.OrdinalIgnoreCase)
                                && !Encoding.ASCII.GetString(bytes).Contains("<MemoryLayout>", StringComparison.Ordinal))
                                bare.Add(entry);
                            // Equal objects are stored once, so the logical hash is computed once per distinct file:
                            // parsing every export costs more than exporting it, and most PLCs share most objects.
                            var target = Path.Combine(objectsDir, entry.Hash + ".xml");
                            if (File.Exists(target))
                            {
                                File.Delete(temp);
                                if (!contentHashes.TryGetValue(entry.Hash, out var known)) contentHashes[entry.Hash] = known = ContentHash(target);
                                entry.ContentHash = known;
                            }
                            else
                            {
                                entry.ContentHash = ContentHash(temp);
                                contentHashes[entry.Hash] = entry.ContentHash;
                                File.Move(temp, target);
                            }
                            consecutiveFailures = 0;
                        }
                        catch (Exception ex)
                        {
                            entry.Status = ClassifyFailure(ex, out var message);
                            entry.Message = message;
                            entry.Hash = "";
                            TryDelete(temp);
                            consecutiveFailures++;
                            lastFailure = message;
                            if (consecutiveFailures >= ConsecutiveFailuresLimit)
                                throw new SnapshotException("TIA Portal stopped responding while exporting PLC " + pair.Plc.PlcName
                                    + " (object '" + handle.Name + "'): " + lastFailure
                                    + ". " + done + " of " + total + " objects were processed. The snapshot was not written.");
                        }
                    }
                    entries.Add(entry);
                    done++;
                    progress?.Invoke(new SnapshotProgress { Plc = pair.Plc.PlcName, Done = done, Total = total, PlcIndex = index + 1, Plcs = objectsByPlc.Count });
                }
            }
            TryDeleteFolder(tempDir);
            var completed = BlockExportCompletion.Complete(entries, bare, hash => Path.Combine(objectsDir, hash + ".xml"),
                Earlier(baseline, earlier, outDir), (reading, hash) => Bring(reading, hash, objectsDir));
            Snapshot.Write(outDir, projectPath, infos, entries);
            return new SnapshotRunResult(Snapshot.Load(outDir), clock.Elapsed, reused, baseline?.CreatedUtc ?? "", completed.Count);
        }
        catch (Exception ex) when (ex is SnapshotException || ex is InvalidOperationException || ex is System.Runtime.Remoting.RemotingException)
        {
            // Leave no half snapshot behind: a later diff must not read it as a complete one.
            TryDeleteFolder(tempDir);
            if (createdOutDir) TryDeleteFolder(outDir);
            else
            {
                TryDeleteFolder(Path.Combine(outDir, "objects"));
                TryDelete(Path.Combine(outDir, Snapshot.InfoFileName));
                TryDelete(Path.Combine(outDir, Snapshot.ManifestFileName));
            }
            if (ex is SnapshotException lost) throw lost;
            throw new SnapshotException("Exporting stopped at PLC '" + lastPlc + "' after " + done + " of " + total + " objects: "
                + ex.Message + ". The snapshot was not written.");
        }
    }

    /// <summary>
    /// Takes an object from the baseline reading when its identity and its modified date match a row there:
    /// TIA Portal stamps a date on every change, so an unchanged date means unchanged content. Copies the
    /// exported XML from the baseline folder when the new snapshot does not have it yet; when that copy
    /// fails, the object is exported as usual.
    /// </summary>
    private static bool TryReuse(Snapshot? baseline, Dictionary<string, ManifestEntry>? index, ManifestEntry entry, string objectsDir)
    {
        if (baseline is null) return false;
        var reuse = BaselineReuse.Find(index, entry);
        if (reuse is null) return false;
        var target = Path.Combine(objectsDir, reuse.Hash + ".xml");
        if (!File.Exists(target))
        {
            // A copy that fails half-way must not leave a truncated file behind: the export that follows would find
            // it under its own hash and trust it.
            try { File.Copy(baseline.ObjectPath(reuse.Hash), target); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { TryDelete(target); return false; }
            if (new FileInfo(target).Length != reuse.Bytes) { TryDelete(target); return false; }
        }
        entry.Hash = reuse.Hash;
        entry.Bytes = reuse.Bytes;
        entry.ContentHash = reuse.ContentHash;
        entry.Status = reuse.Status;
        entry.Message = reuse.Message;
        return true;
    }

    /// <summary>Copies an export of an earlier reading into the new snapshot; false when that is not possible.</summary>
    private static bool Bring(Snapshot reading, string hash, string objectsDir)
    {
        var target = Path.Combine(objectsDir, hash + ".xml");
        if (File.Exists(target)) return true;
        try { File.Copy(reading.ObjectPath(hash), target); return true; }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { TryDelete(target); return false; }
    }

    /// <summary>The baseline first, then the other earlier readings of the project; never the folder of the new snapshot itself.</summary>
    private static IEnumerable<Snapshot>? Earlier(Snapshot? baseline, IEnumerable<Snapshot>? earlier, string outDir)
    {
        if (baseline != null) yield return baseline;
        if (earlier == null) yield break;
        var own = Path.GetFullPath(outDir);
        foreach (var reading in earlier)
        {
            if (baseline != null && string.Equals(reading.Dir, baseline.Dir, StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(reading.Dir, own, StringComparison.OrdinalIgnoreCase)) continue;
            yield return reading;
        }
    }

    /// <summary>
    /// False for the export of a block that lacks its "MemoryLayout" line (see BlockExportCompletion). Read once
    /// per export of a reading (seen); an export that cannot be read now counts as complete, the completion is
    /// only a help.
    /// </summary>
    private static bool HasMemoryLayout(string objectsDir, string hash, Dictionary<string, bool> seen)
    {
        if (!seen.TryGetValue(hash, out var has))
        {
            try { has = ExportCanonical.HasMemoryLayout(Path.Combine(objectsDir, hash + ".xml")); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { has = true; }
            seen[hash] = has;
        }
        return has;
    }

    /// <summary>
    /// The logical hash of an export. When the file cannot be read as XML the result is empty and comparisons
    /// fall back to the file hash; the export itself was not the problem.
    /// </summary>
    private static string ContentHash(string path)
    {
        try { return ExportCanonical.Hash(path); }
        catch (Exception ex) when (ex is System.Xml.XmlException || ex is IOException || ex is UnauthorizedAccessException)
        {
            return "";
        }
    }

    private static ExportStatus ClassifyFailure(Exception exception, out string message)
    {
        var text = exception.Message;
        for (var inner = exception.InnerException; inner != null; inner = inner.InnerException)
            if (inner.Message.Length > text.Length) text = inner.Message;
        text = text.Replace("\r", " ").Replace("\n", " ").Trim();
        if (text.IndexOf("Inconsistent", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            message = "inconsistent (not compiled)";
            return ExportStatus.Inconsistent;
        }
        if (text.IndexOf("know-how", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("protected", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            message = "know-how protected";
            return ExportStatus.Unsupported;
        }
        message = text.Length > 200 ? text.Substring(0, 200) + "..." : text;
        return ExportStatus.Failed;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static void TryDeleteFolder(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
