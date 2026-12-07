using SuperTia.Contracts;
using Xunit;

namespace SuperTia.Tests;

/// <summary>Pure pieces of the protection tooling: the SZL 0x0232 decode, the behavioral
/// PUT/GET verdict, the external-writable tag share, and the project-users version gate.</summary>
public class ProtectionReportTests
{
    [Fact]
    public void Szl_Decodes_All_Five_Fields()
    {
        var data = new byte[16];
        data[2] = 0x00; data[3] = 0x01; // level 1
        data[4] = 0x00; data[5] = 0x02; // sch_par 2
        data[6] = 0x00; data[7] = 0x03; // sch_rel 3
        data[8] = 0x00; data[9] = 0x04; // bart_sch 4
        data[10] = 0x00; data[11] = 0x05; // anl_sch 5

        var decoded = ProtectionReportDecoder.FromSzl(data, data.Length);

        Assert.Equal("1", decoded.Level);
        Assert.Equal("2", decoded.SchPar);
        Assert.Equal("3", decoded.SchRel);
        Assert.Equal("4", decoded.BartSch);
        Assert.Equal("5", decoded.AnlSch);
    }

    [Fact]
    public void Szl_Short_Record_Yields_Unknown_Fields()
    {
        var data = new byte[4]; // only the level fits (bytes 2..3)
        data[2] = 0x00; data[3] = 0x01;

        var decoded = ProtectionReportDecoder.FromSzl(data, data.Length);

        Assert.Equal("1", decoded.Level);
        Assert.Equal("unknown", decoded.SchPar);
        Assert.Equal("unknown", decoded.SchRel);
        Assert.Equal("unknown", decoded.BartSch);
        Assert.Equal("unknown", decoded.AnlSch);
    }

    [Fact]
    public void Szl_Null_Data_Yields_All_Unknown()
    {
        var decoded = ProtectionReportDecoder.FromSzl(null!, 0);
        Assert.All(new[] { decoded.Level, decoded.SchPar, decoded.SchRel, decoded.BartSch, decoded.AnlSch },
            field => Assert.Equal("unknown", field));
    }

    [Theory]
    [InlineData(null, "external reads permitted (probe read succeeded)")]
    [InlineData("The CPU refused: PUT/GET access is not permitted for this connection (protection). Enable 'Permit access with PUT/GET' for reads or supply the session password.",
        "refused: PUT/GET access is not permitted for external clients")]
    [InlineData("S7 read failed (0x...): something else", "external reads unavailable: S7 read failed (0x...): something else")]
    public void PutGet_Verdict_Maps_The_Probe_Outcome(string? error, string expected)
    {
        Assert.Equal(expected, ProtectionReportDecoder.PutGetVerdict(error));
    }

    [Fact]
    public void Writable_Share_Classifies_Areas()
    {
        var addresses = new[] { "%I4.0", "%Q2.0", "%M10.0", "%MW20", "DB5.DBD0", "%DB5.DBX0.1", "%I0.7", "" };
        var (writable, total) = ProtectionReportDecoder.WritableTagShare(addresses);
        Assert.Equal(8, total);
        Assert.Equal(5, writable); // %Q, %M, %MW, DB5, %DB5 - the two %I are read-only, "" is not writable
    }

    [Theory]
    [InlineData("%I4.0", false)]
    [InlineData("%Q2.0", true)]
    [InlineData("%M10.0", true)]
    [InlineData("DB5.DBD0", true)]
    [InlineData("%DB5.DBX0.1", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsExternallyWritable_Classifies_By_Area(string? address, bool expected)
    {
        Assert.Equal(expected, ProtectionReportDecoder.IsExternallyWritable(address));
    }

    [Fact]
    public void ProjectUsers_V16_Refuses_Honestly()
    {
        var refusal = ProtectionReportDecoder.ProjectUsersRefusal(16);
        Assert.NotNull(refusal);
        Assert.Contains("V16", refusal);
        Assert.Contains("Umac", refusal);
        Assert.Contains("hmi_users_read", refusal);
    }

    [Theory]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(21)]
    [InlineData(null)]
    public void ProjectUsers_V17_Plus_Allows(int? tiaVersion)
    {
        Assert.Null(ProtectionReportDecoder.ProjectUsersRefusal(tiaVersion));
    }
}
