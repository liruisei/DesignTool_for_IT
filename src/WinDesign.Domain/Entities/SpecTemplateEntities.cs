using WinDesign.Domain.Common;

namespace WinDesign.Domain.Entities;

/// <summary>
/// 规格书参数定义（工厂级共享参数库）。模板引用这里的定义，
/// 只覆盖是否必填与默认值，避免同一参数在多份模板中重复维护。
/// </summary>
public class SpecParameter : EntityBase
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public SpecParameterValueType ValueType { get; set; } = SpecParameterValueType.Text;
    public string? Unit { get; set; }

    /// <summary>
    /// Option 类型的可选值投影，JSON 字符串数组。字典是唯一编辑来源，
    /// 这里由服务端在字典变更时同步，供模板与历史客户端读取。
    /// </summary>
    public string? OptionsJson { get; set; }

    /// <summary>Option 类型引用的选项字典；非 Option 类型为 null。每个参数独占一份字典。</summary>
    public Guid? OptionDictionaryId { get; set; }
    public OptionDictionary? OptionDictionary { get; set; }

    public string? DefaultValue { get; set; }
    public string? Description { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<SpecTemplateParameter> TemplateUsages { get; set; } =
        new List<SpecTemplateParameter>();
}

/// <summary>
/// 规格书模板。Discipline / EquipmentTypeCode 为空表示该维度不限，
/// 两者都为空即通用模板。模板只定义参数编排，不存具体规格书。
/// </summary>
public class SpecTemplate : EntityBase
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public Discipline? Discipline { get; set; }

    /// <summary>设备类型编码（编码定义 → EQUIPMENT_TYPE）；为空表示不限设备类型。</summary>
    public string? EquipmentTypeCode { get; set; }

    public int Version { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public string? Description { get; set; }
    public int SortOrder { get; set; }

    public ICollection<SpecTemplateParameter> Parameters { get; set; } =
        new List<SpecTemplateParameter>();
}

/// <summary>
/// 模板—参数编排行：决定参数在模板中的顺序、是否必填与默认值覆盖。
/// 同一模板内不允许重复引用同一参数。
/// </summary>
public class SpecTemplateParameter : EntityBase
{
    public Guid TemplateId { get; set; }
    public SpecTemplate Template { get; set; } = null!;

    public Guid ParameterId { get; set; }
    public SpecParameter Parameter { get; set; } = null!;

    public bool IsRequired { get; set; }

    /// <summary>
    /// 是否允许填写字典外的自定义值。false = 只能选字典值；
    /// true = 字典值作为下拉建议，也可手输。参数没有字典时该开关无意义。
    /// </summary>
    public bool AllowCustomValue { get; set; }

    /// <summary>覆盖参数库默认值；为空时使用参数库默认值。</summary>
    public string? DefaultValueOverride { get; set; }

    public int SortOrder { get; set; }
}
