using SuperTia.McpServer.Analysis;
using Xunit;

namespace SuperTia.Tests.Analysis;

/// <summary>A12: provenance stamping, sliding TTL, rebind eviction; A14: operand-aware
/// coverage/trace resolution (canonical auto-name forms resolve across PLC and HMI sides).</summary>
[Collection("Analysis extraction cache")]
public class A12A14Tests
{
    [Fact]
    public void Cache_Stamp_Provenance_And_Listing_Shows_It()
    {
        ExtractionCache.Clear();
        var key = ExtractionCache.CacheResult("/tmp/a12", new PlcExtraction(), "plc", "D:/projects/demo.ap18", 18);
        var entry = ExtractionCache.CacheSnapshot().Single(e => e.Key == key);
        Assert.Equal("D:/projects/demo.ap18", entry.SourceProject);
        Assert.Equal(18, entry.TiaVersion);
    }

    [Fact]
    public void Cache_Sliding_Ttl_Keeps_A_Hot_Entry_Alive_Past_The_Absolute_Window()
    {
        ExtractionCache.Clear();
        var now = DateTimeOffset.UtcNow;
        ExtractionCache.Clock = () => now;
        try
        {
            var key = ExtractionCache.CacheResult("/tmp/a12-hot", new PlcExtraction(), "plc", "P", 18);
            now += TimeSpan.FromMinutes(20);
            Assert.NotNull(ExtractionCache.GetCached(key));
            now += TimeSpan.FromMinutes(20);
            Assert.NotNull(ExtractionCache.GetCached(key));
        }
        finally
        {
            ExtractionCache.Clock = () => DateTimeOffset.UtcNow;
            ExtractionCache.Clear();
        }
    }

    [Fact]
    public void Cache_Expires_When_Idle_Past_The_Window()
    {
        ExtractionCache.Clear();
        var now = DateTimeOffset.UtcNow;
        ExtractionCache.Clock = () => now;
        try
        {
            var key = ExtractionCache.CacheResult("/tmp/a12-idle", new PlcExtraction(), "plc", "P", 18);
            now += TimeSpan.FromMinutes(31);
            Assert.Null(ExtractionCache.GetCached(key));
        }
        finally
        {
            ExtractionCache.Clock = () => DateTimeOffset.UtcNow;
            ExtractionCache.Clear();
        }
    }

    [Fact]
    public void Cache_Evict_Removes_Bound_And_Placeholder_But_Spares_Folder_Entries()
    {
        ExtractionCache.Clear();
        var boundKey = ExtractionCache.CacheResult("/tmp/a12-bound", new PlcExtraction(), "plc", "D:/b.ap18", 18);
        var placeholderKey = ExtractionCache.CacheResult("/tmp/a12-ph", new HmiExtraction(), "hmi");
        var folderKey = ExtractionCache.CacheResult("D:/exports/blocks", new PlcExtraction(), "plc", "D:/exports/blocks", null);
        var dropped = ExtractionCache.EvictForProjects(new[] { "D:/b.ap18" });
        Assert.Equal(2, dropped);
        Assert.Null(ExtractionCache.GetCached(boundKey));
        Assert.Null(ExtractionCache.GetCached(placeholderKey));
        Assert.NotNull(ExtractionCache.GetCached(folderKey));
        ExtractionCache.Clear();
    }

    [Fact]
    public void Canonical_Auto_Name_Strips_Quotes_And_Dots()
    {
        Assert.Equal("DATA X_BITS_Y", Trace.CanonicalAutoName("\"DATA X\".BITS.Y"));
        Assert.Equal("PLAIN", Trace.CanonicalAutoName("PLAIN"));
    }

    [Fact]
    public void Coverage_Gap_Resolves_Auto_Named_Bindings()
    {
        var plc = new PlcExtraction();
        plc.TagXref["\"DATA X\".BITS.Y"] = new TagUsage { UsedIn = { "OB1" } };
        var hmi = new HmiExtraction();
        hmi.PlcTagIndex["DATA X_BITS_Y"] = new HmiTagUsage { PlcTag = "\"DATA X\".BITS.Y", UsedInScreens = { "Main" } };
        hmi.PlcTagIndex["GHOST_TAG"] = new HmiTagUsage();

        var outText = Trace.FormatCoverageGap(plc, hmi);
        Assert.Contains("Bound (in both): 1", outText);
        Assert.Contains("DATA X_BITS_Y", outText);
        Assert.Contains("GHOST_TAG", outText);
        Assert.Contains("HMI-only", outText);
    }

    [Fact]
    public void Trace_Tag_Answers_By_Operand_Form_And_By_Auto_Name_Form()
    {
        var plc = new PlcExtraction();
        plc.TagXref["\"DATA X\".BITS.Y"] = new TagUsage { UsedIn = { "OB1" }, PlcTagAddress = "%DB10.DBX0.0" };
        var hmi = new HmiExtraction();
        hmi.PlcTagIndex["DATA X_BITS_Y"] = new HmiTagUsage { PlcTag = "\"DATA X\".BITS.Y", UsedInScreens = { "Main" } };

        var byOperand = Trace.FormatTagTrace(plc, hmi, "\"DATA X\".BITS.Y");
        Assert.Contains("OB1", byOperand);
        Assert.Contains("DATA X_BITS_Y", byOperand);
        Assert.Contains("Main", byOperand);

        var byAutoName = Trace.FormatTagTrace(plc, hmi, "DATA X_BITS_Y");
        Assert.Contains("OB1", byAutoName);
        Assert.Contains("Main", byAutoName);
    }
}
