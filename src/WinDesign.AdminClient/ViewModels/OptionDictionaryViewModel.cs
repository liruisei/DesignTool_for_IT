using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinDesign.Client.Services;
using WinDesign.Client.ViewModels;
using WinDesign.Contracts.OptionDictionaries;

namespace WinDesign.AdminClient.ViewModels;

/// <summary>字典值编辑行；顺序即保存顺序。</summary>
public partial class DictionaryValueRow : ObservableObject
{
    public DictionaryValueRow(string value)
    {
        this.value = value;
    }

    [ObservableProperty]
    private string value;
}

/// <summary>
/// 通用选项字典管理。规格书单选参数按 1:1 自动拥有字典（SPEC.{参数编码}），
/// 材料单位/材质使用系统字典；字典值变更会同步规格书参数的可选值。
/// </summary>
public partial class OptionDictionaryViewModel : ViewModelBase
{
    private readonly SessionService _session;

    public ObservableCollection<OptionDictionaryDto> Dictionaries { get; } = new();
    public ObservableCollection<DictionaryValueRow> ValueRows { get; } = new();

    [ObservableProperty]
    private OptionDictionaryDto? selectedDictionary;

    [ObservableProperty]
    private DictionaryValueRow? selectedValueRow;

    [ObservableProperty]
    private bool isCreating = true;

    [ObservableProperty]
    private string editCode = string.Empty;

    [ObservableProperty]
    private string editName = string.Empty;

    [ObservableProperty]
    private string editDescription = string.Empty;

    [ObservableProperty]
    private int editSortOrder;

    [ObservableProperty]
    private bool editIsActive = true;

    [ObservableProperty]
    private string? statusMessage;

    public string EditorTitle =>
        IsCreating ? "新建字典" : "编辑字典：" + EditCode;

    public bool HasSelectedDictionary => SelectedDictionary is not null;

    public bool IsCodeEditable => IsCreating;

    public bool CanDelete => SelectedDictionary is { IsSystem: false };

    public string UsageText => SelectedDictionary switch
    {
        null => string.Empty,
        { IsSystem: true } => "系统字典：编码不可改、不可删除；值可维护。",
        { } dictionary => dictionary.UsageText
    };

    public string ValueCountText => $"字典值（{ValueRows.Count} 个）";

    public OptionDictionaryViewModel(SessionService session)
    {
        _session = session;
        Title = "字典管理";
        _ = RefreshAsync();
    }

    public override Task RefreshAsync() => RunAsync(async () =>
    {
        var dictionaries = await _session.Api.GetOptionDictionariesAsync();
        SetDictionaries(dictionaries, SelectedDictionary?.Id);
    });

    partial void OnSelectedDictionaryChanged(OptionDictionaryDto? value)
    {
        OnPropertyChanged(nameof(HasSelectedDictionary));
        OnPropertyChanged(nameof(CanDelete));
        OnPropertyChanged(nameof(UsageText));
        OnPropertyChanged(nameof(IsCodeEditable));

        if (value is null)
        {
            ResetEditor();
            return;
        }

        LoadEditor(value);
    }

    partial void OnIsCreatingChanged(bool value) =>
        OnPropertyChanged(nameof(EditorTitle));

    partial void OnEditCodeChanged(string value) =>
        OnPropertyChanged(nameof(EditorTitle));

    [RelayCommand]
    private void NewDictionary()
    {
        SelectedDictionary = null;
        ResetEditor();
        StatusMessage = null;
    }

    [RelayCommand]
    private Task SaveAsync() => RunAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(EditCode) || string.IsNullOrWhiteSpace(EditName))
        {
            throw new ApiException("字典编码和名称不能为空");
        }

        var values = new List<string>();
        foreach (var row in ValueRows)
        {
            var value = row.Value.Trim();
            if (value.Length == 0)
            {
                continue;
            }
            if (values.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                throw new ApiException($"字典值重复：{value}");
            }
            values.Add(value);
        }

        var request = new OptionDictionaryUpsertRequest
        {
            Code = EditCode.Trim(),
            Name = EditName.Trim(),
            Description = EmptyToNull(EditDescription),
            IsActive = EditIsActive,
            SortOrder = EditSortOrder,
            Values = values
        };

        var saved = IsCreating || SelectedDictionary is null
            ? await _session.Api.CreateOptionDictionaryAsync(request)
            : await _session.Api.UpdateOptionDictionaryAsync(SelectedDictionary.Id, request);

        await ReloadAndSelectAsync(saved.Id);
        StatusMessage = "字典已保存";
    });

    [RelayCommand]
    private void CancelEdit()
    {
        if (!IsCreating && SelectedDictionary is not null)
        {
            LoadEditor(SelectedDictionary);
            return;
        }

        ResetEditor();
        StatusMessage = null;
    }

    [RelayCommand]
    private Task DeleteAsync() => RunAsync(async () =>
    {
        if (SelectedDictionary is null)
        {
            throw new ApiException("请选择要删除的字典");
        }
        if (SelectedDictionary.IsSystem)
        {
            throw new ApiException("系统字典不能删除");
        }

        await _session.Api.DeleteOptionDictionaryAsync(SelectedDictionary.Id);
        await ReloadAndSelectAsync(null);
        StatusMessage = "字典已删除";
    });

    [RelayCommand]
    private void AddValue()
    {
        var row = new DictionaryValueRow(string.Empty);
        ValueRows.Add(row);
        SelectedValueRow = row;
        NotifyValueCountChanged();
    }

    [RelayCommand]
    private void RemoveValue()
    {
        if (SelectedValueRow is null)
        {
            throw new ApiException("请选择要移除的字典值");
        }

        var index = ValueRows.IndexOf(SelectedValueRow);
        ValueRows.Remove(SelectedValueRow);
        SelectedValueRow = ValueRows.Count == 0
            ? null
            : ValueRows[Math.Min(index, ValueRows.Count - 1)];
        NotifyValueCountChanged();
    }

    [RelayCommand]
    private void MoveValueUp() => MoveValue(-1);

    [RelayCommand]
    private void MoveValueDown() => MoveValue(1);

    private void MoveValue(int offset)
    {
        if (SelectedValueRow is null)
        {
            throw new ApiException("请选择要调整顺序的字典值");
        }

        var from = ValueRows.IndexOf(SelectedValueRow);
        var to = from + offset;
        if (from < 0 || to < 0 || to >= ValueRows.Count)
        {
            return;
        }

        ValueRows.Move(from, to);
    }

    private async Task ReloadAndSelectAsync(Guid? selectId)
    {
        var dictionaries = await _session.Api.GetOptionDictionariesAsync();
        SetDictionaries(dictionaries, selectId);
    }

    private void SetDictionaries(
        IReadOnlyList<OptionDictionaryDto> dictionaries,
        Guid? selectId)
    {
        Dictionaries.Clear();
        foreach (var dictionary in dictionaries)
        {
            Dictionaries.Add(dictionary);
        }

        SelectedDictionary = selectId is Guid id
            ? Dictionaries.FirstOrDefault(x => x.Id == id)
            : Dictionaries.FirstOrDefault();
        if (SelectedDictionary is null)
        {
            ResetEditor();
        }
    }

    private void ResetEditor()
    {
        IsCreating = true;
        EditCode = string.Empty;
        EditName = string.Empty;
        EditDescription = string.Empty;
        EditSortOrder = Dictionaries.Count == 0 ? 0 : Dictionaries.Max(x => x.SortOrder) + 10;
        EditIsActive = true;
        ValueRows.Clear();
        SelectedValueRow = null;
        NotifyValueCountChanged();
        OnPropertyChanged(nameof(IsCodeEditable));
        OnPropertyChanged(nameof(CanDelete));
        OnPropertyChanged(nameof(UsageText));
    }

    private void LoadEditor(OptionDictionaryDto dictionary)
    {
        IsCreating = false;
        EditCode = dictionary.Code;
        EditName = dictionary.Name;
        EditDescription = dictionary.Description ?? string.Empty;
        EditSortOrder = dictionary.SortOrder;
        EditIsActive = dictionary.IsActive;

        ValueRows.Clear();
        foreach (var item in dictionary.Items.OrderBy(x => x.SortOrder))
        {
            ValueRows.Add(new DictionaryValueRow(item.Value));
        }
        SelectedValueRow = ValueRows.FirstOrDefault();
        NotifyValueCountChanged();
        ErrorMessage = null;
        StatusMessage = null;
    }

    private void NotifyValueCountChanged() =>
        OnPropertyChanged(nameof(ValueCountText));

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
