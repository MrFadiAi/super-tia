using System.Xml;
using System.Xml.Linq;
using SuperTia.Merge.Exports;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Planning;

/// <summary>
/// Reads the exports of a snapshot once and answers questions about them: which objects an export refers to,
/// which PLC data types it uses, of which FB an instance DB is. The plan and the sync both ask these questions.
/// An export that cannot be read counts as referring to nothing.
/// </summary>
public sealed class ExportIndex
{
    private readonly Dictionary<string, XDocument> _documents = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DataDefinition> _definitions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> _references = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> _types = new(StringComparer.OrdinalIgnoreCase);

    public ExportIndex(Snapshot snapshot)
    {
        Snapshot = snapshot;
    }

    public Snapshot Snapshot { get; }

    /// <summary>Every exportable object of the PLC: blocks, PLC data types and tag tables that have an export.</summary>
    public IReadOnlyList<ManifestEntry> ExportedOf(string plc) =>
        Snapshot.EntriesOf(plc).Where(e => e.IsExported).ToList();

    public XDocument Document(ManifestEntry entry)
    {
        var path = Snapshot.ObjectPath(entry.Hash);
        if (!_documents.TryGetValue(path, out var document))
        {
            try { document = XDocument.Load(path); }
            catch (Exception ex) when (IsUnreadable(ex)) { document = new XDocument(); }
            _documents[path] = document;
        }
        return document;
    }

    /// <summary>The FB an instance DB belongs to; empty for anything else and when it cannot be read.</summary>
    public string InstanceOf(ManifestEntry entry)
    {
        if (entry.BlockType != "InstanceDB") return "";
        var path = Snapshot.ObjectPath(entry.Hash);
        if (!_definitions.TryGetValue(path, out var definition))
        {
            try { definition = DataDefinitionReader.Read(path); }
            catch (Exception ex) when (IsUnreadable(ex)) { definition = new DataDefinition(); }
            _definitions[path] = definition;
        }
        return definition.Header.Where(h => h.Key == "InstanceOfName").Select(h => h.Value).FirstOrDefault() ?? "";
    }

    /// <summary>Names of the PLC data types that the interface of the block or type uses, also inside arrays.</summary>
    public HashSet<string> UsedTypes(ManifestEntry entry) => Cached(_types, entry, BlockReferences.UsedTypes);

    /// <summary>Names of the blocks, data types, DBs and tags that a block refers to.</summary>
    public HashSet<string> References(ManifestEntry entry) => Cached(_references, entry, BlockReferences.ReadDocument);

    private HashSet<string> Cached(Dictionary<string, HashSet<string>> cache, ManifestEntry entry, Func<XDocument, HashSet<string>> read)
    {
        var path = Snapshot.ObjectPath(entry.Hash);
        if (!cache.TryGetValue(path, out var names)) cache[path] = names = read(Document(entry));
        return names;
    }

    internal static bool IsUnreadable(Exception ex) =>
        ex is IOException || ex is UnauthorizedAccessException || ex is XmlException || ex is InvalidDataException;
}
