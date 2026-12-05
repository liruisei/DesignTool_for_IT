using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinDesign.Contracts.Equipment;
using WinDesign.Contracts.SpecTemplates;

namespace WinDesign.Client.ViewModels;

/// <summary>
/// 弹窗中的设备下拉项：除展示文本外带专业与设备类型，用于匹配规格书模板。
/// </summary>
public sealed record EquipmentSpecEquipmentOption(
    Guid Id,
    string Display,
    string Discipline = "",
    string? TypeCode = null);

public sealed record EquipmentSpecEditorContext(
    EquipmentSpecDto? Spec,
    IReadOnlyList<EquipmentSpecEquipmentOption> EquipmentOptions,
    bool IsReadOnly,
    Guid? DefaultEquipmentId = null,
    IReadOnlyList<SpecTemplateDto>? Templates = null);

/// <summary>模板下拉项：展示文本包含适用范围，便于区分精确匹配与后备模板。</summary>
public sealed record SpecTemplateOption(Guid Id, string Display, SpecTemplateDto Template);

public sealed record EquipmentSpecEditResult(
    Guid EquipmentId,
    string SpecCode,
    string SpecName,
    IReadOnlyList<SpecParameterDto> Parameters,
    Guid? TemplateId = null);

/// <summary>参数表的一行。Key/Value 直接双向绑定 DataGrid 单元格。</summary>
public partial class SpecParameterRow : ObservableObject
{
    [ObservableProperty]
    private string key = string.Empty;

    [ObservableProperty]
    private string value = string.Empty;

    /// <summary>由模板带入的必填标记；手工添加的行为 false。</summary>
    [ObservableProperty]
    private bool isRequired;

    /// <summary>模板参数的附加提示（单位/可选值/库默认值），仅用于悬停提示。</summary>
    public string? Hint { get; init; }

    /// <summary>模板字段的字典值（含空串）；为空表示普通文本框。</summary>
    public IReadOnlyList<string> Options { get; init; } = Array.Empty<string>();

    /// <summary>true = 字典值作建议且允许手输；false = 只能选字典值。</summary>
    public bool AllowCustomValue { get; init; }

    public bool HasOptions => Options.Count > 0;
    public bool HasNoOptions => !HasOptions;

    /// <summary>必填参数的原始参数名；有值时禁止改名，否则服务端快照校验会失败。</summary>
    public string? LockedKey { get; set; }

    public string RequirementText => IsRequired ? "必填" : string.Empty;

    partial void OnIsRequiredChanged(bool value) =>
        OnPropertyChanged(nameof(RequirementText));
}

public partial class EquipmentSpecEditorViewModel : ObservableObject
{
    private readonly EquipmentSpecDto? _spec;
    private readonly IReadOnlyList<SpecTemplateDto> _templates;
    private Guid? _appliedTemplateId;
    private string? _appliedTemplateName;

    public ObservableCollection<EquipmentSpecEquipmentOption> EquipmentOptions { get; } = new();
    public ObservableCollection<SpecParameterRow> Parameters { get; } = new();
    public ObservableCollection<SpecTemplateOption> TemplateOptions { get; } = new();

    [ObservableProperty]
    private string title = "新建规格书";

    [ObservableProperty]
    private Guid? selectedEquipmentId;

    [ObservableProperty]
    private string editSpecCode = string.Empty;

    [ObservableProperty]
    private string editSpecName = string.Empty;

    [ObservableProperty]
    private SpecParameterRow? selectedParameter;

    [ObservableProperty]
    private SpecTemplateOption? selectedTemplate;

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    private string? contentWarning;

    public bool IsReadOnly { get; }

    public bool IsEditable => !IsReadOnly;

    /// <summary>新建时可改归属设备；编辑时设备不可变更。</summary>
    public bool IsEquipmentEditable => _spec is null && IsEditable;

    /// <summary>模板只在新建时提供；已有规格书按原参数维护，避免误覆盖。</summary>
    public bool IsTemplatePickerVisible => _spec is null && IsEditable;

    public string TemplateHint =>
        IsTemplatePickerVisible && TemplateOptions.Count == 0
            ? "当前设备没有匹配的规格书模板，可手工添加参数。"
            : string.Empty;

    public string AppliedTemplateText => _appliedTemplateId is null
        ? string.Empty
        : $"已套用模板：{_appliedTemplateName}；必填项由服务端校验。";

    /// <summary>已有规格书展示创建时的模板来源与快照校验口径。</summary>
    public string TemplateInfoText => _spec?.TemplateCode is { Length: > 0 } code
        ? $"模板：{code}（必填项按创建时快照校验）"
        : string.Empty;

    public EquipmentSpecEditorViewModel(EquipmentSpecEditorContext context)
    {
        _spec = context.Spec;
        _templates = context.Templates ?? Array.Empty<SpecTemplateDto>();
        IsReadOnly = context.IsReadOnly;

        foreach (var option in context.EquipmentOptions)
        {
            EquipmentOptions.Add(option);
        }

        if (_spec is null)
        {
            SelectedEquipmentId = context.DefaultEquipmentId ?? EquipmentOptions.FirstOrDefault()?.Id;
            AddBlankRow();
            RebuildTemplateOptions();
            return;
        }

        Title = IsReadOnly ? $"查看规格书：{_spec.SpecCode}" : $"编辑规格书：{_spec.SpecCode}";
        SelectedEquipmentId = _spec.EquipmentId;
        EditSpecCode = _spec.SpecCode;
        EditSpecName = _spec.SpecName;
        ContentWarning = _spec.ContentWarning;

        // 历史规格书按创建时的必填快照标出必填项；没有快照的旧数据保持手工语义。
        var requiredKeys = _spec.RequiredKeys ?? Array.Empty<string>();
        foreach (var parameter in _spec.Parameters ?? Array.Empty<SpecParameterDto>())
        {
            var isRequired = requiredKeys.Contains(
                parameter.Key, StringComparer.OrdinalIgnoreCase);
            Parameters.Add(new SpecParameterRow
            {
                Key = parameter.Key,
                Value = parameter.Value,
                IsRequired = isRequired,
                LockedKey = isRequired ? parameter.Key : null
            });
        }

        // 参数全空时给编辑者一个空行，避免面对一张无法输入的空表。
        if (IsEditable && Parameters.Count == 0)
        {
            AddBlankRow();
        }
    }

    [RelayCommand]
    private void AddParameter()
    {
        var row = AddBlankRow();
        SelectedParameter = row;
    }

    [RelayCommand]
    private void RemoveParameter()
    {
        if (SelectedParameter is null)
        {
            return;
        }
        if (SelectedParameter.IsRequired)
        {
            ErrorMessage = $"必填参数「{SelectedParameter.Key}」不能删除；如需不同参数，请新建规格书。";
            return;
        }

        Parameters.Remove(SelectedParameter);
    }

    /// <summary>
    /// 用所选模板重建参数行：参数名取模板参数名称，值取生效默认值。
    /// 模板仅用于新建，避免覆盖已有规格书的人工编辑。
    /// </summary>
    [RelayCommand]
    private void ApplyTemplate()
    {
        if (_spec is not null)
        {
            ErrorMessage = "模板仅用于新建规格书";
            return;
        }
        if (SelectedTemplate is null)
        {
            ErrorMessage = "请选择规格书模板";
            return;
        }

        var template = SelectedTemplate.Template;
        Parameters.Clear();
        foreach (var parameter in template.Parameters.OrderBy(x => x.SortOrder))
        {
            Parameters.Add(new SpecParameterRow
            {
                Key = parameter.ParameterName,
                Value = parameter.DefaultValue ?? string.Empty,
                IsRequired = parameter.IsRequired,
                LockedKey = parameter.IsRequired ? parameter.ParameterName : null,
                Hint = BuildParameterHint(parameter),
                Options = parameter.Options.Count == 0
                    ? Array.Empty<string>()
                    : new[] { string.Empty }.Concat(parameter.Options).ToList(),
                AllowCustomValue = parameter.AllowCustomValue
            });
        }
        if (Parameters.Count == 0)
        {
            AddBlankRow();
        }

        if (string.IsNullOrWhiteSpace(EditSpecName))
        {
            EditSpecName = template.Name;
        }

        _appliedTemplateId = template.Id;
        _appliedTemplateName = template.Name;
        OnPropertyChanged(nameof(AppliedTemplateText));
        ErrorMessage = null;
    }

    partial void OnSelectedEquipmentIdChanged(Guid? value)
    {
        RebuildTemplateOptions();

        // 切换设备后原模板可能不再适用，解除绑定并取消必填标记；
        // 行内容保留，用户可继续手工编辑。
        if (_appliedTemplateId is null)
        {
            return;
        }

        _appliedTemplateId = null;
        _appliedTemplateName = null;
        foreach (var row in Parameters)
        {
            row.IsRequired = false;
            row.LockedKey = null;
        }
        OnPropertyChanged(nameof(AppliedTemplateText));
    }

    private void RebuildTemplateOptions()
    {
        TemplateOptions.Clear();
        var equipment = EquipmentOptions.FirstOrDefault(x => x.Id == SelectedEquipmentId);
        if (_spec is null && equipment is not null && IsEditable)
        {
            var matched = SpecTemplateMatcher.Match(
                _templates.Where(x => x.IsActive),
                equipment.Discipline,
                equipment.TypeCode);
            foreach (var template in matched)
            {
                TemplateOptions.Add(new SpecTemplateOption(
                    template.Id,
                    $"{template.Name}  （{template.ScopeText}）",
                    template));
            }
        }

        SelectedTemplate = TemplateOptions.FirstOrDefault();
        OnPropertyChanged(nameof(IsTemplatePickerVisible));
        OnPropertyChanged(nameof(TemplateHint));
    }

    private static string BuildParameterHint(SpecTemplateParameterDto parameter)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(parameter.Unit))
        {
            parts.Add("单位 " + parameter.Unit);
        }
        if (parameter.Options.Count > 0)
        {
            parts.Add("可选：" + string.Join(" / ", parameter.Options));
        }
        if (!string.IsNullOrWhiteSpace(parameter.ParameterDefaultValue))
        {
            parts.Add("库默认 " + parameter.ParameterDefaultValue);
        }
        return string.Join("；", parts);
    }

    /// <summary>把当前表单转换为 API 请求；参数规范化（空行、重复名、长度）统一交给 codec。</summary>
    public bool TryBuild(out EquipmentSpecEditResult? result, out string? error)
    {
        result = null;
        error = null;

        if (IsReadOnly)
        {
            error = "当前账号为只读，不能保存规格书";
            return false;
        }

        var equipmentId = _spec?.EquipmentId ?? SelectedEquipmentId;
        if (equipmentId is not Guid selectedEquipmentId)
        {
            error = "请选择设备";
            return false;
        }

        var code = EditSpecCode.Trim();
        var name = EditSpecName.Trim();
        if (code.Length == 0 || name.Length == 0)
        {
            error = "规格书编号和名称不能为空";
            return false;
        }

        if (Parameters.FirstOrDefault(x => x.IsRequired && string.IsNullOrWhiteSpace(x.Key))
            is not null)
        {
            error = "必填参数的参数名不能为空";
            return false;
        }
        if (Parameters.FirstOrDefault(x =>
                x.IsRequired &&
                x.LockedKey is { Length: > 0 } lockedKey &&
                !string.Equals(x.Key.Trim(), lockedKey, StringComparison.OrdinalIgnoreCase))
            is not null)
        {
            error = "必填参数的参数名不能修改";
            return false;
        }
        if (Parameters.FirstOrDefault(x =>
                x.IsRequired &&
                !string.IsNullOrWhiteSpace(x.Key) &&
                string.IsNullOrWhiteSpace(x.Value)) is { } missingValue)
        {
            error = $"参数「{missingValue.Key}」为必填，请填写参数值";
            return false;
        }
        if (Parameters.FirstOrDefault(x =>
                x.HasOptions &&
                !x.AllowCustomValue &&
                !string.IsNullOrWhiteSpace(x.Value) &&
                !x.Options.Contains(x.Value, StringComparer.OrdinalIgnoreCase))
            is { } invalidChoice)
        {
            error = $"参数「{invalidChoice.Key}」的值必须来自字典";
            return false;
        }

        var rows = Parameters.Select(x => new SpecParameterDto
        {
            Key = x.Key,
            Value = x.Value
        });
        if (!SpecContentCodec.TryNormalize(rows, out var normalized, out error))
        {
            return false;
        }

        result = new EquipmentSpecEditResult(
            selectedEquipmentId, code, name, normalized, _appliedTemplateId);
        return true;
    }

    private SpecParameterRow AddBlankRow()
    {
        var row = new SpecParameterRow();
        Parameters.Add(row);
        return row;
    }
}
