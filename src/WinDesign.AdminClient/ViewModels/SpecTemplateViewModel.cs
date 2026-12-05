using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinDesign.Client.Services;
using WinDesign.Client.ViewModels;
using WinDesign.Contracts.Dictionaries;
using WinDesign.Contracts.SpecTemplates;

namespace WinDesign.AdminClient.ViewModels;

/// <summary>模板参数编排的一行。顺序由行在列表中的位置决定，保存时按位置提交。</summary>
public partial class SpecTemplateParameterRow : ObservableObject
{
    public SpecTemplateParameterRow(
        Guid parameterId,
        string code,
        string name,
        string valueType,
        string? unit,
        string? parameterDefault,
        string? defaultValueOverride,
        bool isRequired,
        IReadOnlyList<string>? options = null,
        bool allowCustomValue = false)
    {
        ParameterId = parameterId;
        Code = code;
        Name = name;
        TypeText = SpecParameterValueTypes.Display(valueType);
        UnitText = unit ?? string.Empty;
        ParameterDefault = parameterDefault;
        this.defaultValueOverride = defaultValueOverride ?? string.Empty;
        this.isRequired = isRequired;
        this.allowCustomValue = allowCustomValue;

        Options = (options ?? Array.Empty<string>())
            .Select(x => x.Trim())
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        OptionsWithBlank = new[] { string.Empty }.Concat(Options).ToList();
    }

    public Guid ParameterId { get; }
    public string Code { get; }
    public string Name { get; }
    public string TypeText { get; }
    public string UnitText { get; }

    /// <summary>参数库默认值，仅用于提示；模板保存的是 DefaultValueOverride。</summary>
    public string? ParameterDefault { get; }

    /// <summary>该参数的字典值（模板行用于默认值下拉）。</summary>
    public IReadOnlyList<string> Options { get; }

    /// <summary>含空串的字典值列表：空串表示继承参数库默认值。</summary>
    public IReadOnlyList<string> OptionsWithBlank { get; }

    public bool HasOptions => Options.Count > 0;
    public bool HasNoOptions => !HasOptions;

    public string DefaultHint =>
        string.IsNullOrWhiteSpace(ParameterDefault) ? string.Empty : "库默认：" + ParameterDefault;

    [ObservableProperty]
    private string defaultValueOverride;

    [ObservableProperty]
    private bool isRequired;

    /// <summary>关闭时只能选字典值；打开时字典值作建议且允许手输。</summary>
    [ObservableProperty]
    private bool allowCustomValue;
}

/// <summary>可添加参数下拉项：同时带 Id 与「编码 名称」展示文本。</summary>
public sealed record AvailableParameterOption(Guid Id, string Display, SpecParameterDefinitionDto Parameter);

/// <summary>
/// 规格书模板管理：全局参数库 + 模板参数编排。
/// 参数库是唯一参数定义来源；模板只决定引用哪些参数、顺序、必填与默认值覆盖。
/// </summary>
public partial class SpecTemplateViewModel : ViewModelBase
{
    private const string EquipmentTypeDictionaryCode = "EQUIPMENT_TYPE";

    private readonly SessionService _session;
    private IReadOnlyList<DictionaryItemDto> _equipmentTypes = Array.Empty<DictionaryItemDto>();

    public SpecTemplateViewModel(SessionService session)
    {
        _session = session;
        Title = "规格书模板";
        _ = RefreshAsync();
    }

    // ---------- 参数库 ----------

    public ObservableCollection<SpecParameterDefinitionDto> Parameters { get; } = new();
    public IReadOnlyList<SpecParameterValueTypeDto> ValueTypeOptions => SpecParameterValueTypes.All;

    /// <summary>当前单选参数的可选值，来自选项字典（只读展示）。</summary>
    public ObservableCollection<string> ParameterOptionValues { get; } = new();

    [ObservableProperty]
    private SpecParameterDefinitionDto? selectedParameter;

    [ObservableProperty]
    private bool isCreatingParameter = true;

    [ObservableProperty]
    private string editParameterCode = string.Empty;

    [ObservableProperty]
    private string editParameterName = string.Empty;

    [ObservableProperty]
    private string editParameterValueType = SpecParameterValueTypes.Text;

    [ObservableProperty]
    private string editParameterUnit = string.Empty;

    [ObservableProperty]
    private string editParameterDefaultValue = string.Empty;

    [ObservableProperty]
    private string editParameterDescription = string.Empty;

    [ObservableProperty]
    private int editParameterSortOrder;

    [ObservableProperty]
    private bool editParameterIsActive = true;

    public string ParameterEditorTitle =>
        IsCreatingParameter ? "新建规格书参数" : "编辑规格书参数：" + EditParameterCode;

    public bool HasSelectedParameter => SelectedParameter is not null;

    public bool IsParameterOptionType =>
        string.Equals(EditParameterValueType, SpecParameterValueTypes.Option,
            StringComparison.OrdinalIgnoreCase);

    public bool IsParameterTextType => !IsParameterOptionType;

    public string ParameterDictionaryHint => !IsParameterOptionType
        ? string.Empty
        : SelectedParameter?.OptionDictionaryCode is { Length: > 0 } code
            ? $"字典：{code}（在「字典管理」中维护可选值）"
            : IsCreatingParameter
                ? "保存参数后自动创建字典，请到「字典管理」添加可选值。"
                : "在「字典管理」中维护可选值。";

    public string ParameterUsageText => SelectedParameter is { UsageCount: > 0 } parameter
        ? $"被 {parameter.UsageCount} 个模板引用，不能删除；请先在模板中移除。"
        : string.Empty;

    // ---------- 模板 ----------

    public ObservableCollection<SpecTemplateDto> Templates { get; } = new();
    public ObservableCollection<CodeNameOption> DisciplineOptions { get; } = new();
    public ObservableCollection<CodeNameOption> EquipmentTypeOptions { get; } = new();
    public ObservableCollection<SpecTemplateParameterRow> TemplateParameterRows { get; } = new();
    public ObservableCollection<AvailableParameterOption> AvailableParameters { get; } = new();

    [ObservableProperty]
    private SpecTemplateDto? selectedTemplate;

    [ObservableProperty]
    private bool isCreatingTemplate = true;

    [ObservableProperty]
    private string editTemplateCode = string.Empty;

    [ObservableProperty]
    private string editTemplateName = string.Empty;

    [ObservableProperty]
    private string editTemplateDiscipline = string.Empty;

    [ObservableProperty]
    private string editTemplateEquipmentTypeCode = string.Empty;

    [ObservableProperty]
    private int editTemplateVersion = 1;

    [ObservableProperty]
    private string editTemplateDescription = string.Empty;

    [ObservableProperty]
    private int editTemplateSortOrder;

    [ObservableProperty]
    private bool editTemplateIsActive = true;

    [ObservableProperty]
    private AvailableParameterOption? selectedAvailableParameter;

    [ObservableProperty]
    private SpecTemplateParameterRow? selectedTemplateParameterRow;

    [ObservableProperty]
    private string? statusMessage;

    public string TemplateEditorTitle =>
        IsCreatingTemplate ? "新建规格书模板" : "编辑规格书模板：" + EditTemplateCode;

    public bool HasSelectedTemplate => SelectedTemplate is not null;

    public string TemplateParameterCountText => $"参数编排（{TemplateParameterRows.Count} 项）";

    // ---------- 装载 ----------

    public override Task RefreshAsync() => RunAsync(async () =>
    {
        var parameters = await _session.Api.GetSpecParametersAsync();
        var equipmentTypes = await _session.Api.GetDictionaryItemsAsync(EquipmentTypeDictionaryCode);
        var templates = await _session.Api.GetSpecTemplatesAsync();

        _equipmentTypes = equipmentTypes;
        RefreshDisciplineOptions();

        SetParameters(parameters, SelectedParameter?.Id);
        SetTemplates(templates, SelectedTemplate?.Id);
        RebuildAvailableParameters();
    });

    partial void OnSelectedParameterChanged(SpecParameterDefinitionDto? value)
    {
        OnPropertyChanged(nameof(HasSelectedParameter));
        OnPropertyChanged(nameof(ParameterUsageText));

        if (value is null)
        {
            ResetParameterEditor();
            return;
        }

        LoadParameterEditor(value);
    }

    partial void OnSelectedTemplateChanged(SpecTemplateDto? value)
    {
        OnPropertyChanged(nameof(HasSelectedTemplate));

        if (value is null)
        {
            ResetTemplateEditor();
            return;
        }

        LoadTemplateEditor(value);
    }

    partial void OnIsCreatingParameterChanged(bool value) =>
        OnPropertyChanged(nameof(ParameterEditorTitle));

    partial void OnEditParameterCodeChanged(string value) =>
        OnPropertyChanged(nameof(ParameterEditorTitle));

    partial void OnEditParameterValueTypeChanged(string value)
    {
        OnPropertyChanged(nameof(IsParameterOptionType));
        OnPropertyChanged(nameof(IsParameterTextType));
        OnPropertyChanged(nameof(ParameterDictionaryHint));

        // 切换到单选时，旧的自由文本默认值不在字典里就清空，避免保存被服务端拒绝。
        if (IsParameterOptionType &&
            !string.IsNullOrWhiteSpace(EditParameterDefaultValue) &&
            !ParameterOptionValues.Contains(
                EditParameterDefaultValue, StringComparer.OrdinalIgnoreCase))
        {
            EditParameterDefaultValue = string.Empty;
        }
    }

    partial void OnIsCreatingTemplateChanged(bool value) =>
        OnPropertyChanged(nameof(TemplateEditorTitle));

    partial void OnEditTemplateCodeChanged(string value) =>
        OnPropertyChanged(nameof(TemplateEditorTitle));

    partial void OnEditTemplateDisciplineChanged(string value) =>
        RefreshEquipmentTypeOptions(clearInvalid: true);

    // ---------- 参数库命令 ----------

    [RelayCommand]
    private void NewParameter()
    {
        SelectedParameter = null;
        ResetParameterEditor();
        StatusMessage = null;
    }

    [RelayCommand]
    private Task SaveParameterAsync() => RunAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(EditParameterCode) || string.IsNullOrWhiteSpace(EditParameterName))
        {
            throw new ApiException("参数编码和名称不能为空");
        }

        var defaultValue = EmptyToNull(EditParameterDefaultValue);
        if (IsParameterOptionType &&
            defaultValue is not null &&
            !ParameterOptionValues.Contains(defaultValue, StringComparer.OrdinalIgnoreCase))
        {
            throw new ApiException("默认值必须来自字典中的可选值");
        }

        var request = new SpecParameterUpsertRequest
        {
            Code = EditParameterCode.Trim(),
            Name = EditParameterName.Trim(),
            ValueType = EditParameterValueType,
            Unit = EmptyToNull(EditParameterUnit),
            // 单选可选值由「字典管理」维护，这里不提交，避免覆盖字典。
            Options = null,
            DefaultValue = defaultValue,
            Description = EmptyToNull(EditParameterDescription),
            SortOrder = EditParameterSortOrder,
            IsActive = EditParameterIsActive
        };

        var saved = IsCreatingParameter
            ? await _session.Api.CreateSpecParameterAsync(request)
            : await _session.Api.UpdateSpecParameterAsync(SelectedParameter!.Id, request);

        var parameters = await _session.Api.GetSpecParametersAsync();
        SetParameters(parameters, saved.Id);
        RebuildAvailableParameters();
        StatusMessage = "规格书参数已保存";
    });

    [RelayCommand]
    private void CancelParameterEdit()
    {
        if (!IsCreatingParameter && SelectedParameter is not null)
        {
            LoadParameterEditor(SelectedParameter);
            return;
        }

        ResetParameterEditor();
    }

    [RelayCommand]
    private Task DeleteParameterAsync() => RunAsync(async () =>
    {
        if (SelectedParameter is null)
        {
            throw new ApiException("请先选择要删除的参数");
        }

        await _session.Api.DeleteSpecParameterAsync(SelectedParameter.Id);
        var parameters = await _session.Api.GetSpecParametersAsync();
        SetParameters(parameters, null);
        RebuildAvailableParameters();
        StatusMessage = "规格书参数已删除";
    });

    // ---------- 模板命令 ----------

    [RelayCommand]
    private void NewTemplate()
    {
        SelectedTemplate = null;
        ResetTemplateEditor();
        StatusMessage = null;
    }

    [RelayCommand]
    private Task SaveTemplateAsync() => RunAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(EditTemplateCode) || string.IsNullOrWhiteSpace(EditTemplateName))
        {
            throw new ApiException("模板编码和名称不能为空");
        }
        if (EditTemplateVersion < 1)
        {
            throw new ApiException("版本号必须大于 0");
        }

        var request = new SpecTemplateUpsertRequest
        {
            Code = EditTemplateCode.Trim(),
            Name = EditTemplateName.Trim(),
            Discipline = EmptyToNull(EditTemplateDiscipline),
            EquipmentTypeCode = EmptyToNull(EditTemplateEquipmentTypeCode),
            Version = EditTemplateVersion,
            IsActive = EditTemplateIsActive,
            Description = EmptyToNull(EditTemplateDescription),
            SortOrder = EditTemplateSortOrder,
            Parameters = TemplateParameterRows
                .Select(row => new SpecTemplateParameterUpsertRequest
                {
                    ParameterId = row.ParameterId,
                    IsRequired = row.IsRequired,
                    AllowCustomValue = row.AllowCustomValue,
                    DefaultValue = EmptyToNull(row.DefaultValueOverride)
                })
                .ToList()
        };

        var saved = IsCreatingTemplate
            ? await _session.Api.CreateSpecTemplateAsync(request)
            : await _session.Api.UpdateSpecTemplateAsync(SelectedTemplate!.Id, request);

        await ReloadTemplatesAsync(saved.Id);
        StatusMessage = "规格书模板已保存";
    });

    [RelayCommand]
    private void CancelTemplateEdit()
    {
        if (!IsCreatingTemplate && SelectedTemplate is not null)
        {
            LoadTemplateEditor(SelectedTemplate);
            return;
        }

        ResetTemplateEditor();
    }

    [RelayCommand]
    private Task DeleteTemplateAsync() => RunAsync(async () =>
    {
        if (SelectedTemplate is null)
        {
            throw new ApiException("请先选择要删除的模板");
        }

        await _session.Api.DeleteSpecTemplateAsync(SelectedTemplate.Id);
        await ReloadTemplatesAsync(null);
        StatusMessage = "规格书模板已删除";
    });

    [RelayCommand]
    private void AddTemplateParameter()
    {
        if (SelectedAvailableParameter is null)
        {
            throw new ApiException("请选择要添加的参数");
        }

        var parameter = SelectedAvailableParameter.Parameter;
        TemplateParameterRows.Add(new SpecTemplateParameterRow(
            parameter.Id,
            parameter.Code,
            parameter.Name,
            parameter.ValueType,
            parameter.Unit,
            parameter.DefaultValue,
            null,
            isRequired: false,
            options: parameter.Options));
        SelectedTemplateParameterRow = TemplateParameterRows[^1];
        NotifyTemplateParameterCountChanged();
    }

    [RelayCommand]
    private void MoveTemplateParameterUp() =>
        MoveTemplateParameter(-1);

    [RelayCommand]
    private void MoveTemplateParameterDown() =>
        MoveTemplateParameter(1);

    [RelayCommand]
    private void RemoveTemplateParameter()
    {
        if (SelectedTemplateParameterRow is null)
        {
            throw new ApiException("请选择要移除的参数");
        }

        var index = TemplateParameterRows.IndexOf(SelectedTemplateParameterRow);
        TemplateParameterRows.Remove(SelectedTemplateParameterRow);
        SelectedTemplateParameterRow = TemplateParameterRows.Count == 0
            ? null
            : TemplateParameterRows[Math.Min(index, TemplateParameterRows.Count - 1)];
        NotifyTemplateParameterCountChanged();
    }

    // ---------- 内部 ----------

    private void MoveTemplateParameter(int offset)
    {
        if (SelectedTemplateParameterRow is null)
        {
            throw new ApiException("请选择要调整顺序的参数");
        }

        var from = TemplateParameterRows.IndexOf(SelectedTemplateParameterRow);
        var to = from + offset;
        if (from < 0 || to < 0 || to >= TemplateParameterRows.Count)
        {
            return;
        }

        TemplateParameterRows.Move(from, to);
    }

    private void SetParameters(
        IReadOnlyList<SpecParameterDefinitionDto> parameters,
        Guid? selectId)
    {
        Parameters.Clear();
        foreach (var parameter in parameters)
        {
            Parameters.Add(parameter);
        }

        SelectedParameter = selectId is Guid id
            ? Parameters.FirstOrDefault(x => x.Id == id)
            : Parameters.FirstOrDefault();
        if (SelectedParameter is null)
        {
            ResetParameterEditor();
        }
    }

    private void SetTemplates(
        IReadOnlyList<SpecTemplateDto> templates,
        Guid? selectId)
    {
        Templates.Clear();
        foreach (var template in templates)
        {
            Templates.Add(template);
        }

        SelectedTemplate = selectId is Guid id
            ? Templates.FirstOrDefault(x => x.Id == id)
            : Templates.FirstOrDefault();
        if (SelectedTemplate is null)
        {
            ResetTemplateEditor();
        }
    }

    private async Task ReloadTemplatesAsync(Guid? selectId)
    {
        var templates = await _session.Api.GetSpecTemplatesAsync();
        SetTemplates(templates, selectId);
    }

    private void ResetParameterEditor()
    {
        IsCreatingParameter = true;
        EditParameterCode = string.Empty;
        EditParameterName = string.Empty;
        EditParameterValueType = SpecParameterValueTypes.Text;
        EditParameterUnit = string.Empty;
        ParameterOptionValues.Clear();
        EditParameterDefaultValue = string.Empty;
        EditParameterDescription = string.Empty;
        EditParameterSortOrder = Parameters.Count == 0 ? 0 : Parameters.Max(x => x.SortOrder) + 10;
        EditParameterIsActive = true;
        OnPropertyChanged(nameof(ParameterUsageText));
        OnPropertyChanged(nameof(ParameterDictionaryHint));
    }

    private void LoadParameterEditor(SpecParameterDefinitionDto parameter)
    {
        IsCreatingParameter = false;
        EditParameterCode = parameter.Code;
        EditParameterName = parameter.Name;
        EditParameterValueType = parameter.ValueType;
        EditParameterUnit = parameter.Unit ?? string.Empty;
        ParameterOptionValues.Clear();
        foreach (var option in parameter.Options)
        {
            ParameterOptionValues.Add(option);
        }
        EditParameterDefaultValue = parameter.DefaultValue ?? string.Empty;
        EditParameterDescription = parameter.Description ?? string.Empty;
        EditParameterSortOrder = parameter.SortOrder;
        EditParameterIsActive = parameter.IsActive;
        OnPropertyChanged(nameof(ParameterUsageText));
        OnPropertyChanged(nameof(ParameterDictionaryHint));
    }

    private void ResetTemplateEditor()
    {
        IsCreatingTemplate = true;
        EditTemplateCode = string.Empty;
        EditTemplateName = string.Empty;
        EditTemplateDiscipline = string.Empty;
        EditTemplateEquipmentTypeCode = string.Empty;
        EditTemplateVersion = 1;
        EditTemplateDescription = string.Empty;
        EditTemplateSortOrder = Templates.Count == 0 ? 0 : Templates.Max(x => x.SortOrder) + 10;
        EditTemplateIsActive = true;
        TemplateParameterRows.Clear();
        SelectedTemplateParameterRow = null;
        NotifyTemplateParameterCountChanged();
        RebuildAvailableParameters();
    }

    private void LoadTemplateEditor(SpecTemplateDto template)
    {
        IsCreatingTemplate = false;
        EditTemplateCode = template.Code;
        EditTemplateName = template.Name;
        EditTemplateDiscipline = template.Discipline ?? string.Empty;
        RefreshEquipmentTypeOptions(clearInvalid: false);
        EditTemplateEquipmentTypeCode = template.EquipmentTypeCode ?? string.Empty;
        EditTemplateVersion = template.Version;
        EditTemplateDescription = template.Description ?? string.Empty;
        EditTemplateSortOrder = template.SortOrder;
        EditTemplateIsActive = template.IsActive;

        TemplateParameterRows.Clear();
        foreach (var parameter in template.Parameters.OrderBy(x => x.SortOrder))
        {
            TemplateParameterRows.Add(new SpecTemplateParameterRow(
                parameter.ParameterId,
                parameter.ParameterCode,
                parameter.ParameterName,
                parameter.ValueType,
                parameter.Unit,
                parameter.ParameterDefaultValue,
                parameter.DefaultValueOverride,
                parameter.IsRequired,
                parameter.Options,
                parameter.AllowCustomValue));
        }

        SelectedTemplateParameterRow = TemplateParameterRows.FirstOrDefault();
        NotifyTemplateParameterCountChanged();
        RebuildAvailableParameters();
    }

    private void RefreshDisciplineOptions()
    {
        DisciplineOptions.Clear();
        DisciplineOptions.Add(new CodeNameOption(string.Empty, "不限专业"));
        foreach (var discipline in DisciplineCatalog.All)
        {
            DisciplineOptions.Add(discipline);
        }
    }

    /// <summary>设备类型按所选专业过滤；不限专业时列出全部类型。</summary>
    private void RefreshEquipmentTypeOptions(bool clearInvalid)
    {
        var selected = EditTemplateEquipmentTypeCode ?? string.Empty;
        EquipmentTypeOptions.Clear();
        EquipmentTypeOptions.Add(new CodeNameOption(string.Empty, "不限设备类型"));

        foreach (var item in _equipmentTypes
                     .Where(x => string.IsNullOrWhiteSpace(EditTemplateDiscipline) ||
                                 string.IsNullOrWhiteSpace(x.Discipline) ||
                                 string.Equals(x.Discipline, EditTemplateDiscipline,
                                     StringComparison.OrdinalIgnoreCase))
                     .OrderBy(x => x.SortOrder)
                     .ThenBy(x => x.Code, StringComparer.OrdinalIgnoreCase))
        {
            EquipmentTypeOptions.Add(new CodeNameOption(item.Code, $"{item.Code}  {item.Name}"));
        }

        if (clearInvalid &&
            selected.Length > 0 &&
            !EquipmentTypeOptions.Any(x => string.Equals(x.Code, selected, StringComparison.OrdinalIgnoreCase)))
        {
            EditTemplateEquipmentTypeCode = string.Empty;
        }
    }

    private void NotifyTemplateParameterCountChanged()
    {
        OnPropertyChanged(nameof(TemplateParameterCountText));
        RebuildAvailableParameters();
    }

    private void RebuildAvailableParameters()
    {
        var used = TemplateParameterRows.Select(x => x.ParameterId).ToHashSet();
        AvailableParameters.Clear();
        foreach (var parameter in Parameters
                     .Where(x => x.IsActive && !used.Contains(x.Id))
                     .OrderBy(x => x.SortOrder)
                     .ThenBy(x => x.Code))
        {
            AvailableParameters.Add(new AvailableParameterOption(
                parameter.Id,
                $"{parameter.Code}  {parameter.Name}",
                parameter));
        }

        SelectedAvailableParameter = AvailableParameters.FirstOrDefault();
    }

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
