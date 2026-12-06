using SuperTia.Merge.Window;

namespace SuperTia.Merge.Tests;

/// <summary>
/// The allow list of TIA Portal (the "Yes to all" of its Openness question) names three things of a program: its path,
/// its modification date and the hash of its content. A file with the same content but another modification date is
/// asked about again (seen on 1 December 2026, after the program files were replaced by identical ones).
/// </summary>
public class PortalTrustTests
{
    private static readonly DateTime Written = new DateTime(2026, 12, 1, 7, 11, 32, DateTimeKind.Utc).AddMilliseconds(147).AddTicks(4301);

    [Fact]
    public void The_date_of_the_allow_list_is_the_write_time_of_the_file_in_UTC()
    {
        Assert.True(PortalTrust.SameWriteTime("2026/12/01 07:11:32.147", Written));
    }

    [Fact]
    public void The_same_content_with_another_write_time_is_not_the_approved_file()
    {
        Assert.False(PortalTrust.SameWriteTime("2026/11/26 09:53:37.012", Written));
    }

    [Fact]
    public void A_millisecond_makes_the_difference()
    {
        Assert.False(PortalTrust.SameWriteTime("2026/12/01 07:11:33.147", Written));
    }

    [Fact]
    public void A_date_that_cannot_be_read_is_not_the_approved_file()
    {
        Assert.False(PortalTrust.SameWriteTime(null, Written));
        Assert.False(PortalTrust.SameWriteTime("", Written));
        Assert.False(PortalTrust.SameWriteTime("01/12/2026 07:11:32", Written));
    }
}
