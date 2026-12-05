using System.IO;
using ClosedXML.Excel;
using WinDesign.Client.Services;

namespace WinDesign.Client.Tests;

public sealed class ExcelExporterTests
{
    [Fact]
    public void Export_WritesWorkbookWithTextAndNumericCells()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            $"windesign-export-{Guid.NewGuid():N}.xlsx");

        try
        {
            var headers = new[] { "建筑物", "信息点", "备注" };
            var rows = new[]
            {
                new object?[] { "FAR2-01", 20, "一层" },
                new object?[] { "FAR3-01", 30, null }
            };

            ExcelExporter.Export(path, "房间明细", headers, rows);

            Assert.True(File.Exists(path));
            using var workbook = new XLWorkbook(path);
            var sheet = workbook.Worksheet("房间明细");

            Assert.Equal("建筑物", sheet.Cell(1, 1).GetString());
            Assert.True(sheet.Cell(1, 1).Style.Font.Bold);

            // 数字必须保持数值类型，才能在 Excel 中排序和求和。
            Assert.Equal(20d, sheet.Cell(2, 2).GetDouble());
            Assert.Equal(XLDataType.Number, sheet.Cell(2, 2).DataType);

            Assert.Equal("FAR3-01", sheet.Cell(3, 1).GetString());
            Assert.True(string.IsNullOrEmpty(sheet.Cell(3, 3).GetString()));
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void NormalizeSheetName_ReplacesInvalidCharactersAndClampsLength()
    {
        var name = ExcelExporter.NormalizeSheetName("房间/明细:[1]?" + new string('长', 40));

        Assert.True(name.Length <= 31);
        Assert.DoesNotContain("/", name);
        Assert.DoesNotContain(":", name);
        Assert.DoesNotContain("[", name);
        Assert.DoesNotContain("]", name);
        Assert.DoesNotContain("?", name);
    }

    [Fact]
    public void SuggestFileName_StripsInvalidFileNameCharacters()
    {
        var name = ExcelExporter.SuggestFileName("信息设计", "A/B:C*D");

        Assert.StartsWith("信息设计_", name);
        Assert.EndsWith(".xlsx", name);
        Assert.DoesNotContain("/", name);
        Assert.DoesNotContain(":", name);
        Assert.DoesNotContain("*", name);
    }
}
