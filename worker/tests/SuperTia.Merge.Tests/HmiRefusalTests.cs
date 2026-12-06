using SuperTia.Merge.Hmi;

namespace SuperTia.Merge.Tests;

/// <summary>What the window says when it refuses to copy because panels are not as they were read.</summary>
public class HmiRefusalTests
{
    private const string ReadAgain = "Read the HMIs again and make a new plan. Nothing was written.";

    [Fact]
    public void One_panel_says_what_changed_on_it()
    {
        var message = HmiRefusal.Stale(new[] { ("PLF-02A-HMI_MTP700", "the tag CYCLE is not as it was read: AcquisitionCycle is 'T3s' instead of 'T100ms'") });

        Assert.Equal("PLF-02A-HMI_MTP700 changed since the reading: the tag CYCLE is not as it was read: AcquisitionCycle is 'T3s' instead of 'T100ms'. "
            + ReadAgain, message);
    }

    [Fact]
    public void What_changed_is_said_for_two_panels_and_the_rest_is_counted()
    {
        var message = HmiRefusal.Stale(new[]
        {
            ("PLF-01B-HMI_MTP700", "its connections are not those of the reading: HMI_01B (PLF-01B-PLC)"),
            ("PLF-02A-HMI_MTP700", "the tag TEST is on the panel now"),
            ("PLF-02B-HMI_MTP700", "the tag T is not on the panel any more"),
            ("PLF-03A-HMI_MTP700", "other"),
            ("PLF-03B-HMI_MTP700", "other")
        });

        Assert.Equal("PLF-01B-HMI_MTP700 changed since the reading: its connections are not those of the reading: HMI_01B (PLF-01B-PLC)."
            + "  PLF-02A-HMI_MTP700 changed since the reading: the tag TEST is on the panel now.  And 3 panels more. " + ReadAgain, message);
    }

    [Fact]
    public void Three_panels_count_one_more()
    {
        var message = HmiRefusal.Stale(new[] { ("A", "x"), ("B", "y"), ("C", "z") });

        Assert.EndsWith("And 1 panel more. " + ReadAgain, message);
    }

    [Fact]
    public void Nothing_changed_gives_no_message()
    {
        Assert.Equal("", HmiRefusal.Stale(Array.Empty<(string Hmi, string What)>()));
    }

    // ---- what TIA Portal says when it refuses -------------------------------------------------------------------

    [Fact]
    public void Of_what_TIA_Portal_says_the_last_line_is_the_reason()
    {
        // TIA Portal says what it was doing, and then why it went wrong. The window shows only why.
        var said = "Error when calling method 'set_PlcTag' of type 'Siemens.Engineering.HmiUnified.HmiTags.HmiTag'.\n\n"
            + "The controller tag T_HEARTBEAT_LOGGING_CHR_UIT was not found.";

        Assert.Equal("The controller tag T_HEARTBEAT_LOGGING_CHR_UIT was not found.", HmiRefusal.LastLine(said));
    }

    [Fact]
    public void One_line_stays_as_it_is_with_a_capital()
    {
        Assert.Equal("Set is not allowed for disabled fields.", HmiRefusal.LastLine("set is not allowed for disabled fields."));
        Assert.Equal("", HmiRefusal.LastLine(" \r\n "));
    }
}
