using System;
using System.Collections.Generic;
using System.Globalization;
using Sharp7;
using SuperTia.Contracts;

namespace SuperTia.Openness.Openness;

/// <summary>
/// A deliberately read-only surface over Sharp7's S7Client for live value reads. The private
/// S7Client is reachable ONLY through the members below; every Sharp7 write/delete/download/
/// datetime/start-stop member is structurally unreachable (the surface test asserts this).
/// Session passwords are read-enabling only (S7 protection levels 2+ keep external reads out;
/// the password lets reads through, it never opens writes - write telegrams stay impossible).
/// </summary>
public sealed class S7ReadonlyClient
{
    private const int ConnectTimeoutMs = 3000;
    private const int IoTimeoutMs = 5000;

    /// <summary>Sharp7 error ints mapped to honest, user-facing texts.</summary>
    private static readonly Dictionary<int, string> ErrorMap = new()
    {
        [unchecked((int)0x01D00000)] = "The CPU refused: PUT/GET access is not permitted for this connection (protection). Enable 'Permit access with PUT/GET' for reads or supply the session password.",
        [unchecked((int)0x02300000)] = "The CPU refused the read (function refused).",
        [unchecked((int)0x00C00000)] = "The address is not available on this CPU (item not available).",
        [unchecked((int)0x00000003)] = "TCP connect to the CPU failed - wrong IP or the CPU is offline.",
        [unchecked((int)0x00002751)] = "Host unreachable - no route to the CPU (check the IP/subnet).",
    };

    private readonly S7Client _client = new();

    public S7ReadonlyClient()
    {
        ApplyTimeouts(_client);
    }

    private static void ApplyTimeouts(S7Client client)
    {
        var connect = ConnectTimeoutMs;
        var io = IoTimeoutMs;
        client.SetParam(Sharp7.S7Consts.p_i32_RecvTimeout, ref io);
        client.SetParam(Sharp7.S7Consts.p_i32_SendTimeout, ref io);
        client.SetParam(Sharp7.S7Consts.p_i32_PingTimeout, ref connect); // PingTimeout = the connect timeout in Sharp7
        // 3 s connect / 5 s IO patience - a busy CPU during a download window needs more than the library default.
    }

    /// <summary>Connect; returns the honest error text or null on success.</summary>
    public string? ConnectTo(string ip, int rack, int slot)
    {
        var rc = _client.ConnectTo(ip, rack, slot);
        if (rc != 0)
        {
            return MapError(rc);
        }

        return null;
    }

    public bool Connected => _client.Connected;

    public void Disconnect() => _client.Disconnect();

    /// <summary>The last error's honest text.</summary>
    public string LastErrorText => MapError(_client.LastError());

    /// <summary>Read raw bytes; null error text on success. Caller sizes the buffer per the address.</summary>
    public string? ReadArea(int area, int dbNumber, int start, int amount, int wordLen, byte[] buffer)
    {
        var rc = _client.ReadArea(area, dbNumber, start, amount, wordLen, buffer);
        if (rc != 0)
        {
            return MapError(rc);
        }

        return null;
    }

    /// <summary>True when the raw read returned the CPU's refuse-with-password code.</summary>
    public bool NeedsPassword => _client.LastError() == unchecked((int)0x01D00000);

    /// <summary>Read-enable the session (S7 protection levels 2+). Read-enabling only.</summary>
    public string? SetSessionPassword(string password)
    {
        var rc = _client.SetSessionPassword(password);
        if (rc != 0)
        {
            return MapError(rc);
        }

        return null;
    }

    public void ClearSessionPassword() => _client.ClearSessionPassword();

    /// <summary>CPU status: 0x08 run / 0x04 stop / 0x00 unknown (Sharp7 constants).</summary>
    public string? PlcGetStatus(ref int status) => MapOr(_client.PlcGetStatus(ref status));

    public string? GetProtection(ref S7Client.S7Protection protection) => MapOr(_client.GetProtection(ref protection));

    public string? GetCpuInfo(ref S7Client.S7CpuInfo info) => MapOr(_client.GetCpuInfo(ref info));

    public string? GetOrderCode(ref S7Client.S7OrderCode info) => MapOr(_client.GetOrderCode(ref info));

    /// <summary>The full SZL 0x0232 security record via the public ReadSZL, decoded honestly
    /// ("unknown" fields on short or refused records). Read-only; never a write surface.</summary>
    public string? ReadProtectionSecurity(out ProtectionSecurityInfo record)
    {
        record = new ProtectionSecurityInfo();
        var szl = new S7Client.S7SZL();
        int size = 256;
        szl.Data = new byte[size];
        var rc = _client.ReadSZL(0x0232, 0x0004, ref szl, ref size);
        if (rc != 0)
        {
            return MapError(rc);
        }

        record = ProtectionReportDecoder.FromSzl(szl.Data, size);
        return null;
    }

    private static string? MapOr(int rc) => rc == 0 ? null : MapError(rc);

    /// <summary>Map a Sharp7 error int to an honest text (ErrorText fallback when unmapped).</summary>
    public static string MapError(int rc)
    {
        if (ErrorMap.TryGetValue(rc, out var text))
        {
            return text;
        }

        return $"S7 read failed (0x{rc:X8}): {new S7Client().ErrorText(rc)}";
    }

    /// <summary>
    /// Decode raw bytes per the address/type into a display string. Never fabricates: a short
    /// buffer yields the honest not-enough-data error. Strings decode the 2-byte max/actual
    /// header; LReal reads 8 bytes via the byte word length.
    /// </summary>
    public static string? DecodeValue(byte[] buffer, S7ValueAddress address, out string value)
    {
        value = "";
        var type = address.Type;
        if (address.IsBit)
        {
            if (buffer.Length < 1)
            {
                return "the CPU returned fewer bytes than the address needs";
            }

            value = S7.GetBitAt(buffer, 0, address.Start % 8) ? "true" : "false";
            return null;
        }

        var wordLen = address.WordLen switch
        {
            S7WordLen.Byte => S7Consts.S7WLByte,
            S7WordLen.Char => S7Consts.S7WLChar,
            S7WordLen.Word => S7Consts.S7WLWord,
            S7WordLen.Int => S7Consts.S7WLInt,
            S7WordLen.DWord => S7Consts.S7WLDWord,
            S7WordLen.DInt => S7Consts.S7WLDInt,
            S7WordLen.Real => S7Consts.S7WLReal,
            _ => S7Consts.S7WLByte,
        };

        var size = address.Type switch
        {
            "LReal" => 8,
            "String" => -1,
            _ => S7.DataSizeByte(wordLen),
        };

        if (size == -1)
        {
            if (buffer.Length < 2)
            {
                return "the CPU returned fewer bytes than the address needs";
            }

            var max = buffer[0];
            var actual = buffer[1];
            if (actual > max || buffer.Length < 2 + actual)
            {
                return "the CPU returned a malformed string header";
            }

            value = S7.GetStringAt(buffer, 0);
            return null;
        }

        if (buffer.Length < size)
        {
            return "the CPU returned fewer bytes than the address needs";
        }

        var decodeType = type ?? wordLen.ToString();
        switch (decodeType)
        {
            case "Bool":
                value = S7.GetBitAt(buffer, 0, 0) ? "true" : "false";
                break;
            case "SInt":
            case "Byte":
                value = S7.GetByteAt(buffer, 0).ToString(CultureInfo.InvariantCulture);
                break;
            case "USInt":
            case "Word":
            case "UInt":
                value = S7.GetWordAt(buffer, 0).ToString(CultureInfo.InvariantCulture);
                break;
            case "Int":
                value = S7.GetIntAt(buffer, 0).ToString(CultureInfo.InvariantCulture);
                break;
            case "DInt":
                value = S7.GetDIntAt(buffer, 0).ToString(CultureInfo.InvariantCulture);
                break;
            case "UDInt":
            case "DWord":
                value = S7.GetDWordAt(buffer, 0).ToString(CultureInfo.InvariantCulture);
                break;
            case "Real":
                value = S7.GetRealAt(buffer, 0).ToString("R", CultureInfo.InvariantCulture);
                break;
            case "LReal":
                value = S7.GetLRealAt(buffer, 0).ToString("R", CultureInfo.InvariantCulture);
                break;
            case "Char":
                value = S7.GetCharsAt(buffer, 0, 1);
                break;
            case "S5Time":
                value = S7.GetS7TimespanAt(buffer, 0).ToString();
                break;
            case "DTL":
                value = S7.GetDTLAt(buffer, 0).ToString("O", CultureInfo.InvariantCulture);
                break;
            default:
                value = DecodeByWordLen(buffer, address.WordLen);
                break;
        }

        return null;
    }

    private static string DecodeByWordLen(byte[] buffer, S7WordLen wordLen)
    {
        return wordLen switch
        {
            S7WordLen.Bit => S7.GetBitAt(buffer, 0, 0) ? "true" : "false",
            S7WordLen.Byte => S7.GetByteAt(buffer, 0).ToString(CultureInfo.InvariantCulture),
            S7WordLen.Word => S7.GetWordAt(buffer, 0).ToString(CultureInfo.InvariantCulture),
            S7WordLen.Int => S7.GetIntAt(buffer, 0).ToString(CultureInfo.InvariantCulture),
            S7WordLen.DWord => S7.GetDWordAt(buffer, 0).ToString(CultureInfo.InvariantCulture),
            S7WordLen.DInt => S7.GetDIntAt(buffer, 0).ToString(CultureInfo.InvariantCulture),
            S7WordLen.Real => S7.GetRealAt(buffer, 0).ToString("R", CultureInfo.InvariantCulture),
            _ => BitConverter.ToString(buffer, 0, Math.Min(buffer.Length, 4)).Replace("-", ""),
        };
    }
}
