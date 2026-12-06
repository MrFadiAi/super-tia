using SuperTia.McpServer.Analysis;

namespace SuperTia.Tests.Analysis;

/// <summary>The fabricated extractions of the Python test suites (tests/test_query_plc.py,
/// test_query_hmi.py, test_trace_tag.py, test_coverage_gap.py), in the real parser shapes.</summary>
public static class AnalysisSamples
{
    public static PlcExtraction PlcSample() => new()
    {
        SourcePath = "/proj/blocks",
        Summary = new PlcSummary
        {
            TotalBlocks = 2,
            FcCount = 1,
            ObCount = 1,
            StlCount = 2,
            TotalCalls = 1,
            UniqueTagRefs = 2,
            TotalTagRefs = 3,
            PlcTagsLoaded = 2,
        },
        Blocks =
        {
            new BlockResult
            {
                BlockName = "OB1",
                BlockNumber = "1",
                BlockType = "OB",
                ProgrammingLanguage = "STL",
                Interface = new BlockInterface { Inputs = { new InterfaceMember { Name = "Start", DataType = "Bool" } } },
                Networks = { new Network { Language = "STL", Code = "      CALL FC100\n" } },
                Calls = { "FC100" },
                TagReferences = { "Motor_Start" },
            },
            new BlockResult
            {
                BlockName = "FC100",
                BlockNumber = "100",
                BlockType = "FC",
                ProgrammingLanguage = "STL",
                Code = "      A #Start\n      = #Run\n",
                TagReferences = { "Motor_Start", "Motor_Run" },
            },
        },
        CallTree = { ["OB1"] = new List<string> { "FC100" } },
        CalledBy = { ["FC100"] = new List<string> { "OB1" } },
        TagXref =
        {
            // Real shape produced by plc_parser.build_tag_xref + parse_plc_directory (resolved_tags)
            ["Motor_Start"] = new TagUsage { PlcTagAddress = "%I0.0", DataType = "Bool", UsedIn = { "OB1", "FC100" } },
            ["Motor_Run"] = new TagUsage { PlcTagAddress = "%Q0.0", DataType = "Bool", UsedIn = { "FC100" } },
        },
        PlcTags =
        {
            ["Motor_Start"] = new PlcTagInfo { DataType = "Bool" },
            ["Motor_Run"] = new PlcTagInfo { DataType = "Bool" },
        },
    };

    public static PlcExtraction DeadCodeExtraction() => new()
    {
        Blocks =
        {
            new BlockResult { BlockName = "OB1", BlockType = "OB", BlockNumber = "1", ProgrammingLanguage = "STL" },
            new BlockResult { BlockName = "FC100", BlockType = "FC", BlockNumber = "100", ProgrammingLanguage = "STL" },
            new BlockResult { BlockName = "FC200", BlockType = "FC", BlockNumber = "200", ProgrammingLanguage = "STL" }, // never called -> dead
            new BlockResult { BlockName = "DB10", BlockType = "DB", BlockNumber = "10", ProgrammingLanguage = "DB" },
        },
        CalledBy = { ["FC100"] = new List<string> { "OB1" } },
        CallTree = { ["OB1"] = new List<string> { "FC100" } },
    };

    public static PlcExtraction SearchExtraction() => new()
    {
        Blocks =
        {
            new BlockResult
            {
                BlockName = "FC100",
                BlockType = "FC",
                BlockNumber = "100",
                Code = "      A #Start\n      = #Run\n      L #Speed\n",
            },
            new BlockResult
            {
                BlockName = "FC200",
                BlockType = "FC",
                BlockNumber = "200",
                Code = "      L #Setpoint\n      T #Speed\n",
            },
        },
    };

    public static PlcExtraction PathExtraction() => new()
    {
        Blocks =
        {
            new BlockResult { BlockName = "OB1", BlockType = "OB", BlockNumber = "1" },
            new BlockResult { BlockName = "FC10", BlockType = "FC", BlockNumber = "10" },
            new BlockResult { BlockName = "FC20", BlockType = "FC", BlockNumber = "20" },
            new BlockResult { BlockName = "FC30", BlockType = "FC", BlockNumber = "30" },
        },
        CalledBy = { ["FC10"] = new List<string> { "OB1" }, ["FC20"] = new List<string> { "FC10" }, ["FC30"] = new List<string> { "FC20" } },
        CallTree = { ["OB1"] = new List<string> { "FC10" }, ["FC10"] = new List<string> { "FC20" }, ["FC20"] = new List<string> { "FC30" } },
    };

    /// <summary>Python: _cyclic_extraction — a minimal extraction with the given call_tree.</summary>
    public static PlcExtraction CyclicExtraction(Dictionary<string, List<string>> callTree, string[]? blocks = null)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        names.UnionWith(callTree.Keys);
        foreach (var callees in callTree.Values)
        {
            names.UnionWith(callees);
        }

        if (blocks is not null)
        {
            names = new SortedSet<string>(blocks, StringComparer.Ordinal);
        }

        var extraction = new PlcExtraction();
        var i = 0;
        foreach (var n in names)
        {
            extraction.Blocks.Add(new BlockResult { BlockName = n, BlockType = "FC", BlockNumber = (i++).ToString() });
        }

        foreach (var pair in callTree)
        {
            extraction.CallTree[pair.Key] = pair.Value;
        }

        return extraction;
    }

    public static HmiExtraction HmiSample() => new()
    {
        SourceProject = "proj",
        Summary = new HmiSummary
        {
            TotalScreens = 2,
            TotalElements = 3,
            TotalElementsWithEvents = 1,
            TotalTagBindings = 2,
            TotalJsFunctions = 1,
            TotalUniquePlcTags = 2,
            TotalNavigationLinks = 2,
        },
        Screens =
        {
            new ScreenResult
            {
                ScreenName = "Main",
                File = "screen_1.rdf",
                ElementCount = 2,
                Elements =
                {
                    new ScreenElement
                    {
                        Name = "Button_Start",
                        Type = "button",
                        IoRole = "control_button (writes to PLC)",
                        TagBindings = { new TagBinding { Property = "process_value", HmiTag = "Start_HMI", PlcTag = "Motor_Start", PlcName = "Motor_Start", DataType = "Bool", Connection = "PLC_1" } },
                        Events =
                        {
                            new ElementEvent
                            {
                                Function = "Button_Start_OnClick",
                                EventType = "OnClick",
                                PlcTags = { "Motor_Start" },
                                NavigatesTo = { "Operate" },
                                Code = "SetTagValue(\"Motor_Start\", 1)",
                            },
                        },
                    },
                    new ScreenElement
                    {
                        Name = "IOField_Speed",
                        Type = "io_field",
                        IoRole = "output (reads from PLC)",
                        TagBindings = { new TagBinding { Property = "process_value", HmiTag = "Speed_HMI", PlcTag = "Motor_Speed", PlcName = "Motor_Speed", DataType = "Int", Connection = "PLC_1" } },
                    },
                },
                ScreenNavigations = { "Operate" },
                PlcTagsReferenced = { "Motor_Start" },
                JavascriptFunctions = { new JavaScriptFunction("Button_Start_OnClick", "export async function Button_Start_OnClick() {\n  SetTagValue(\"Motor_Start\", 1);\n}") },
            },
            new ScreenResult
            {
                ScreenName = "Operate",
                File = "screen_2.rdf",
                ElementCount = 1,
                Elements =
                {
                    new ScreenElement
                    {
                        Name = "Button_Back",
                        Type = "button",
                        IoRole = "navigation_button",
                        Events = { new ElementEvent { Function = "Button_Back_OnClick", EventType = "OnClick", NavigatesTo = { "Main" } } },
                    },
                },
                ScreenNavigations = { "Main" },
            },
        },
        NavigationMap = { ["Main"] = new List<string> { "Operate" }, ["Operate"] = new List<string> { "Main" } },
        PlcTagIndex =
        {
            ["Motor_Start"] = new HmiTagUsage { PlcTag = "\"Motor_Start\"", DataType = "Bool", Connection = "PLC_1", UsedInScreens = { "Main" } },
            ["Motor_Speed"] = new HmiTagUsage { PlcTag = "\"Motor_Speed\"", DataType = "Int", Connection = "PLC_1", UsedInScreens = { "Main" } },
        },
        HmiDevice = new Dictionary<string, string> { ["device_type"] = "TP700", ["instance_id"] = "1" },
    };

    public static PlcExtraction TracePlc() => new()
    {
        TagXref = { ["Motor_Start"] = new TagUsage { PlcTagAddress = "%I0.0", DataType = "Bool", UsedIn = { "OB1", "FC100" } } },
    };

    public static HmiExtraction TraceHmi() => new()
    {
        PlcTagIndex =
        {
            ["Motor_Start"] = new HmiTagUsage { PlcTag = "\"Motor_Start\"", DataType = "Bool", Connection = "PLC_1", UsedInScreens = { "Main", "Operate" } },
        },
    };

    public static PlcExtraction CoveragePlc(params string[] tags)
    {
        var plc = new PlcExtraction();
        foreach (var t in tags)
        {
            plc.TagXref[t] = new TagUsage { UsedIn = new List<string>() };
        }

        return plc;
    }

    public static HmiExtraction CoverageHmi(params string[] tags)
    {
        var hmi = new HmiExtraction();
        foreach (var t in tags)
        {
            hmi.PlcTagIndex[t] = new HmiTagUsage { UsedInScreens = new List<string>() };
        }

        return hmi;
    }
}

/// <summary>A temporary directory that removes itself.</summary>
public sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "supertia-analysis-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string relative, string content)
    {
        var full = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllText(full, content, new System.Text.UTF8Encoding(false));
        return full;
    }

    public string Bytes(string relative, byte[] content)
    {
        var full = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllBytes(full, content);
        return full;
    }

    public string Dir(string relative)
    {
        var full = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(full);
        return full;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, true);
            }
        }
        catch (IOException)
        {
            // best effort
        }
    }
}
