namespace WinDesign.Client.Services;

/// <summary>基于 WPF SaveFileDialog 的 Excel 保存路径选择。</summary>
public sealed class ExportFileDialogService : IExportFileDialogService
{
    public string? PickExcelSavePath(string suggestedFileName)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出为 Excel",
            Filter = "Excel 工作簿 (*.xlsx)|*.xlsx",
            DefaultExt = ".xlsx",
            AddExtension = true,
            FileName = suggestedFileName,
            OverwritePrompt = true
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
