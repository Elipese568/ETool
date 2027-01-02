using System.Text;
using EliTool.Core.Text;
using Xunit;

namespace EliTool.Tests;

public sealed class OcrTableReconstructionTests
{
    private static OcrLineSource L(string text, double x, double y, double w = 50, double h = 20) => new(text, x, y, w, h);

    private static OcrTableResult SampleTable() => OcrTableReconstructor.Reconstruct(new[]
    {
        L("姓名", 10, 10, 40), L("年龄", 120, 12, 40), L("城市", 240, 11, 40),
        L("张三", 10, 50, 40), L("28", 120, 51, 30), L("北京", 240, 52, 40),
        L("李四", 10, 90, 40), L("35", 120, 91, 30), L("上海", 240, 92, 40)
    });

    [Fact]
    public void Reconstruct_ThreeColumnTable_GroupsRowsAndColumns()
    {
        var r = SampleTable();
        Assert.True(r.IsSuccess);
        Assert.Equal(3, r.RowCount);
        Assert.Equal(3, r.ColumnCount);
        Assert.Equal(new[] { "姓名", "年龄", "城市" }, r.Rows[0]);
        Assert.Equal(new[] { "张三", "28", "北京" }, r.Rows[1]);
        Assert.Equal(new[] { "李四", "35", "上海" }, r.Rows[2]);
    }

    [Fact]
    public void Reconstruct_IgnoresBlankLines_AndSortsByPosition()
    {
        var r = OcrTableReconstructor.Reconstruct(new[]
        {
            L("B2", 110, 60, 30), L(" ", 10, 60), L("B1", 10, 60, 30),
            L("A2", 110, 20, 30), L("A1", 10, 20, 30),
            L("Header2", 110, 0, 50), L("Header1", 10, 0, 50)
        });
        Assert.True(r.IsSuccess);
        Assert.Equal(3, r.RowCount);
        Assert.Equal("Header1", r.Rows[0][0]);
        Assert.Equal("A2", r.Rows[1][1]);
        Assert.Equal("B2", r.Rows[2][1]);
    }

    [Fact]
    public void Reconstruct_JoinsMultipleFragmentsInSameCell()
    {
        var r = OcrTableReconstructor.Reconstruct(new[]
        {
            L("name", 10, 0, 40), L("score", 150, 0, 40),
            L("Alice", 10, 40, 25), L("Smith", 40, 41, 25), L("95", 150, 40, 25)
        });
        Assert.True(r.IsSuccess);
        Assert.Equal("Alice Smith", r.Rows[1][0]);
    }

    [Fact]
    public void Reconstruct_KeepsSparseRow_WithEmptyCells()
    {
        var r = OcrTableReconstructor.Reconstruct(new[] { L("A", 10, 0), L("B", 100, 0), L("合计", 10, 40) });
        Assert.True(r.IsSuccess);
        Assert.Equal(2, r.RowCount);
        Assert.Equal(string.Empty, r.Rows[1][1]);
    }

    [Fact]
    public void Reconstruct_Empty_IsEmpty()
    {
        var r = OcrTableReconstructor.Reconstruct(Array.Empty<OcrLineSource>());
        Assert.Equal(OcrTableStatus.Empty, r.Status);
        Assert.False(r.IsSuccess);
    }

    [Fact]
    public void Reconstruct_MissingBounds_ReturnsMissingBounds()
    {
        var r = OcrTableReconstructor.Reconstruct(new[] { new OcrLineSource("text") });
        Assert.Equal(OcrTableStatus.MissingBounds, r.Status);
    }

    [Fact]
    public void Reconstruct_SingleColumn_IsNotATable()
    {
        var r = OcrTableReconstructor.Reconstruct(new[] { L("one", 10, 0), L("two", 10, 40), L("three", 10, 80) });
        Assert.Equal(OcrTableStatus.NotATable, r.Status);
    }

    [Fact]
    public void Reconstruct_TooManyLines_ReturnsTooLarge()
    {
        var r = OcrTableReconstructor.Reconstruct(new[] { L("a", 10, 0), L("b", 100, 0), L("c", 10, 40) }, new OcrTableOptions { MaxLines = 2 });
        Assert.Equal(OcrTableStatus.TooLarge, r.Status);
    }

    [Fact]
    public void Markdown_ContainsHeaderSeparatorAndEscapedCells()
    {
        var table = new OcrTableResult { Status = OcrTableStatus.Success, Rows = new[] { new[] { "a|b", "c" }, new[] { "x\ny", "z" } } };
        var md = OcrTableExporter.ToMarkdown(table);
        Assert.Contains("| a\\|b | c |", md);
        Assert.Contains("| --- | --- |", md);
        Assert.Contains("| x<br>y | z |", md);
    }

    [Fact]
    public void Markdown_EmptyOrFailedTable_IsEmpty()
    {
        Assert.Equal(string.Empty, OcrTableExporter.ToMarkdown(null));
        Assert.Equal(string.Empty, OcrTableExporter.ToMarkdown(new OcrTableResult { Status = OcrTableStatus.NotATable }));
    }

    [Fact]
    public void Csv_QuotesAndEscapes_AndProtectsFormulas()
    {
        var table = new OcrTableResult { Status = OcrTableStatus.Success, Rows = new[] { new[] { "=1+1", "a,b", "q\"x" }, new[] { "+2", "-3", "@cmd" } } };
        var csv = OcrTableExporter.ToCsv(table);
        Assert.Contains("\"'=1+1\"", csv);
        Assert.Contains("\"a,b\"", csv);
        Assert.Contains("\"q\"\"x\"", csv);
        Assert.Contains("\"'+2\"", csv);
        Assert.Contains("\"'-3\"", csv);
        Assert.Contains("\"'@cmd\"", csv);
    }

    [Fact]
    public void CsvBytes_HaveUtf8Bom_AndMatchText()
    {
        var table = SampleTable();
        var text = OcrTableExporter.ToCsv(table);
        var bytes = OcrTableExporter.ToCsvBytes(table);
        Assert.True(bytes.Length >= 3);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
        Assert.Equal(text, Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3));
        Assert.Empty(OcrTableExporter.ToCsvBytes(null));
    }
}
