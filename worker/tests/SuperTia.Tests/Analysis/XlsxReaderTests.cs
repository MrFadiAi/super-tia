using System.IO.Compression;
using System.Text;
using SuperTia.McpServer.Analysis;
using Xunit;

namespace SuperTia.Tests.Analysis;

/// <summary>
/// The small xlsx reader behind HMITags.xlsx (the Python host used openpyxl read_only/data_only):
/// shared strings, rich text, inline strings, numbers as Python prints them, booleans, empty and
/// missing cells, several sheets in workbook order — on generated workbooks.
/// </summary>
public class XlsxReaderTests
{
    [Fact]
    public void Reads_Every_Sheet_In_Workbook_Order_With_All_Cell_Kinds()
    {
        using var tmp = new TempDir();
        var path = new XlsxBuilder()
            .Sheet("Tag tables_1", new string?[][]
            {
                new[] { "Name", "Path", "Connection", "PLC tag", "DataType", "Length", "Start value", "Access Method", "Comment [en-US]" },
                new[] { "Motor_Start", "Tags_1", "PLC_1.HMI_1", "Motor_Start", "Bool", "1", "False", "Cyclic", "Start push button" },
                new[] { "Speed", null, "PLC_1.HMI_1", "DB_Data.Speed", "Int", null, "1500.0", "Cyclic", "rich:Rich comment" },
                new[] { "inline:Inline name", "", "", "", "Word", "2", "0.5", "On request", "inline:Inline comment" },
                new string?[] { null, null, null, null, null, null, null, null, null },
                new[] { "Big", "", "", "", "DWord", "16", "1E3", "", "" },
            })
            .Sheet("Second sheet", new string?[][]
            {
                new[] { "Name", "DataType" },
                new[] { "From sheet 2", "Real" },
            })
            .WriteTo(System.IO.Path.Combine(tmp.Path, "HMITags.xlsx"));

        var sheets = XlsxReader.ReadAll(path);
        Assert.Equal(new[] { "Tag tables_1", "Second sheet" }, sheets.Select(s => s.Name));

        var first = sheets[0].Rows;
        Assert.Equal(5, first.Count); // header + 4 data rows; the all-empty row is skipped, like openpyxl's read-only parser
        Assert.Equal(new[] { "Name", "Path", "Connection", "PLC tag", "DataType", "Length", "Start value", "Access Method", "Comment [en-US]" }, first[0]);
        Assert.Equal(new[] { "Motor_Start", "Tags_1", "PLC_1.HMI_1", "Motor_Start", "Bool", "1", "False", "Cyclic", "Start push button" }, first[1]);
        Assert.Equal(new[] { "Speed", null, "PLC_1.HMI_1", "DB_Data.Speed", "Int", null, "1500.0", "Cyclic", "Rich comment" }, first[2]);
        Assert.Equal(new[] { "Inline name", "", "", "", "Word", "2", "0.5", "On request", "Inline comment" }, first[3]);
        Assert.Equal(new[] { "Big", "", "", "", "DWord", "16", "1000.0", "", "" }, first[4]);

        Assert.Equal(new[] { "Name", "DataType" }, sheets[1].Rows[0]);
        Assert.Equal(new[] { "From sheet 2", "Real" }, sheets[1].Rows[1]);
    }

    [Fact]
    public void Numbers_Are_Printed_Like_Python_Str()
    {
        Assert.Equal("5", XlsxReader.PythonNumberText("5"));
        Assert.Equal("5.0", XlsxReader.PythonNumberText("5.0"));
        Assert.Equal("1500.0", XlsxReader.PythonNumberText("1500.0"));
        Assert.Equal("0.5", XlsxReader.PythonNumberText("0.5"));
        Assert.Equal("1000.0", XlsxReader.PythonNumberText("1E3"));
        Assert.Equal("1e+16", XlsxReader.PythonNumberText("1E16"));
        Assert.Equal("1e-05", XlsxReader.PythonNumberText("0.00001"));
        Assert.Equal("0.0001", XlsxReader.PythonNumberText("0.0001"));
        Assert.Equal("-2", XlsxReader.PythonNumberText("-2"));
        Assert.Equal("not a number", XlsxReader.PythonNumberText("not a number"));
    }

    [Fact]
    public void Sparse_Rows_Are_Padded_To_The_Sheet_Width()
    {
        // Row 2 names cell C2 without naming the empty A2/B2: the value must land in column C.
        using var tmp = new TempDir();
        var path = System.IO.Path.Combine(tmp.Path, "sparse.xlsx");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            Write(zip, "xl/workbook.xml", "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"S\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Write(zip, "xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
            Write(zip, "xl/worksheets/sheet1.xml", "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><dimension ref=\"A1:D3\"/><sheetData>"
                + "<row r=\"1\"><c r=\"A1\"><v>1</v></c><c r=\"B1\" t=\"inlineStr\"><is><t>two</t></is></c></row>"
                + "<row r=\"2\"><c r=\"C2\" t=\"inlineStr\"><is><t>third column</t></is></c></row>"
                + "<row r=\"3\"><c r=\"A3\" t=\"str\"><v>formula result</v></c></row>"
                + "</sheetData></worksheet>");
        }

        var rows = XlsxReader.ReadAll(path)[0].Rows;
        Assert.Equal(3, rows.Count);
        Assert.Equal(new[] { "1", "two", null, null }, rows[0]);
        Assert.Equal(new[] { null, null, "third column", null }, rows[1]);
        Assert.Equal(new[] { "formula result", null, null, null }, rows[2]);
    }

    [Fact]
    public void Load_Hmi_Tags_Keys_Rows_By_Name_And_Lets_Later_Sheets_Win()
    {
        using var tmp = new TempDir();
        var path = new XlsxBuilder()
            .Sheet("Tags", new string?[][]
            {
                new[] { "Name", "Path", "Connection", "PLC tag", "DataType", "HMI DataType", "Length", "Access Method", "Address", "Start value", "Comment [en-US]", "Acquisition mode", "Acquisition cycle", "Limit Upper 2", "Limit Lower 2" },
                new[] { "Motor_Start", "Tags_1", "PLC_1.HMI_1", "Motor_Start", "Bool", "Bool", "1", "Cyclic", "%I0.0", "False", "Start push button", "Cyclic", "1 s", "0", "0" },
                new[] { "Speed", "Tags_1", "PLC_1.HMI_1", "DB_Data.Speed", "Int", "Int", "2", "On request", "", "1500.0", "", "On request", "", "", "" },
                new[] { "", "no name", "", "", "", "", "", "", "", "", "", "", "", "", "" },
            })
            .Sheet("Tags 2", new string?[][]
            {
                new[] { "Name", "Path", "Connection", "PLC tag", "DataType", "HMI DataType", "Length", "Access Method", "Address", "Start value", "Comment [en-US]", "Acquisition mode", "Acquisition cycle", "Limit Upper 2", "Limit Lower 2" },
                new[] { "Motor_Start", "Tags_2", "PLC_2.HMI_1", "Motor_Start", "Bool", "Bool", "1", "Cyclic", "%I0.1", "True", "Second sheet wins", "Cyclic", "1 s", "", "" },
            })
            .WriteTo(System.IO.Path.Combine(tmp.Path, "HMITags.xlsx"));

        var tags = HmiParser.LoadHmiTags(path);
        Assert.Equal(2, tags.Count);
        Assert.Equal(
            new HmiTagRow
            {
                HmiTag = "Motor_Start", Path = "Tags_2", Connection = "PLC_2.HMI_1", PlcTag = "Motor_Start", DataType = "Bool", HmiDataType = "Bool",
                Length = "1", AccessMethod = "Cyclic", Address = "%I0.1", StartValue = "True", Comment = "Second sheet wins", AcquisitionMode = "Cyclic", AcquisitionCycle = "1 s",
            },
            tags["Motor_Start"]);
        Assert.Equal("DB_Data.Speed", tags["Speed"].PlcTag);
        Assert.Equal("1500.0", tags["Speed"].StartValue);
        Assert.Equal("", tags["Speed"].Comment);
    }

    [Fact]
    public void Load_Hmi_Tags_Is_Empty_For_Missing_Or_Unreadable_Workbooks()
    {
        using var tmp = new TempDir();
        Assert.Empty(HmiParser.LoadHmiTags(null));
        Assert.Empty(HmiParser.LoadHmiTags(System.IO.Path.Combine(tmp.Path, "missing.xlsx")));
        var notXlsx = tmp.File("not.xlsx", "this is not a zip");
        Assert.Empty(HmiParser.LoadHmiTags(notXlsx));
        var zipWithoutWorkbook = System.IO.Path.Combine(tmp.Path, "empty.zip");
        using (var zip = ZipFile.Open(zipWithoutWorkbook, ZipArchiveMode.Create))
        {
            zip.CreateEntry("something.txt");
        }

        Assert.Empty(HmiParser.LoadHmiTags(zipWithoutWorkbook));
    }

    private static void Write(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name);
        using var stream = entry.Open();
        var bytes = Encoding.UTF8.GetBytes(content);
        stream.Write(bytes, 0, bytes.Length);
    }
}
