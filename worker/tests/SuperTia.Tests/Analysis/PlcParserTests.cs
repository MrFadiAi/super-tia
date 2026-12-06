using System.Text;
using SuperTia.Contracts;
using SuperTia.McpServer.Analysis;
using Xunit;

namespace SuperTia.Tests.Analysis;

/// <summary>
/// The ported PLC parser on Openness-shaped XML built inline (the Python host had no parser tests;
/// the shapes mirror real TIA Portal exports). Pins the reconstructed code, the interface, the tag
/// and call extraction, the tag tables, the folder entry point and the live (plcName) source.
/// </summary>
public class PlcParserTests
{
    private const string StlNs = "http://www.siemens.com/automation/Openness/SW/NetworkSource/StatementList/v4";
    private const string SclNs = "http://www.siemens.com/automation/Openness/SW/NetworkSource/StructuredText/v3";
    private const string IfaceNs = "http://www.siemens.com/automation/Openness/SW/Interface/v5";

    // ------------------------------------------------------------ XML builders

    private static string Global(params string[] components) => "<Access Scope=\"GlobalVariable\"><Symbol>"
        + string.Join("", components.Select(c => "<Component Name=\"" + c + "\"><BooleanAttribute Name=\"HasQuotes\" Informative=\"true\">false</BooleanAttribute></Component>"))
        + "</Symbol></Access>";

    private static string QuotedGlobal(string component, string? member = null) => "<Access Scope=\"GlobalVariable\"><Symbol>"
        + "<Component Name=\"" + component + "\"><BooleanAttribute Name=\"HasQuotes\" Informative=\"true\">true</BooleanAttribute></Component>"
        + (member is null ? "" : "<Component Name=\"" + member + "\"/>")
        + "</Symbol></Access>";

    private static string Local(string name) => "<Access Scope=\"LocalVariable\"><Symbol><Component Name=\"" + name + "\"/></Symbol></Access>";

    private static string Const(string value) => "<Access Scope=\"LiteralConstant\"><Constant><ConstantValue>" + value + "</ConstantValue></Constant></Access>";

    private static string Stmt(string token, params string[] operands)
        => "<StlStatement><StlToken Text=\"" + token + "\"/>" + string.Join("", operands) + "</StlStatement>";

    private const string CommentStatement = "<StlStatement><StlToken Text=\"COMMENT\"/><LineComment><Text>compare</Text></LineComment></StlStatement>";

    private static string StlUnit(params string[] statements)
        => "<SW.Blocks.CompileUnit ID=\"1\"><AttributeList><NetworkSource><StatementList xmlns=\"" + StlNs + "\">"
        + string.Join("", statements) + "</StatementList></NetworkSource></AttributeList></SW.Blocks.CompileUnit>";

    private const string Interface =
        "<Interface><Sections xmlns=\"" + IfaceNs + "\">"
        + "<Section Name=\"Input\"><Member Name=\"Start\" Datatype=\"Bool\"><Comment><MultiLanguageText Lang=\"nl-NL\">Startknop</MultiLanguageText><MultiLanguageText Lang=\"en-US\">Start push button</MultiLanguageText></Comment></Member></Section>"
        + "<Section Name=\"Output\"><Member Name=\"Run\" Datatype=\"Bool\"/></Section>"
        + "<Section Name=\"Temp\"><Member Name=\"tmp\" Datatype=\"Int\"><StartValue>0</StartValue></Member></Section>"
        + "<Section Name=\"Constant\"><Member Name=\"MAX_SPEED\" Datatype=\"Int\"><StartValue>1500</StartValue></Member></Section>"
        + "</Sections></Interface>";

    private static string Multilingual(string composition, string enUs, string nlNl)
        => "<MultilingualText CompositionName=\"" + composition + "\"><ObjectList>"
        + "<MultilingualTextItem><AttributeList><Culture>en-US</Culture><Text>" + enUs + "</Text></AttributeList></MultilingualTextItem>"
        + "<MultilingualTextItem><AttributeList><Culture>nl-NL</Culture><Text>" + nlNl + "</Text></AttributeList></MultilingualTextItem>"
        + "</ObjectList></MultilingualText>";

    private static string NetworkText(string composition, string text)
        => "<MultilingualText CompositionName=\"" + composition + "\"><ObjectList><MultilingualTextItem><AttributeList><Culture>en-US</Culture><Text>" + text + "</Text></AttributeList></MultilingualTextItem></ObjectList></MultilingualText>";

    private const string MotorNetwork =
        "      A     \"Motor_Start\"\n" +
        "      A(     #Start\n" +
        "      )\n" +
        "      =     #Run\n" +
        "      //compare\n" +
        "      ==I     5";

    private const string CallNetwork =
        "      CALL     \"FB_Speed\", \"InstDB_Speed\"\n" +
        "        Speed := \"Motor_Speed\" // setpoint  [Input/Int]\n" +
        "        In := #Start  [Input/Bool]\n" +
        "      T     \"DB_Log\"";

    /// <summary>An FB in STL: two networks with title/comment, a comparison, a CALL with instance DB and parameters.</summary>
    private static string StlFb() => "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Document>\n  <Engineering version=\"V16\" />\n"
        + "<SW.Blocks.FB ID=\"0\">\n<AttributeList><Name>FB_Motor</Name><Number>10</Number><ProgrammingLanguage>STL</ProgrammingLanguage>"
        + "<HeaderAuthor>FSA</HeaderAuthor><HeaderVersion>1.2</HeaderVersion>" + Interface + "</AttributeList>"
        + "<ObjectList>" + Multilingual("Title", "Motor control", "Motor regeling") + Multilingual("Comment", "Drives one motor", "Stuurt een motor") + "</ObjectList>"
        + "<ObjectList>"
        + "<SW.Blocks.CompileUnit ID=\"1\"><AttributeList><NetworkSource><StatementList xmlns=\"" + StlNs + "\">"
        + Stmt("A", Global("Motor_Start")) + Stmt("A(", Local("Start")) + Stmt(")") + Stmt("=", Local("Run")) + CommentStatement
        + Stmt("EQ_I", Const("5")) + Stmt("EMPTY_LINE")
        + "</StatementList></NetworkSource></AttributeList>"
        + "<ObjectList>" + NetworkText("Title", "Start/stop") + NetworkText("Comment", "Start / stop") + "</ObjectList></SW.Blocks.CompileUnit>"
        + "<SW.Blocks.CompileUnit ID=\"2\"><AttributeList><NetworkSource><StatementList xmlns=\"" + StlNs + "\">"
        + Stmt("CALL", "<Access Scope=\"Call\"><CallInfo Name=\"FB_Speed\" BlockType=\"FB\">"
            + "<Instance Scope=\"GlobalVariable\"><Component Name=\"InstDB_Speed\"/></Instance>"
            + "<Parameter Name=\"Speed\" Section=\"Input\" Type=\"Int\">" + Global("Motor_Speed") + "<LineComment><Text>setpoint</Text></LineComment></Parameter>"
            + "<Parameter Name=\"In\" Section=\"Input\" Type=\"Bool\">" + Local("Start") + "</Parameter>"
            + "</CallInfo></Access>")
        + Stmt("T", QuotedGlobal("DB_Log"))
        + "</StatementList></NetworkSource></AttributeList>"
        + "<ObjectList>" + NetworkText("Title", "Call") + "</ObjectList></SW.Blocks.CompileUnit>"
        + "</ObjectList></SW.Blocks.FB></Document>";

    /// <summary>An FC in SCL: an IF with a global tag member, and a call (the Python SCL call
    /// reconstruction is crude — the live source therefore prefers the worker's text).</summary>
    private static string SclFc() => "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Document>\n<SW.Blocks.FC ID=\"0\">\n"
        + "<AttributeList><Name>FC_Limit</Name><Number>007</Number><ProgrammingLanguage>SCL</ProgrammingLanguage></AttributeList>"
        + "<ObjectList><SW.Blocks.CompileUnit ID=\"0\"><AttributeList><NetworkSource><StructuredText xmlns=\"" + SclNs + "\">"
        + "<Token Text=\"IF\"/><Blank Num=\"1\"/>" + Local("Start")
        + "<Blank Num=\"1\"/><Token Text=\"AND\"/><Blank Num=\"1\"/><Token Text=\"NOT\"/><Blank Num=\"1\"/>"
        + QuotedGlobal("Motor_Speed", "Actual")
        + "<Token Text=\"&gt;\"/>" + Const("10")
        + "<Blank Num=\"1\"/><Token Text=\"THEN\"/><NewLine Num=\"1\"/><Blank Num=\"2\"/>" + Local("Run")
        + "<Token Text=\" := \"/><Token Text=\"TRUE\"/><Token Text=\";\"/><NewLine Num=\"1\"/><Token Text=\"END_IF\"/><Token Text=\";\"/><NewLine Num=\"1\"/>"
        + "<LineComment><Text> done</Text></LineComment>"
        + "</StructuredText></NetworkSource></AttributeList></SW.Blocks.CompileUnit>"
        + "<SW.Blocks.CompileUnit ID=\"1\"><AttributeList><NetworkSource><StructuredText xmlns=\"" + SclNs + "\">"
        + "<Token Text=\"&quot;\"/><Token Text=\"FB_Speed\"/><Token Text=\"&quot;\"/>"
        + "<Access Scope=\"Call\"><CallInfo Name=\"FB_Speed\" BlockType=\"FB\"><Instance Scope=\"GlobalVariable\"><Symbol><Component Name=\"InstDB_Speed\"/></Symbol></Instance>"
        + "<Parameter Name=\"Speed\" Section=\"Input\" Type=\"Int\">" + Const("1200") + "<Token Text=\",\"/></Parameter>"
        + "</CallInfo></Access>"
        + "<Token Text=\"(\"/><Token Text=\"&quot;\"/><Token Text=\"InstDB_Speed\"/><Token Text=\"&quot;\"/><Token Text=\")\"/><Token Text=\";\"/>"
        + "</StructuredText></NetworkSource></AttributeList></SW.Blocks.CompileUnit>"
        + "</ObjectList></SW.Blocks.FC></Document>";

    private static string GlobalDb() => "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Document><SW.Blocks.GlobalDB ID=\"0\">"
        + "<AttributeList><Name>DB_Data</Name><Number>100</Number><ProgrammingLanguage>DB</ProgrammingLanguage>"
        + "<Interface><Sections xmlns=\"" + IfaceNs + "\"><Section Name=\"Static\">"
        + "<Member Name=\"Counter\" Datatype=\"Int\"><StartValue>0</StartValue></Member>"
        + "<Member Name=\"Struct_1\" Datatype=\"&quot;UDT_Motor&quot;\"><Comment><MultiLanguageText Lang=\"en-US\">nested</MultiLanguageText></Comment>"
        + "<Member Name=\"Speed\" Datatype=\"Int\"/><Member Name=\"Ready\" Datatype=\"Bool\"/></Member>"
        + "<Member Name=\"Arr\" Datatype=\"Array[0..2] of Byte\"><Subelement Path=\"1\"><StartValue>16#FF</StartValue></Subelement></Member>"
        + "</Section></Sections></Interface></AttributeList></SW.Blocks.GlobalDB></Document>";

    private static string TagTable(string tableName, params (string Name, string Type, string Address, string Comment)[] tags)
    {
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Document><SW.Tags.PlcTagTable ID=\"0\"><AttributeList><Name>").Append(tableName).Append("</Name></AttributeList><ObjectList>");
        foreach (var (name, type, address, comment) in tags)
        {
            sb.Append("<SW.Tags.PlcTag ID=\"0\"><AttributeList><Name>").Append(name).Append("</Name><DataTypeName>").Append(type)
                .Append("</DataTypeName><LogicalAddress>").Append(address).Append("</LogicalAddress></AttributeList>");
            sb.Append("<ObjectList><MultilingualText CompositionName=\"Comment\"><ObjectList>")
                .Append("<MultilingualTextItem><AttributeList><Culture>en-US</Culture><Text>").Append(comment).Append("</Text></AttributeList></MultilingualTextItem>")
                .Append("<MultilingualTextItem><AttributeList><Culture>nl-NL</Culture><Text>nl comment</Text></AttributeList></MultilingualTextItem>")
                .Append("</ObjectList></MultilingualText></ObjectList></SW.Tags.PlcTag>");
        }

        sb.Append("</ObjectList></SW.Tags.PlcTagTable></Document>");
        return sb.ToString();
    }

    // ------------------------------------------------------------ block files

    [Fact]
    public void Stl_Block_Is_Parsed_With_Interface_Code_Title_And_Calls()
    {
        using var tmp = new TempDir();
        var file = tmp.File("FB_Motor.xml", StlFb());
        var result = PlcParser.ParseBlockFile(file, "FB_Motor.xml");
        Assert.Null(result.Error);
        var block = result.Block!;
        Assert.Equal("FB_Motor", block.BlockName);
        Assert.Equal("10", block.BlockNumber);
        Assert.Equal("FB", block.BlockType);
        Assert.Equal("STL", block.ProgrammingLanguage);
        Assert.Equal("FSA", block.HeaderAuthor);
        Assert.Equal("1.2", block.HeaderVersion);
        Assert.Equal("Motor control", block.BlockTitle); // en-US preferred
        Assert.Equal("Drives one motor", block.Comment);
        Assert.Equal("", block.Folder);
        Assert.Equal("FB_Motor.xml", block.SourceFile);

        // Interface: 4 top-level members, comments in the preferred language
        Assert.Equal(4, block.InterfaceCount);
        Assert.Single(block.Interface.Inputs);
        Assert.Equal("Start push button", block.Interface.Inputs[0].Comment);
        Assert.Equal("1500", block.Interface.Constants[0].StartValue);
        Assert.Equal("0", block.Interface.Temps[0].StartValue);

        // Tag references and calls (sorted, deduplicated); the instance DB of the call is not a tag
        Assert.Equal(new[] { "DB_Log", "Motor_Speed", "Motor_Start" }, block.TagReferences);
        Assert.Equal(new[] { "FB_Speed" }, block.Calls);

        // Networks: titles, comments, reconstructed code with real comparison mnemonics
        Assert.Equal(2, block.Networks.Count);
        Assert.Equal("STL", block.Networks[0].Language);
        Assert.Equal("Start/stop", block.Networks[0].Title);
        Assert.Equal("Start / stop", block.Networks[0].Comment);
        Assert.Equal(MotorNetwork, block.Networks[0].Code);
        Assert.Equal("Call", block.Networks[1].Title);
        Assert.Equal("", block.Networks[1].Comment);
        Assert.Equal(CallNetwork, block.Networks[1].Code);

        Assert.Equal(
            "// Network 1: Start/stop\n" +
            "// Comment: Start / stop\n" +
            MotorNetwork + "\n" +
            "// Network 2: Call\n" +
            CallNetwork,
            block.Code);
    }

    [Fact]
    public void Scl_Block_Is_Reconstructed_And_Normalises_The_Number()
    {
        using var tmp = new TempDir();
        var file = tmp.File("FC_Limit.xml", SclFc());
        var block = PlcParser.ParseBlockFile(file, "FC_Limit.xml").Block!;
        Assert.Equal("FC", block.BlockType);
        Assert.Equal("SCL", block.ProgrammingLanguage);
        Assert.Equal("7", block.BlockNumber); // Python: int("007") -> 7
        Assert.Equal("", block.BlockTitle);
        Assert.Equal(new[] { "Motor_Speed.Actual" }, block.TagReferences);
        Assert.Equal(new[] { "FB_Speed", "InstDB_Speed" }, block.Calls); // CallInfo name + instance DB symbol
        Assert.Equal("IF #Start AND NOT \"Motor_Speed\".Actual>10 THEN\n  #Run := TRUE;\nEND_IF;\n// done", block.Networks[0].Code);
        // Python's SCL call reconstruction is crude and is ported as it is: the CallInfo name, then
        // each parameter without its separator (the Token "," of the fixture lands after the constant),
        // and an Instance that holds a Symbol rather than a Component is skipped. The live source
        // therefore shows the worker's text instead of this reconstruction.
        Assert.Equal("\"FB_Speed\"\"FB_Speed\"Speed1200,  [Input/Int](\"InstDB_Speed\");", block.Networks[1].Code);
        Assert.Equal("123", BlockResult.NormalizeBlockNumber("123"));
        Assert.Equal("0", BlockResult.NormalizeBlockNumber("0"));
        Assert.Equal("FB_Main", BlockResult.NormalizeBlockNumber("FB_Main"));
    }

    [Fact]
    public void Global_Db_Members_Are_Counted_Including_Nested_And_Subelements()
    {
        using var tmp = new TempDir();
        var file = tmp.File("DB_Data.xml", GlobalDb());
        var block = PlcParser.ParseBlockFile(file, "DB_Data.xml").Block!;
        Assert.Equal("DB", block.BlockType);
        Assert.Equal("DB_Data", block.BlockName);
        Assert.Equal("DB", block.ProgrammingLanguage);
        Assert.Equal(0, block.Networks.Count); // no code
        Assert.Equal("", block.Code);
        Assert.Equal(5, block.InterfaceCount); // Counter, Struct_1 (+2 nested), Arr
        Assert.Empty(block.TagReferences);
        Assert.Empty(block.Calls);
    }

    [Fact]
    public void Folder_And_Filename_Fallbacks_And_Non_Block_Files()
    {
        using var tmp = new TempDir();
        // A UDT without a Name attribute: the file stem becomes the name, the language the type
        var udt = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Document><SW.Types.PlcDataType ID=\"0\"><AttributeList>" + Interface + "</AttributeList></SW.Types.PlcDataType></Document>";
        var udtFile = tmp.File(System.IO.Path.Combine("Types", "UDT_Motor.xml"), udt);
        var block = PlcParser.ParseBlockFile(udtFile, System.IO.Path.Combine("Types", "UDT_Motor.xml")).Block!;
        Assert.Equal("UDT", block.BlockType);
        Assert.Equal("UDT_Motor", block.BlockName);
        Assert.Equal("UDT", block.ProgrammingLanguage);
        Assert.Equal("Types", block.Folder);
        Assert.Equal("Types/UDT_Motor.xml", block.SourceFile);
        Assert.Equal(4, block.InterfaceCount);

        // A tag table is not a block; a broken file is a parse error
        var tableFile = tmp.File("PLC tags_1.xml", TagTable("PLC tags_1", ("A", "Bool", "%I0.0", "")));
        Assert.Same(BlockFileResult.NotABlock, PlcParser.ParseBlockFile(tableFile, "PLC tags_1.xml"));
        var broken = tmp.File("Broken.xml", "<?xml version=\"1.0\"?><Document><SW.Blocks.FC ID=\"0\"><AttributeList>");
        var error = PlcParser.ParseBlockFile(broken, "Broken.xml");
        Assert.Null(error.Block);
        Assert.StartsWith("XML parse error:", error.Error);
        Assert.Equal("Broken.xml", error.ErrorFile);
    }

    // ------------------------------------------------------------ discovery and tag tables

    [Fact]
    public void Find_Block_Files_Skips_The_Plc_Tags_Folder_And_Sorts()
    {
        using var tmp = new TempDir();
        tmp.File("Zeta.xml", "x");
        tmp.File("Alpha.xml", "x");
        tmp.File(System.IO.Path.Combine("Sub", "Beta.xml"), "x");
        tmp.File(System.IO.Path.Combine("PLC tags", "Table.xml"), "x");
        tmp.File(System.IO.Path.Combine("PLC tags", "Nested", "Table2.xml"), "x");
        tmp.File("notes.txt", "x");

        var files = PlcParser.FindBlockFiles(tmp.Path).Select(f => f.RelPath.Replace('\\', '/')).ToList();
        Assert.Equal(new[] { "Alpha.xml", "Sub/Beta.xml", "Zeta.xml" }, files);
    }

    [Fact]
    public void Tag_Tables_Read_Name_Type_Address_And_Preferred_Language_Comment()
    {
        using var tmp = new TempDir();
        tmp.File("PLC tags_1.xml", TagTable("PLC tags_1", ("Motor_Start", "Bool", "%I0.0", "Start push button"), ("Motor_Run", "Bool", "%Q0.0", "")));
        tmp.File("ZAI.xml", TagTable("", ("AI_1", "Int", "%IW64", "analog in")));
        tmp.File("Broken.xml", "<Document><SW.Tags.PlcTagTable>");

        var (tags, tables) = PlcParser.ParseTagTables(tmp.Path);
        Assert.Equal(new[] { "PLC tags_1", "ZAI" }, tables);
        Assert.Equal(3, tags.Count);
        Assert.Equal(new PlcTagInfo { Name = "Motor_Start", Table = "PLC tags_1", DataType = "Bool", Address = "%I0.0", Comment = "Start push button" }, tags["Motor_Start"]);
        Assert.Equal("", tags["Motor_Run"].Comment);
        Assert.Equal("ZAI", tags["AI_1"].Table); // table name falls back to the file stem
        Assert.Empty(PlcParser.ParseTagTables(System.IO.Path.Combine(tmp.Path, "missing")).Tags);
    }

    // ------------------------------------------------------------ folder entry point

    [Fact]
    public void Parse_Plc_Directory_Assembles_Xref_Call_Tree_And_Summary()
    {
        using var tmp = new TempDir();
        var blocks = tmp.Dir("DATA_Program blocks");
        System.IO.File.WriteAllText(System.IO.Path.Combine(blocks, "FB_Motor.xml"), StlFb(), new UTF8Encoding(true)); // with BOM, like real exports
        System.IO.File.WriteAllText(System.IO.Path.Combine(blocks, "FC_Limit.xml"), SclFc());
        System.IO.File.WriteAllText(System.IO.Path.Combine(blocks, "DB_Data.xml"), GlobalDb());
        System.IO.File.WriteAllText(System.IO.Path.Combine(blocks, "Broken.xml"), "<Document><SW.Blocks.FC>");
        tmp.File(System.IO.Path.Combine("DATA_Program blocks", "PLC tags", "PLC tags_1.xml"), TagTable("PLC tags_1",
            ("Motor_Start", "Bool", "%I0.0", "Start"), ("Motor_Run", "Bool", "%Q0.0", ""), ("Motor_Speed", "Int", "%IW64", "")));
        tmp.File(System.IO.Path.Combine("DATA_Program blocks", "AI inline.xml"), TagTable("AI inline", ("AI_1", "Int", "%IW66", ""), ("Motor_Run", "Bool", "%Q9.9", "duplicate loses")));

        var result = PlcParser.ParsePlcDirectory(blocks);
        var s = result.Summary;

        Assert.Equal(3, s.TotalBlocks);
        Assert.Equal((1, 1, 0, 1, 0), (s.FbCount, s.FcCount, s.ObCount, s.DbCount, s.IdbCount));
        Assert.Equal((1, 1), (s.SclCount, s.StlCount));
        Assert.Equal(3, s.TotalCalls); // FB_Speed (FB_Motor) + FB_Speed, InstDB_Speed (FC_Limit)
        Assert.Equal(4, s.UniqueTagRefs); // DB_Log, Motor_Speed, Motor_Speed.Actual, Motor_Start
        Assert.Equal(4, s.TotalTagRefs);
        Assert.Equal(9, s.TotalInterfaces); // 4 (FB) + 0 (FC without interface) + 5 (DB)
        Assert.Equal(4, s.PlcTagsLoaded); // Motor_Start, Motor_Run, Motor_Speed + AI_1 (inline table, first wins)
        Assert.Single(result.Errors);
        Assert.Equal("Broken.xml", result.Errors[0].File);
        Assert.Equal(PlcParser.ResolvePosix(blocks), result.SourcePath);

        // call tree: forward as parsed, reverse sorted unique (ordinal: FB_Motor before FC_Limit)
        Assert.Equal(new[] { "FB_Speed" }, result.CallTree["FB_Motor"]);
        Assert.Equal(new[] { "FB_Speed", "InstDB_Speed" }, result.CallTree["FC_Limit"]);
        Assert.Equal(new[] { "FB_Motor", "FC_Limit" }, result.CalledBy["FB_Speed"]);
        Assert.Equal(new[] { "FC_Limit" }, result.CalledBy["InstDB_Speed"]);
        Assert.False(result.CalledBy.ContainsKey("FB_Motor"));

        // tag xref: exact table match, base-name match, not in table
        Assert.Equal("%I0.0", result.TagXref["Motor_Start"].PlcTagAddress);
        Assert.Equal("Bool", result.TagXref["Motor_Start"].DataType);
        Assert.Equal(new[] { "FB_Motor" }, result.TagXref["Motor_Start"].UsedIn);
        Assert.Equal("%IW64", result.TagXref["Motor_Speed.Actual"].PlcTagAddress); // base name "Motor_Speed"
        Assert.Equal("Int", result.TagXref["Motor_Speed.Actual"].DataType);
        Assert.Equal(new[] { "FC_Limit" }, result.TagXref["Motor_Speed.Actual"].UsedIn);
        Assert.Equal("(not in tag table)", result.TagXref["DB_Log"].PlcTagAddress);
        Assert.Equal("?", result.TagXref["DB_Log"].DataType);

        // the inline tag table in the blocks folder merged with first-wins
        Assert.Equal("PLC tags_1", result.PlcTags["Motor_Run"].Table);
        Assert.Equal("AI inline", result.PlcTags["AI_1"].Table);
        Assert.Equal(new[] { "AI_1", "Motor_Run", "Motor_Speed", "Motor_Start" }, result.PlcTags.Keys);
    }

    [Fact]
    public void Parse_Plc_Directory_Reports_A_Missing_Folder()
    {
        using var tmp = new TempDir();
        var missing = System.IO.Path.Combine(tmp.Path, "nope");
        var result = PlcParser.ParsePlcDirectory(missing);
        Assert.Empty(result.Blocks);
        Assert.Single(result.Errors);
        Assert.Equal("Path does not exist: " + PlcParser.ResolvePosix(missing), result.Errors[0].Error);
        Assert.Equal(PlcParser.ResolvePosix(missing), result.SourcePath);
    }

    // ------------------------------------------------------------ live source

    [Fact]
    public void Parse_Documents_Splits_A_Multi_Document_Export()
    {
        var xml = "--- FILE: a.xml ---\n" + StlFb() + "\n--- FILE: b.xml ---\n" + SclFc();
        var roots = PlcParser.ParseDocuments(xml);
        Assert.Equal(2, roots.Count);
        Assert.Equal("FB", PlcParser.DetectBlockType(roots[0]).Type);
        Assert.Equal("FC", PlcParser.DetectBlockType(roots[1]).Type);
        Assert.Empty(PlcParser.ParseDocuments(""));
        Assert.Empty(PlcParser.ParseDocuments("<?xml version=\"1.0\"?><Document><SW.Blocks.FC ID=\"0\">")); // unparseable
    }

    [Fact]
    public void Live_Extraction_Uses_The_Worker_Source_As_Code_And_Xml_For_Structure()
    {
        var workerSource = "// Network 1\n      A     \"Motor_Start\"\n      A(     #Start\n// Network 2\n      CALL \"FB_Speed\", \"InstDB_Speed\"\n";
        var blocks = new List<LiveBlockInfo>
        {
            new() { Name = "FB_Motor", Type = "FB", Number = 10, Language = "STL", Xml = StlFb(), Source = workerSource },
            new() { Name = "FC_Stale", Type = "FC", Number = 20, Language = "STL", Xml = "", Source = "", IsConsistent = false },
            new() { Name = "DB_Hidden", Type = "GlobalDB", Number = 30, Language = "DB", Xml = "", Source = "", IsConsistent = true, IsKnowHowProtected = true },
            new() { Name = "FC_Raw", Type = "FC", Number = 40, Language = "LAD", Xml = "", Source = "<?xml version=\"1.0\"?><Document/>" },
        };
        var tables = new List<TagTableInfo>
        {
            new() { Name = "PLC tags_1", Tags = { new TagInfo { Name = "Motor_Start", DataType = "Bool", LogicalAddress = "%I0.0", Comment = "Start" } } },
        };

        var result = LiveExtraction.BuildLiveExtraction("plc:PLC_1@D:/p/plant.ap18", "PLC_1", blocks, tables);

        Assert.Equal("plc:PLC_1@D:/p/plant.ap18", result.SourcePath);
        Assert.Equal(4, result.Summary.TotalBlocks);
        Assert.Equal((1, 2, 0, 1, 0), (result.Summary.FbCount, result.Summary.FcCount, result.Summary.ObCount, result.Summary.DbCount, result.Summary.IdbCount)); // FC_Raw counts as the FC the roster says it is
        Assert.Equal(3, result.Errors.Count); // two empty XML, one raw-XML source that is no block document

        var motor = result.Blocks[0];
        Assert.Equal(workerSource, motor.Code); // the worker's text, as sent
        Assert.Equal(2, motor.Networks.Count); // structure still from the XML
        Assert.Equal(4, motor.InterfaceCount);
        Assert.Equal(new[] { "FB_Speed" }, motor.Calls);
        Assert.Equal("PLC_1/FB_Motor.xml", motor.SourceFile);
        Assert.Equal("PLC_1", motor.Folder);
        Assert.Equal("Motor control", motor.BlockTitle);

        // Blocks without XML are listed (they exist) with zero counts and named as errors
        var stale = result.Blocks[1];
        Assert.Equal("FC_Stale", stale.BlockName);
        Assert.Equal("20", stale.BlockNumber);
        Assert.Equal("STL", stale.ProgrammingLanguage);
        Assert.Empty(stale.Calls);
        Assert.Equal("", stale.Code);
        Assert.Equal("DB", result.Blocks[2].BlockType); // GlobalDB normalised
        Assert.Equal("not readable — stale or UDT-inconsistent (not compiled in this session); run compile_check on this PLC, then extract again", result.Errors[0].Error);
        Assert.Equal("PLC_1/FC_Stale.xml", result.Errors[0].File);
        Assert.Equal("not readable — know-how protected; use knowhow_unlock", result.Errors[1].Error);
        Assert.Equal(result.Errors[0].Error, stale.ReadIssue);
        Assert.Equal("XML export is not a block document", result.Errors[2].Error);

        Assert.Equal("%I0.0", result.TagXref["Motor_Start"].PlcTagAddress);
        Assert.Equal("Bool", result.TagXref["Motor_Start"].DataType);
        Assert.Equal(1, result.Summary.PlcTagsLoaded);
        Assert.False(LiveExtraction.IsReadableSource("<?xml version=\"1.0\"?><Document/>"));
        Assert.False(LiveExtraction.IsReadableSource("   "));
        Assert.True(LiveExtraction.IsReadableSource("// Network 1\nA \"X\""));
        Assert.Equal("DB", LiveExtraction.NormalizeRosterType("GlobalDB"));
        Assert.Equal("IDB", LiveExtraction.NormalizeRosterType("InstanceDB"));
        Assert.Equal("ArrayDB", LiveExtraction.NormalizeRosterType("ArrayDB"));
    }

    [Fact]
    public void Live_Extraction_Falls_Back_To_The_Ported_Reconstructor_Without_Worker_Source()
    {
        var blocks = new List<LiveBlockInfo> { new() { Name = "FB_Motor", Type = "FB", Number = 10, Language = "STL", Xml = StlFb(), Source = "" } };
        var result = LiveExtraction.BuildLiveExtraction("plc:X@y", "PLC_1", blocks, Array.Empty<TagTableInfo>());
        Assert.Equal(
            "// Network 1: Start/stop\n// Comment: Start / stop\n" + MotorNetwork + "\n// Network 2: Call\n" + CallNetwork,
            result.Blocks[0].Code);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Worker_Payload_Json_Is_Read()
    {
        var json = "[{\"name\":\"FC1\",\"type\":\"FC\",\"number\":1,\"language\":\"STL\",\"source\":\"A \\\"X\\\"\",\"xml\":\"<Document/>\",\"isConsistent\":true,\"isKnowHowProtected\":false}]";
        var (blocks, error) = LiveExtraction.ParseExtractedBlocks(json);
        Assert.Null(error);
        Assert.NotNull(blocks);
        Assert.Single(blocks!);
        Assert.Equal("FC1", blocks[0].Name);
        Assert.Equal(1, blocks[0].Number);
        Assert.Equal("A \"X\"", blocks[0].Source);
        Assert.Equal("<Document/>", blocks[0].Xml);
        Assert.True(blocks[0].IsConsistent);
        Assert.False(blocks[0].IsKnowHowProtected);

        var (tables, tablesError) = LiveExtraction.ParseTagTables("[{\"name\":\"T\",\"folderPath\":\"\",\"isDefault\":true,\"tags\":[{\"name\":\"A\",\"dataType\":\"Bool\",\"logicalAddress\":\"%I0.0\",\"comment\":\"c\"}],\"userConstants\":[]}]");
        Assert.Null(tablesError);
        Assert.Equal(new PlcTagInfo { Name = "A", Table = "T", DataType = "Bool", Address = "%I0.0", Comment = "c" }, LiveExtraction.PlcTagsFromTagTables(tables!)["A"]);

        var (errored, err) = LiveExtraction.ParseExtractedBlocks("Error: No project is open.");
        Assert.Null(errored);
        Assert.Equal("Error: No project is open.", err);
        var (_, bad) = LiveExtraction.ParseHmiDevices("{not json");
        Assert.StartsWith("Error:", bad);
    }

    [Fact]
    public void Summary_Texts_Are_Formatted()
    {
        var plc = LiveExtraction.BuildLiveExtraction("plc:X@y", "PLC_1", new List<LiveBlockInfo>
        {
            new() { Name = "FB_Motor", Type = "FB", Number = 10, Language = "STL", Xml = StlFb(), Source = "// Network 1" },
            new() { Name = "FC_Stale", Type = "FC", Number = 20, Language = "STL" },
        }, Array.Empty<TagTableInfo>());

        Assert.Equal(
            "## PLC Block Extraction: PLC_1\n" +
            "\n" +
            "**Blocks found:** 2 (1 FB, 1 FC, 0 OB, 0 DB, 0 IDB)\n" +
            "**Languages:** 0 SCL, 2 STL\n" +
            "**PLC tags loaded:** 0\n" +
            "**Tag references:** 3 unique tags across all blocks\n" +
            "**Block calls:** 1 calls between blocks (1 program blocks unreadable — their calls are missing)\n" +
            "**Cache key:** `plc:0123456789ab` (reference this for follow-up queries)\n" +
            "\n" +
            "| Block | Type | # | Lang | Interface | Calls | Tags |\n" +
            "|-------|------|---|------|-----------|-------|------|\n" +
            "| FB_Motor | FB | 10 | STL | 4 | 1 | 3 |\n" +
            "| FC_Stale | FC | 20 | STL | 0 | 0 | 0 |\n" +
            "\n" +
            "⚠️ 1 of 2 blocks could not be read (stale/not compiled in this session — compile the PLC to make them readable)\n" +
            "\n" +
            "Ask follow-up questions about any block, tag, or call relationship. For example: 'Show me the code of FC102', 'Which blocks use tag Motor_Speed?', or 'Draw the call tree starting from OB1'.",
            LiveExtraction.FormatExtractPlcSummary(plc, "plc:0123456789ab", "PLC_1"));

        // 51 blocks: the table stops at 50 rows
        using var tmp = new TempDir();
        var many = new List<BlockResult>();
        for (var i = 1; i <= 51; i++)
        {
            many.Add(new BlockResult { BlockName = "FC" + i, BlockType = "FC", BlockNumber = i.ToString(), ProgrammingLanguage = "STL" });
        }

        var fiftyOne = PlcParser.BuildExtraction("/x", many, new Dictionary<string, PlcTagInfo>());
        var text = LiveExtraction.FormatExtractPlcSummary(fiftyOne, "plc:k", "blocks");
        Assert.Contains("| FC50 | FC | 50 | STL | 0 | 0 | 0 |\n| ... and 1 more blocks | | | | | | |\n\nAsk follow-up", text);
        Assert.DoesNotContain("FC51", text);
        Assert.StartsWith("## PLC Block Extraction: blocks\n", text);
        Assert.Equal("blocks", LiveExtraction.BaseName(@"D:\x\y\blocks\"));
        Assert.Equal("blocks", LiveExtraction.BaseName("D:/x/y/blocks"));
    }
}
