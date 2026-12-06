using System.Xml;
using System.Xml.Linq;
using SuperTia.Merge.Exports;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Diff;

/// <summary>Explains why two exports of the same object differ, in lines an engineer can read.</summary>
public static class ChangeDescriber
{
    public static List<string> Describe(ManifestEntry source, ManifestEntry target, Snapshot snapshot, int maxLines = 200)
    {
        var sourcePath = snapshot.ObjectPath(source.Hash);
        var targetPath = snapshot.ObjectPath(target.Hash);
        try
        {
            switch (source.Kind)
            {
                case ObjectKind.Block:
                    return DescribeBlock(XDocument.Load(sourcePath), XDocument.Load(targetPath), maxLines);
                case ObjectKind.Type:
                    return DataDefinitionDiff.Describe(
                        DataDefinitionReader.Read(sourcePath), DataDefinitionReader.Read(targetPath), maxLines);
                default:
                    return TagSetDiff.Describe(
                        TagSet.Read(new[] { new TableSource { Name = source.Name, Path = sourcePath } }),
                        TagSet.Read(new[] { new TableSource { Name = target.Name, Path = targetPath } }),
                        maxLines);
            }
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is XmlException || ex is InvalidDataException)
        {
            return new List<string> { "~ different; details are not available (" + ex.Message + ")" };
        }
    }

    private static List<string> DescribeBlock(XDocument sourceDocument, XDocument targetDocument, int maxLines)
    {
        var lines = new List<string>();
        var sourceHeader = BlockExport.ReadHeader(sourceDocument);
        var targetHeader = BlockExport.ReadHeader(targetDocument);

        if (sourceHeader.BlockType != targetHeader.BlockType)
            lines.Add("~ block type " + targetHeader.BlockType + " -> " + sourceHeader.BlockType);
        foreach (var s in sourceHeader.Attributes)
        {
            var current = targetHeader.Get(s.Key);
            if (!targetHeader.Has(s.Key) || current != s.Value)
                lines.Add("~ " + s.Key + ": " + (targetHeader.Has(s.Key) ? current : "(absent)") + " -> " + s.Value);
        }
        foreach (var t in targetHeader.Attributes)
            if (!sourceHeader.Has(t.Key)) lines.Add("~ " + t.Key + ": " + t.Value + " -> (absent)");

        lines.AddRange(MemberDiff.Describe(
            InterfaceReader.Read(BlockExport.Interface(sourceDocument)),
            InterfaceReader.Read(BlockExport.Interface(targetDocument))));

        var language = sourceHeader.Language.ToUpperInvariant();
        switch (language)
        {
            case "STL":
                lines.AddRange(StlDiff.Describe(StlRenderer.Read(sourceDocument), StlRenderer.Read(targetDocument)));
                break;
            case "SCL":
                lines.AddRange(SclDiff.Describe(SclRenderer.RenderLines(sourceDocument), SclRenderer.RenderLines(targetDocument)));
                break;
            case "DB":
                break;
            default:
                lines.Add("~ " + sourceHeader.Language + " code differs (this language is not rendered)");
                break;
        }
        if (lines.Count == 0) lines.Add("~ differs in details that are not rendered, for example network layout");
        return DiffLimits.Apply(lines, maxLines);
    }
}
