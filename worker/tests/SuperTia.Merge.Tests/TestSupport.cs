using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SuperTia.Merge;
using SuperTia.Merge.Exports;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Tests;

/// <summary>A temporary folder that is deleted when the test ends.</summary>
internal sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tiamerge-tests-" + Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Path);

    public void Dispose()
    {
        try { Directory.Delete(Path, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

internal static class Fixtures
{
    public static string File(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
}

/// <summary>One PLC of a test snapshot: its objects are copies of fixture files.</summary>
internal sealed class PlcSpec
{
    public string Plc = "";
    public string Device = "";
    public string Family = "";
    public List<(ObjectKind Kind, string Group, string Name, string Fixture)> Objects = new();

    public static PlcSpec Create(string plc, string family, params (ObjectKind, string, string, string)[] objects) => new()
    {
        Plc = plc,
        Device = plc,
        Family = family,
        Objects = objects.ToList()
    };
}

/// <summary>Writes a snapshot and edits its manifest afterwards, the way TIA Portal would differ from it.</summary>
internal static class SnapshotBuilder
{
    /// <summary>Writes a complete snapshot folder and returns its path.</summary>
    public static string Build(string root, params PlcSpec[] plcs)
    {
        var objects = System.IO.Path.Combine(root, "objects");
        Directory.CreateDirectory(objects);
        var infos = new List<PlcInfo>();
        var entries = new List<ManifestEntry>();
        foreach (var spec in plcs)
        {
            infos.Add(new PlcInfo { Plc = spec.Plc, Device = spec.Device, Family = spec.Family });
            foreach (var o in spec.Objects)
            {
                var bytes = File.ReadAllBytes(Fixtures.File(o.Fixture));
                var hash = Hashing.Sha256Hex(bytes);
                var target = System.IO.Path.Combine(objects, hash + ".xml");
                if (!File.Exists(target)) File.WriteAllBytes(target, bytes);
                var blockType = "";
                var language = "";
                var number = 0;
                if (o.Kind == ObjectKind.Block)
                {
                    var header = BlockExport.ReadHeader(XDocument.Load(Fixtures.File(o.Fixture)));
                    blockType = header.BlockType;
                    language = header.Language;
                    number = header.Number;
                }
                entries.Add(new ManifestEntry
                {
                    Plc = spec.Plc, Device = spec.Device, Family = spec.Family, Kind = o.Kind, GroupPath = o.Group, Name = o.Name,
                    BlockType = blockType, Language = language, Number = number,
                    Status = ExportStatus.Ok, Hash = hash, Bytes = bytes.Length,
                    ContentHash = ExportCanonical.Hash(Fixtures.File(o.Fixture))
                });
            }
        }
        Snapshot.Write(root, @"D:\Proj\Test.ap18", infos, entries);
        return root;
    }

    /// <summary>Marks one object of one PLC as not exported, as Openness reports it for an uncompiled block.</summary>
    public static void SetStatus(string snapshotDir, string plc, string name, ExportStatus status, string message) =>
        Edit(snapshotDir, plc, name, f =>
        {
            f[10] = status.ToString();
            f[11] = message;
            f[12] = "";
            f[14] = "";
        });

    /// <summary>Sets the modification date of one object of one PLC, as if it had been edited at that time.</summary>
    public static void SetModified(string snapshotDir, string plc, string name, string modified) =>
        Edit(snapshotDir, plc, name, f => f[9] = modified);

    /// <summary>Gives one block of one PLC another number, as if the fixture had been exported with it.</summary>
    public static void SetNumber(string snapshotDir, string plc, string name, int number) =>
        Edit(snapshotDir, plc, name, f => f[6] = number.ToString());

    /// <summary>Renames one object of one PLC, as if it were spelled differently in that PLC.</summary>
    public static void Rename(string snapshotDir, string plc, string name, string newName) =>
        Edit(snapshotDir, plc, name, f => f[8] = newName);

    /// <summary>Renames the device of one PLC; the device name is not part of what a PLC is.</summary>
    public static void SetDevice(string snapshotDir, string plc, string device) =>
        Edit(snapshotDir, plc, f => f[1] = device);

    /// <summary>Gives one object of one PLC the content of a file: it gets the hash of that file.</summary>
    public static void SetContent(string snapshotDir, string plc, string name, string path)
    {
        var bytes = File.ReadAllBytes(path);
        var hash = Hashing.Sha256Hex(bytes);
        var target = System.IO.Path.Combine(snapshotDir, "objects", hash + ".xml");
        if (!File.Exists(target)) File.WriteAllBytes(target, bytes);
        Edit(snapshotDir, plc, name, f =>
        {
            f[12] = hash;
            f[13] = bytes.Length.ToString();
            f[14] = ExportCanonical.Hash(path);
        });
    }

    /// <summary>Copies a file with changed text and returns the path of the copy.</summary>
    public static string Copy(string dir, string name, string source, Func<string, string> change)
    {
        var path = System.IO.Path.Combine(dir, name);
        File.WriteAllText(path, change(File.ReadAllText(source)), new UTF8Encoding(true));
        return path;
    }

    /// <summary>A copy of an STL export in which every statement id got a prefix, as TIA Portal renumbers them after an import.</summary>
    public static string Renumbered(string dir, string path) =>
        Copy(dir, "renumbered-" + System.IO.Path.GetFileName(path), path, text => Regex.Replace(text, "UId=\"([0-9A-Fa-f]+)\"", "UId=\"7$1\""));

    /// <summary>Removes one object of one PLC from the manifest, as if it had been deleted there.</summary>
    public static void Remove(string snapshotDir, string plc, string name)
    {
        var manifest = System.IO.Path.Combine(snapshotDir, Snapshot.ManifestFileName);
        var lines = File.ReadAllLines(manifest).ToList();
        for (var i = lines.Count - 1; i >= 1; i--)
        {
            var f = Csv.ParseLine(lines[i]);
            if (f[0] == plc && f[8] == name) lines.RemoveAt(i);
        }
        File.WriteAllLines(manifest, lines);
    }

    /// <summary>Reverses the rows of the manifest: the order of the rows means nothing.</summary>
    public static void ReverseRows(string snapshotDir)
    {
        var manifest = System.IO.Path.Combine(snapshotDir, Snapshot.ManifestFileName);
        var lines = File.ReadAllLines(manifest).ToList();
        var rows = lines.Skip(1).Reverse().ToList();
        lines.RemoveRange(1, lines.Count - 1);
        lines.AddRange(rows);
        File.WriteAllLines(manifest, lines);
    }

    /// <summary>A snapshot of TiaMerge 0.1 ends after the "bytes" column.</summary>
    public static void StripContentHashColumn(string snapshotDir)
    {
        var manifest = System.IO.Path.Combine(snapshotDir, Snapshot.ManifestFileName);
        File.WriteAllLines(manifest, File.ReadAllLines(manifest).Select(line =>
        {
            var f = Csv.ParseLine(line);
            return Csv.FormatLine(f.Take(f.Length - 1).ToArray());
        }));
    }

    private static void Edit(string snapshotDir, string plc, Action<string[]> change) =>
        Edit(snapshotDir, f =>
        {
            if (f[0] == plc) change(f);
        });

    private static void Edit(string snapshotDir, string plc, string name, Action<string[]> change) =>
        Edit(snapshotDir, f =>
        {
            if (f[0] == plc && f[8] == name) change(f);
        });

    private static void Edit(string snapshotDir, Action<string[]> change)
    {
        var manifest = System.IO.Path.Combine(snapshotDir, Snapshot.ManifestFileName);
        var lines = File.ReadAllLines(manifest).ToList();
        for (var i = 1; i < lines.Count; i++)
        {
            var fields = Csv.ParseLine(lines[i]);
            change(fields);
            lines[i] = Csv.FormatLine(fields);
        }
        File.WriteAllLines(manifest, lines);
    }
}

/// <summary>
/// A test on the real exports of the customer's PLC programs (Fixtures\private\real). That folder is on this
/// machine only and is never committed, so a test that needs it is skipped with this reason where it is absent:
/// a fresh clone stays green.
/// </summary>
public sealed class RealFactAttribute : FactAttribute
{
    public RealFactAttribute()
    {
        if (!Directory.Exists(Fixtures.File("private") + Path.DirectorySeparatorChar + "real"))
            Skip = "Fixtures/private/real is absent on this machine (the real exports are not in the repository).";
    }
}
