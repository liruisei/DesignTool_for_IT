using System.Globalization;
using System.IO;
using ClosedXML.Excel;

namespace WinDesign.Client.Services;

/// <summary>
/// 生成可直接用 Excel 打开、编辑的 .xlsx 工作簿。
/// 表头加粗着色并冻结首行，正文保留数字类型，方便在 Excel 中继续计算和排序。
/// </summary>
public static class ExcelExporter
{
    public static void Export(
        string path,
        string sheetName,
        IReadOnlyList<string> headers,
        IEnumerable<IReadOnlyList<object?>> rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(NormalizeSheetName(sheetName));

        for (var column = 0; column < headers.Count; column++)
        {
            sheet.Cell(1, column + 1).Value = headers[column];
        }

        var rowIndex = 2;
        foreach (var row in rows)
        {
            for (var column = 0; column < headers.Count; column++)
            {
                var value = column < row.Count ? row[column] : null;
                SetCellValue(sheet.Cell(rowIndex, column + 1), value);
            }
            rowIndex++;
        }

        if (headers.Count == 0)
        {
            workbook.SaveAs(path);
            return;
        }

        var lastRow = Math.Max(rowIndex - 1, 1);
        var used = sheet.Range(1, 1, lastRow, headers.Count);

        var header = sheet.Range(1, 1, 1, headers.Count);
        header.Style.Font.Bold = true;
        header.Style.Font.FontColor = XLColor.White;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#1F2937");
        header.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        header.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        sheet.Row(1).Height = 22;

        used.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        used.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        used.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;

        // 冻结表头并启用筛选，列宽按内容自适应（上限 48，避免长文本撑得过宽）。
        sheet.SheetView.FreezeRows(1);
        if (lastRow > 1)
        {
            used.SetAutoFilter();
        }

        sheet.Columns(1, headers.Count).AdjustToContents();
        for (var column = 1; column <= headers.Count; column++)
        {
            var width = sheet.Column(column).Width;
            sheet.Column(column).Width = Math.Clamp(width + 2, 10, 48);
        }

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        workbook.SaveAs(path);
    }

    /// <summary>生成「模块_项目_时间.xlsx」形式的建议文件名，去掉文件名非法字符。</summary>
    public static string SuggestFileName(string prefix, string? projectName)
    {
        var parts = new List<string> { prefix };
        if (!string.IsNullOrWhiteSpace(projectName))
        {
            parts.Add(SanitizeFileNamePart(projectName));
        }
        parts.Add(DateTime.Now.ToString("yyyyMMdd_HHmmss"));
        return string.Join("_", parts) + ".xlsx";
    }

    /// <summary>工作表名最长 31 字符，且不能包含 : \ / ? * [ ]。</summary>
    public static string NormalizeSheetName(string? name)
    {
        var text = string.IsNullOrWhiteSpace(name) ? "Sheet1" : name.Trim();
        foreach (var invalid in new[] { ':', '\\', '/', '?', '*', '[', ']' })
        {
            text = text.Replace(invalid, '_');
        }
        return text.Length > 31 ? text[..31] : text;
    }

    private static void SetCellValue(IXLCell cell, object? value)
    {
        switch (value)
        {
            case null:
                return;
            case string text:
                if (!string.IsNullOrEmpty(text))
                {
                    cell.Value = text;
                }
                return;
            case bool flag:
                cell.Value = flag;
                return;
            case DateTime date:
                cell.Value = date;
                return;
            case decimal number:
                cell.Value = (double)number;
                return;
            case double number:
                cell.Value = number;
                return;
            case float number:
                cell.Value = number;
                return;
            case int or long or short or byte or uint or ulong or ushort or sbyte:
                cell.Value = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                return;
            default:
                cell.Value = value.ToString() ?? string.Empty;
                return;
        }
    }

    private static string SanitizeFileNamePart(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = value.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        var text = new string(chars);
        return text.Length > 40 ? text[..40] : text;
    }
}
