namespace WinDesign.Client.Services;

/// <summary>
/// 导出时的文件保存对话框。抽成接口便于 ViewModel 单测不弹窗。
/// </summary>
public interface IExportFileDialogService
{
    /// <summary>弹窗选择 .xlsx 保存路径；用户取消时返回 null。</summary>
    string? PickExcelSavePath(string suggestedFileName);
}
