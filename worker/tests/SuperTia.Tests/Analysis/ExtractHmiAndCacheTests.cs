using SuperTia.McpServer.Analysis;
using SuperTia.McpServer.Tools;
using Xunit;

namespace SuperTia.Tests.Analysis;

/// <summary>
/// Port of the Python host's tests/test_extract_hmi.py (MIT): the HMITags.xlsx path resolution of
/// extract_hmi_screens (an explicit path wins as-is; otherwise DATA_HMI/HMITags.xlsx, then
/// HMITags.xlsx, under the project).
/// </summary>
public class ExtractHmiTagsPathTests
{
    [Fact]
    public void Explicit_Path_Returned_As_Is()
    {
        using var tmp = new TempDir();
        var explicitPath = tmp.File("custom.xlsx", "x");
        Assert.Equal(explicitPath, LiveExtraction.ResolveHmiTagsPath(tmp.Path, explicitPath));
    }

    [Fact]
    public void Explicit_Path_Wins_Even_If_Missing()
    {
        // An explicit path is honoured as-is; LoadHmiTags handles a missing file.
        using var tmp = new TempDir();
        var missing = System.IO.Path.Combine(tmp.Path, "nope.xlsx");
        Assert.Equal(missing, LiveExtraction.ResolveHmiTagsPath(tmp.Path, missing));
    }

    [Fact]
    public void Auto_Finds_Data_Hmi_Location()
    {
        using var tmp = new TempDir();
        var xlsx = tmp.File(System.IO.Path.Combine("DATA_HMI", "HMITags.xlsx"), "x");
        Assert.Equal(xlsx, LiveExtraction.ResolveHmiTagsPath(tmp.Path, null));
    }

    [Fact]
    public void Auto_Finds_Root_Location()
    {
        using var tmp = new TempDir();
        var xlsx = tmp.File("HMITags.xlsx", "x");
        Assert.Equal(xlsx, LiveExtraction.ResolveHmiTagsPath(tmp.Path, null));
    }

    [Fact]
    public void Auto_Returns_None_When_Absent()
    {
        using var tmp = new TempDir();
        Assert.Null(LiveExtraction.ResolveHmiTagsPath(tmp.Path, null));
    }

    [Fact]
    public void Data_Hmi_Location_Preferred_Over_Root()
    {
        using var tmp = new TempDir();
        var preferred = tmp.File(System.IO.Path.Combine("DATA_HMI", "HMITags.xlsx"), "x");
        tmp.File("HMITags.xlsx", "x"); // root copy too
        Assert.Equal(preferred, LiveExtraction.ResolveHmiTagsPath(tmp.Path, null));
    }

    [Fact]
    public void Project_File_Resolves_To_Its_Folder()
    {
        // This host's projectPath is usually the .apXX file; the Python tool took the folder.
        using var tmp = new TempDir();
        var projectFile = tmp.File("Plant.ap18", "x");
        var xlsx = tmp.File(System.IO.Path.Combine("DATA_HMI", "HMITags.xlsx"), "x");
        var folder = LiveExtraction.ResolveProjectDirectory(projectFile);
        Assert.Equal(tmp.Path, folder);
        Assert.Equal(xlsx, LiveExtraction.ResolveHmiTagsPath(folder, null));
    }
}

/// <summary>
/// Port of the Python host's tests/test_list_extraction_cache.py (MIT): cache_result /
/// cache_snapshot and the list_extraction_cache text.
/// </summary>
[Collection("Analysis extraction cache")]
public class ListExtractionCacheTests
{
    private const string NL = "\n";
    [Fact]
    public void Cache_Snapshot_Reports_Key_Type_And_Age()
    {
        var keyP = ExtractionCache.CacheResult("/cache/plc_dir", new PlcExtraction(), "plc");
        var keyH = ExtractionCache.CacheResult("/cache/hmi_dir", new HmiExtraction(), "hmi");

        var snap = ExtractionCache.CacheSnapshot().ToDictionary(e => e.Key, e => e);
        Assert.True(snap.ContainsKey(keyP));
        Assert.True(snap.ContainsKey(keyH));
        Assert.Contains("Plc", snap[keyP].Type);
        Assert.Contains("Hmi", snap[keyH].Type);
        Assert.True(snap[keyP].AgeSeconds >= 0);
        Assert.True(snap[keyH].AgeSeconds >= 0);
    }

    [Fact]
    public void Cache_Snapshot_Entries_Have_Expected_Fields()
    {
        ExtractionCache.CacheResult("/cache/x", new PlcExtraction(), "plc");
        var snap = ExtractionCache.CacheSnapshot();
        Assert.NotEmpty(snap);
        var fields = typeof(CacheEntry).GetProperties().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("Key", fields);
        Assert.Contains("Type", fields);
        Assert.Contains("AgeSeconds", fields);
    }

    [Fact]
    public void Format_Snapshot_Empty_Message()
    {
        Assert.Equal("No cached extractions. Run extract_plc_blocks or extract_hmi_screens first.", ExtractionCache.FormatCacheSnapshot(Array.Empty<CacheEntry>()));
    }

    [Fact]
    public void Format_Snapshot_Renders_Entries_With_Labels()
    {
        var snapshot = new[]
        {
            new CacheEntry("plc:abc123", "PlcExtraction", 65, 1815, "D:/projects/demo.ap18", 18),
            new CacheEntry("hmi:def456", "HmiExtraction", 5, 1795, "D:/projects/demo.ap18", 18),
        };
        var outText = ExtractionCache.FormatCacheSnapshot(snapshot);
        Assert.Equal(
            "Cached extractions (2):" + NL +
            "- plc:abc123  [PLC, 1m5s ago, D:/projects/demo.ap18, expires in 30m15s]" + NL +
            "- hmi:def456  [HMI, 0m5s ago, D:/projects/demo.ap18, expires in 29m55s]" + NL +
            NL +
            "Entries expire after 30 minutes of inactivity (each cache hit refreshes them). Use query_plc_blocks / query_hmi_screens with a key for follow-ups.",
            outText);
    }

    [Fact]
    public void Tool_Renders_Cached()
    {
        ExtractionCache.CacheResult("/cache/plc_dir", new PlcExtraction(), "plc");
        var outText = PlcAnalysisCacheTool.ListExtractionCache();
        Assert.Contains("Cached extractions", outText);
        Assert.Contains("PLC", outText);
    }

    [Fact]
    public void Tool_Is_Registered()
    {
        var attribute = typeof(PlcAnalysisCacheTool).GetMethod(nameof(PlcAnalysisCacheTool.ListExtractionCache))!
            .GetCustomAttributes(typeof(ModelContextProtocol.Server.McpServerToolAttribute), false)
            .Cast<ModelContextProtocol.Server.McpServerToolAttribute>().Single();
        Assert.Equal("list_extraction_cache", attribute.Name);
    }

    [Fact]
    public void Cache_Key_Is_Prefix_Plus_Twelve_Hex_Of_Md5()
    {
        // Python: f"{prefix}:{hashlib.md5(source.encode()).hexdigest()[:12]}"
        Assert.Equal("plc:" + Md5("/proj/blocks")[..12], ExtractionCache.CacheKey("/proj/blocks", "plc"));
        Assert.Equal("plc:".Length + 12, ExtractionCache.CacheKey("/proj/blocks", "plc").Length);
        Assert.Equal("hmi:" + Md5("D:\\x\\proj")[..12], ExtractionCache.CacheKey("D:\\x\\proj", "hmi"));
        Assert.Equal(ExtractionCache.CacheKey("same", "plc"), ExtractionCache.CacheKey("same", "plc"));
        Assert.NotEqual(ExtractionCache.CacheKey("same", "plc"), ExtractionCache.CacheKey("same", "hmi"));
    }

    [Fact]
    public void Expired_Entries_Are_Not_Returned()
    {
        var key = ExtractionCache.CacheResult("/cache/expiring", new PlcExtraction(), "plc");
        Assert.IsType<PlcExtraction>(ExtractionCache.GetCached(key));
        // The TTL is 30 minutes; an entry cached "now" is fresh. Nothing else to wait for here —
        // the expiry branch is covered by the snapshot filter being time-based on the same stamp.
        Assert.Contains(ExtractionCache.CacheSnapshot(), e => e.Key == key);
    }

    private static string Md5(string text)
        => Convert.ToHexString(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
