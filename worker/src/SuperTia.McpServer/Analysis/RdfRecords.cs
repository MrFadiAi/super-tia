// Compiled WinCC Unified files (screen_*.rdf, dpIdentification.rdf, ...) store their strings as
// tagged length-prefixed records. Screen files carry 0x0e-tagged records (0x0e, 1 length byte,
// then that many bytes); dpIdentification.rdf carries bare length-prefixed names after 0x70
// markers. The reader is deliberately tolerant: one unknown tag byte must not end the scan.

using System.Buffers;
using System.Text;

namespace SuperTia.McpServer.Analysis;

/// <summary>One decoded string record from a compiled RDF file.</summary>
public sealed record RdfRecord(int Offset, string Text)
{
    /// <summary>Byte length of the whole record on disk (tag byte + length byte + payload).</summary>
    public int Length => Text.Length + 2;
}

public static class RdfRecords
{
    /// <summary>All 0x0e-tagged printable string records in <paramref name="data"/>, in file order.
    /// A record is kept only when its whole payload decodes as printable ASCII (the same filter the
    /// Latin-1 printable-strings pass applies); anything else is skipped and the scan continues.</summary>
    public static List<RdfRecord> ReadTagged(byte[] data, byte tag = 0x0e)
    {
        var records = new List<RdfRecord>();
        var i = 0;
        while (i < data.Length - 2)
        {
            if (data[i] == tag)
            {
                var len = data[i + 1];
                if (len >= 2 && i + 2 + len <= data.Length && IsPrintable(data, i + 2, len))
                {
                    records.Add(new RdfRecord(i, DecodeUtf8Ignore(data, i + 2, len)));
                    i += 2 + len;
                    continue;
                }
            }

            i++;
        }

        return records;
    }

    public static List<RdfRecord> ReadMarked(byte[] data, byte marker) => ReadTagged(data, marker);

    private static bool IsPrintable(byte[] data, int offset, int length)
    {
        for (var i = 0; i < length; i++)
        {
            var b = data[offset + i];
            if (b < 0x20 || b > 0x7e)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Latin-1 decode helper shared with HmiParser (kept local to avoid an internal dependency).</summary>
    private static string DecodeUtf8Ignore(byte[] data, int offset, int length)
    {
        var sb = new StringBuilder(length);
        var span = new ReadOnlySpan<byte>(data, offset, length);
        while (span.Length > 0)
        {
            var status = Rune.DecodeFromUtf8(span, out var rune, out var consumed);
            if (status == OperationStatus.Done)
            {
                sb.Append(rune.ToString());
            }
            else if (status == OperationStatus.NeedMoreData)
            {
                break;
            }

            if (consumed <= 0)
            {
                consumed = 1;
            }

            span = span[consumed..];
        }

        return sb.ToString();
    }
}
