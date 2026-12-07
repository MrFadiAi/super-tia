using System.Linq;
using SuperTia.Contracts;
using Xunit;

namespace SuperTia.Tests;

/// <summary>Pure tests for the warn-only UPPERCASE naming-convention scanner (Contracts).</summary>
public class NamingConventionTests
{
    private const string Xml = """
        <Document>
          <AttributeList><Name>FB_LIFT_RAMP</Name></AttributeList>
          <ObjectList>
            <SW.Blocks.InterfaceSection>
              <AttributeList><Section Name="Input" /></AttributeList>
              <Member Name="Setpoint" />
              <Member Name="vrijgave" />
            </SW.Blocks.InterfaceSection>
          </ObjectList>
          <MultilingualText CompositionName="Comment">
            <ObjectList>
              <MultilingualTextItem>
                <AttributeList><Text>gewenste uitsturing</Text></AttributeList>
              </MultilingualTextItem>
            </ObjectList>
          </MultilingualText>
          <LineComment><Text>      l     0</Text></LineComment>
        </Document>
        """;

    [Fact]
    public static void Lowercase_Members_And_Comments_Are_Flagged()
    {
        var findings = NamingConvention.Findings(Xml);
        Assert.Contains("vrijgave", findings);
        Assert.Contains("gewenste uitsturing", findings);
        Assert.Contains("      l     0", findings);
        Assert.DoesNotContain("FB_LIFT_RAMP", findings);
    }

    [Fact]
    public static void CompositionName_Attribute_Tails_Are_Not_Flagged()
    {
        // "CompositionName" ends with Name=" — the lookbehind must exclude it.
        var findings = NamingConvention.Findings(Xml);
        Assert.DoesNotContain("Comment", findings);
    }

    [Fact]
    public static void Numbers_Underscores_And_Uppercase_Pass()
    {
        const string xml = "<Member Name=\"SETPOINT_1\" /><Name>FB_2</Name><Text>27648 SCALE</Text>";
        Assert.Empty(NamingConvention.Findings(xml));
    }

    [Fact]
    public static void Distinct_Values_Report_Once()
    {
        const string xml = "<Member Name=\"setpoint\" /><Member Name=\"setpoint\" /><Text>setpoint</Text>";
        Assert.Single(NamingConvention.Findings(xml));
    }

    [Fact]
    public static void Scan_Caps_Examples_And_States_The_Total()
    {
        var xml = "<Member Name=\"a\" /><Member Name=\"b\" /><Member Name=\"c\" /><Member Name=\"d\" />" +
                  "<Member Name=\"e\" /><Member Name=\"f\" /><Member Name=\"g\" />";
        var warnings = NamingConvention.Scan(xml);
        Assert.Single(warnings);
        Assert.Contains("7 identifiers/comments are not UPPERCASE", warnings[0]);
        Assert.Contains("(and 2 more)", warnings[0]);
        Assert.DoesNotContain("\"g\"", warnings[0]);
    }

    [Fact]
    public static void Scan_Empty_When_Convention_Holds()
    {
        Assert.Empty(NamingConvention.Scan("<Member Name=\"SETPOINT\" /><Text>COMMENT</Text>"));
        Assert.Empty(NamingConvention.Scan(""));
    }
}
