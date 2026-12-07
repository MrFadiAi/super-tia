namespace SuperTia.Contracts;

/// <summary>The decoded SZL 0x0232 security record. Every field is "unknown" when the CPU
/// returned a short or refused record - the decoder never guesses.</summary>
public class ProtectionSecurityInfo
{
    public string Level { get; set; } = "unknown";
    public string SchPar { get; set; } = "unknown";
    public string SchRel { get; set; } = "unknown";
    public string BartSch { get; set; } = "unknown";
    public string AnlSch { get; set; } = "unknown";
}

/// <summary>The bounded per-PLC protection report. Counts are -1 when no project session
/// backed the read (explicit-IP targeting) - the answer says so honestly.</summary>
public class ProtectionReportInfo
{
    public string Cpu { get; set; } = "";
    public string Ip { get; set; } = "";
    public int Rack { get; set; }
    public int Slot { get; set; }
    public string Status { get; set; } = "unknown";
    public string OrderCode { get; set; } = "";
    public ProtectionSecurityInfo Security { get; set; } = new();
    public string PutGet { get; set; } = "unknown";
    public int KnowHowProtectedBlocks { get; set; } = -1;
    public int TotalBlocks { get; set; } = -1;
    public int ExternallyWritableTags { get; set; } = -1;
    public int TotalTags { get; set; } = -1;
    public string Note { get; set; } = "";
}

/// <summary>Pure decoders and verdicts for the protection report (tested without a CPU).</summary>
public static class ProtectionReportDecoder
{
    /// <summary>Decode the SZL 0x0232 index-4 record exactly the way Sharp7's GetProtection does
    /// (words at offsets 2/4/6/8/10), but honestly: a short or refused record yields "unknown"
    /// fields instead of garbage.</summary>
    public static ProtectionSecurityInfo FromSzl(byte[] data, int size)
    {
        var result = new ProtectionSecurityInfo();
        if (data is null || size < 4)
        {
            return result;
        }

        result.Level = WordAt(data, size, 2);
        result.SchPar = WordAt(data, size, 4);
        result.SchRel = WordAt(data, size, 6);
        result.BartSch = WordAt(data, size, 8);
        result.AnlSch = WordAt(data, size, 10);
        return result;
    }

    private static string WordAt(byte[] data, int size, int offset)
    {
        if (size < offset + 2)
        {
            return "unknown";
        }

        return ((data[offset] << 8) | data[offset + 1]).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The behavioral PUT/GET verdict from the one-word probe read (%MW0): success
    /// means the CPU allows external reads, the PUT/GET-refused error means protection keeps
    /// them out, anything else is reported as unavailable with its reason.</summary>
    public static string PutGetVerdict(string? probeError)
    {
        if (probeError is null)
        {
            return "external reads permitted (probe read succeeded)";
        }

        if (probeError.IndexOf("PUT/GET", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return "refused: PUT/GET access is not permitted for external clients";
        }

        return $"external reads unavailable: {probeError}";
    }

    /// <summary>The external-writable tag share: %Q, %M and DB-absolute tags are writable by a
    /// PUT/GET-enabled peer; %I tags are read-only externally. Returns (writable, total).</summary>
    public static (int Writable, int Total) WritableTagShare(IEnumerable<string> logicalAddresses)
    {
        var total = 0;
        var writable = 0;
        foreach (var address in logicalAddresses)
        {
            total++;
            if (IsExternallyWritable(address))
            {
                writable++;
            }
        }

        return (writable, total);
    }

    /// <summary>True when the address area can be written by a PUT/GET-enabled communication
    /// peer: outputs (%Q), merkers (%M) and DB-absolute addresses. Inputs (%I) are read-only.</summary>
    public static bool IsExternallyWritable(string? logicalAddress)
    {
        if (string.IsNullOrWhiteSpace(logicalAddress))
        {
            return false;
        }

        var trimmed = logicalAddress.TrimStart('%');
        if (trimmed.StartsWith("I", StringComparison.Ordinal))
        {
            return false;
        }

        return trimmed.StartsWith("Q", StringComparison.Ordinal)
            || trimmed.StartsWith("M", StringComparison.Ordinal)
            || trimmed.StartsWith("DB", StringComparison.Ordinal);
    }

    /// <summary>The project-users version gate: Umac exists from V17; V16 refuses honestly.</summary>
    public static string? ProjectUsersRefusal(int? tiaVersion)
    {
        if (tiaVersion == 16)
        {
            return "Project users and roles are not available on TIA Portal V16 (its Openness API has no Umac configurator). Read the device webserver users instead (hmi_users_read).";
        }

        return null;
    }
}
