using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SuperTia.Contracts;

/// <summary>
/// How a live value is read over S7comm: the Sharp7 area byte, word-length code, DB number and
/// start. The numeric values are Sharp7's wire values ( Contracts stays Siemens-free; the numbers
/// are stable Sharp7 constants duplicated here on purpose ).
/// </summary>
public enum S7Area
{
    Pe = 0x81,
    Pa = 0x82,
    Mk = 0x83,
    Db = 0x84,
    Ct = 0x1C,
    Tm = 0x1D,
}

/// <summary>Sharp7 word-length codes (subset the value reader uses).</summary>
public enum S7WordLen
{
    Bit = 0x01,
    Byte = 0x02,
    Char = 0x03,
    Word = 0x04,
    Int = 0x05,
    DWord = 0x06,
    DInt = 0x07,
    Real = 0x08,
}

/// <summary>
/// One parsed live-value address. <c>Start</c> is the ReadArea start (bit address for
/// <see cref="S7WordLen.Bit"/>: byte*8+bit; byte offset otherwise). <c>SizeBytes</c> is how many
/// bytes the value occupies for non-bit reads (1, 2, 4 or 8). <c>Type</c> is the optional explicit
/// decode type; when null the word length decides the decoding.
/// </summary>
public sealed record S7ValueAddress(
    S7Area Area,
    int DbNumber,
    int Start,
    S7WordLen WordLen,
    int SizeBytes,
    string? Type)
{
    /// <summary>True when the address reads a single bit.</summary>
    public bool IsBit => WordLen == S7WordLen.Bit;
}

/// <summary>
/// Pure, TIA-free parsing of Siemens absolute live-value addresses for read-only S7 reads.
///
/// <para>Accepted spellings (casing and surrounding whitespace normalized):</para>
/// <list type="bullet">
/// <item><c>%M10.0</c> bit, <c>%MB10</c> byte, <c>%MW10</c> word, <c>%MD4</c> double word (Merker area)</item>
/// <item><c>%I4.0</c>/<c>%IB4</c>/<c>%IW64</c>/<c>%ID64</c> and the same for <c>%Q</c> (process image)</item>
/// <item><c>DB5.DBD0</c> / <c>%DB5.DBD0</c> and the DBB/DBX/DBW forms (<c>%DB5.DBX0.1</c> is a bit)</item>
/// </list>
///
/// <para>Anything else — symbolic names, optimized-DB spellings, bare numbers — is rejected with
/// null. Never throws. <c>type</c> (optional) names the decode type explicitly; the word length
/// decides decoding when it is absent.</para>
/// </summary>
public static class S7ValueAddressParser
{
    private const string MkBitPattern = @"^%M(?<byte>\d+)\.(?<bit>[0-7])$";
    private const string MkBytePattern = @"^%MB(?<byte>\d+)$";
    private const string MkWordPattern = @"^%MW(?<byte>\d+)$";
    private const string MkDWordPattern = @"^%MD(?<byte>\d+)$";
    private const string IoBitPattern = @"^%(?<area>[IQ])(?<byte>\d+)\.(?<bit>[0-7])$";
    private const string IoBytePattern = @"^%(?<area>[IQ])B(?<byte>\d+)$";
    private const string IoWordPattern = @"^%(?<area>[IQ])W(?<byte>\d+)$";
    private const string IoDWordPattern = @"^%(?<area>[IQ])D(?<byte>\d+)$";
    private const string DbBitPattern = @"^%?DB(?<db>\d+)\.DBX(?<byte>\d+)\.(?<bit>[0-7])$";
    private const string DbBytePattern = @"^%?DB(?<db>\d+)\.DBB(?<byte>\d+)$";
    private const string DbWordPattern = @"^%?DB(?<db>\d+)\.DBW(?<byte>\d+)$";
    private const string DbDWordPattern = @"^%?DB(?<db>\d+)\.DBD(?<byte>\d+)$";

    private static readonly Regex MkBitRegex = new(MkBitPattern, RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex MkByteRegex = new(MkBytePattern, RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex MkWordRegex = new(MkWordPattern, RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex MkDWordRegex = new(MkDWordPattern, RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex IoBitRegex = new(IoBitPattern, RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex IoByteRegex = new(IoBytePattern, RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex IoWordRegex = new(IoWordPattern, RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex IoDWordRegex = new(IoDWordPattern, RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex DbBitRegex = new(DbBitPattern, RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex DbByteRegex = new(DbBytePattern, RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex DbWordRegex = new(DbWordPattern, RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex DbDWordRegex = new(DbDWordPattern, RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>Parse an address; null when the spelling is not a supported absolute address.</summary>
    public static S7ValueAddress? Parse(string? address, string? type = null)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        var text = address.Trim();
        var explicitType = string.IsNullOrWhiteSpace(type) ? null : type.Trim();

        Match mkBit = MkBitRegex.Match(text);
        if (mkBit.Success)
        {
            return new S7ValueAddress(S7Area.Mk, 0, Byte(mkBit) * 8 + Bit(mkBit), S7WordLen.Bit, 1, explicitType ?? "Bool");
        }

        Match mkByte = MkByteRegex.Match(text);
        if (mkByte.Success)
        {
            return new S7ValueAddress(S7Area.Mk, 0, Byte(mkByte), S7WordLen.Byte, 1, explicitType);
        }

        Match mkWord = MkWordRegex.Match(text);
        if (mkWord.Success)
        {
            return new S7ValueAddress(S7Area.Mk, 0, Byte(mkWord), S7WordLen.Word, 2, explicitType ?? "Int");
        }

        Match mkDWord = MkDWordRegex.Match(text);
        if (mkDWord.Success)
        {
            return new S7ValueAddress(S7Area.Mk, 0, Byte(mkDWord), S7WordLen.DWord, 4, explicitType ?? "DInt");
        }

        Match ioBit = IoBitRegex.Match(text);
        if (ioBit.Success)
        {
            var area = ioBit.Groups["area"].Value == "I" ? S7Area.Pe : S7Area.Pa;
            return new S7ValueAddress(area, 0, Byte(ioBit) * 8 + Bit(ioBit), S7WordLen.Bit, 1, explicitType ?? "Bool");
        }

        Match ioByte = IoByteRegex.Match(text);
        if (ioByte.Success)
        {
            return Io(ioByte, S7WordLen.Byte, 1, explicitType);
        }

        Match ioWord = IoWordRegex.Match(text);
        if (ioWord.Success)
        {
            return Io(ioWord, S7WordLen.Word, 2, explicitType ?? "Int");
        }

        Match ioDWord = IoDWordRegex.Match(text);
        if (ioDWord.Success)
        {
            return Io(ioDWord, S7WordLen.DWord, 4, explicitType ?? "DInt");
        }

        Match dbBit = DbBitRegex.Match(text);
        if (dbBit.Success)
        {
            return new S7ValueAddress(S7Area.Db, Db(dbBit), Byte(dbBit) * 8 + Bit(dbBit), S7WordLen.Bit, 1, explicitType ?? "Bool");
        }

        Match dbByte = DbByteRegex.Match(text);
        if (dbByte.Success)
        {
            return Db(dbByte, S7WordLen.Byte, 1, explicitType);
        }

        Match dbWord = DbWordRegex.Match(text);
        if (dbWord.Success)
        {
            return Db(dbWord, S7WordLen.Word, 2, explicitType ?? "Int");
        }

        Match dbDWord = DbDWordRegex.Match(text);
        if (dbDWord.Success)
        {
            return Db(dbDWord, S7WordLen.DWord, 4, explicitType ?? "DInt");
        }

        return null;
    }

    /// <summary>Bytes to read for an address when the explicit type does not change the width.
    /// String reads need the 2-byte max/actual header plus content; the reader asks for 256 bytes.</summary>
    public static int ReadBytes(S7ValueAddress address)
    {
        if (address.Type is string t && IsStringType(t))
        {
            return 256;
        }

        return address.SizeBytes;
    }

    /// <summary>True when the explicit decode type names an S7 string (2-byte max/actual header).</summary>
    public static bool IsStringType(string type) =>
        type.Trim().Equals("String", StringComparison.OrdinalIgnoreCase);

    private static S7ValueAddress Io(Match m, S7WordLen wordLen, int size, string? type)
    {
        var area = m.Groups["area"].Value == "I" ? S7Area.Pe : S7Area.Pa;
        return new S7ValueAddress(area, 0, Byte(m), wordLen, size, type);
    }

    private static S7ValueAddress Db(Match m, S7WordLen wordLen, int size, string? type)
    {
        return new S7ValueAddress(S7Area.Db, Db(m), Byte(m), wordLen, size, type);
    }

    private static int Byte(Match m) => int.Parse(m.Groups["byte"].Value, CultureInfo.InvariantCulture);

    private static int Bit(Match m) => int.Parse(m.Groups["bit"].Value, CultureInfo.InvariantCulture);

    private static int Db(Match m) => int.Parse(m.Groups["db"].Value, CultureInfo.InvariantCulture);
}
