using System.Text.Encodings.Web;
using System.Text.Json;

namespace WinDesign.Contracts.SpecTemplates;

/// <summary>参数值类型下拉项。存储与接口边界都用字符串码，避免枚举序列化方言差异。</summary>
public sealed record SpecParameterValueTypeDto(string Code, string Name);

/// <summary>
/// 规格书参数值类型目录：Text / Number / Boolean / Option。
/// Number 与 Boolean 只是编辑提示，不强制解析；Option 必须落在可选值范围内。
/// </summary>
public static class SpecParameterValueTypes
{
    public const string Text = "Text";
    public const string Number = "Number";
    public const string Boolean = "Boolean";
    public const string Option = "Option";

    public static IReadOnlyList<SpecParameterValueTypeDto> All { get; } = new[]
    {
        new SpecParameterValueTypeDto(Text, "文本"),
        new SpecParameterValueTypeDto(Number, "数值"),
        new SpecParameterValueTypeDto(Boolean, "布尔（是 / 否）"),
        new SpecParameterValueTypeDto(Option, "单选（从可选值中选择）")
    };

    public static bool IsValid(string? code) =>
        All.Any(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase));

    public static string Display(string? code) =>
        All.FirstOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase))?.Name
        ?? code
        ?? string.Empty;
}

/// <summary>
/// 参数可选值与 OptionsJson 之间的唯一转换点。
/// 读取容错（坏 JSON / 非字符串 / 重复项一律跳过），写入前去空、去重、按输入顺序保存。
/// </summary>
public static class SpecParameterOptions
{
    public const int MaxOptions = 100;
    public const int MaxOptionLength = 200;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        // 中文选项不转义为 \uXXXX，便于人工核对。
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static IReadOnlyList<string> Parse(string? optionsJson)
    {
        if (string.IsNullOrWhiteSpace(optionsJson))
        {
            return Array.Empty<string>();
        }

        try
        {
            using var document = JsonDocument.Parse(optionsJson);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<string>();
            }

            var result = new List<string>();
            foreach (var element in document.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var value = (element.GetString() ?? string.Empty).Trim();
                if (value.Length == 0 ||
                    result.Contains(value, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                result.Add(value);
            }

            return result;
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }
    }

    public static string? Serialize(IEnumerable<string>? options)
    {
        if (options is null)
        {
            return null;
        }

        var cleaned = new List<string>();
        foreach (var raw in options)
        {
            var value = (raw ?? string.Empty).Trim();
            if (value.Length == 0 ||
                cleaned.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            cleaned.Add(value);
        }

        return cleaned.Count == 0 ? null : JsonSerializer.Serialize(cleaned, SerializerOptions);
    }
}

/// <summary>规格书参数定义（工厂级共享参数库）。UsageCount 为引用它的模板数量。</summary>
public sealed record SpecParameterDefinitionDto
{
    public Guid Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string ValueType { get; init; } = SpecParameterValueTypes.Text;
    public string? Unit { get; init; }
    public IReadOnlyList<string> Options { get; init; } = Array.Empty<string>();
    public string? DefaultValue { get; init; }
    public string? Description { get; init; }
    public int SortOrder { get; init; }
    public bool IsActive { get; init; }
    public int UsageCount { get; init; }

    /// <summary>单选类型引用的选项字典；非单选类型为 null。</summary>
    public Guid? OptionDictionaryId { get; init; }
    public string? OptionDictionaryCode { get; init; }

    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }

    /// <summary>值类型的显示名，管理端列表直接绑定。</summary>
    public string TypeText => SpecParameterValueTypes.Display(ValueType);

    public string UsageText => UsageCount > 0 ? $"被 {UsageCount} 个模板引用" : "未被引用";
}

public sealed record SpecParameterUpsertRequest
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string ValueType { get; init; } = SpecParameterValueTypes.Text;
    public string? Unit { get; init; }
    public IReadOnlyList<string>? Options { get; init; }
    public string? DefaultValue { get; init; }
    public string? Description { get; init; }
    public int SortOrder { get; init; }
    public bool IsActive { get; init; } = true;
}

/// <summary>模板中的参数编排行。顺序由请求数组顺序决定，服务端统一重排为 0..n-1。</summary>
public sealed record SpecTemplateParameterUpsertRequest
{
    public Guid ParameterId { get; init; }
    public bool IsRequired { get; init; }

    /// <summary>false = 只能选字典值；true = 字典值作建议且允许手输自定义值。</summary>
    public bool AllowCustomValue { get; init; }

    /// <summary>覆盖参数库默认值；留空表示继承参数库默认值。</summary>
    public string? DefaultValue { get; init; }
}

public sealed record SpecTemplateUpsertRequest
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;

    /// <summary>Instrument / Telecom / IT；为空表示不限专业。</summary>
    public string? Discipline { get; init; }

    /// <summary>设备类型编码（EQUIPMENT_TYPE）；为空表示不限设备类型。</summary>
    public string? EquipmentTypeCode { get; init; }

    public int Version { get; init; } = 1;
    public bool IsActive { get; init; } = true;
    public string? Description { get; init; }
    public int SortOrder { get; init; }
    public IReadOnlyList<SpecTemplateParameterUpsertRequest>? Parameters { get; init; }
}

/// <summary>模板参数展示行：并入参数库的名称、类型、单位、可选值，减少客户端二次查询。</summary>
public sealed record SpecTemplateParameterDto
{
    public Guid Id { get; init; }
    public Guid ParameterId { get; init; }
    public string ParameterCode { get; init; } = string.Empty;
    public string ParameterName { get; init; } = string.Empty;
    public string ValueType { get; init; } = SpecParameterValueTypes.Text;
    public string? Unit { get; init; }
    public IReadOnlyList<string> Options { get; init; } = Array.Empty<string>();

    /// <summary>生效默认值：模板覆盖值优先，否则取参数库默认值。</summary>
    public string? DefaultValue { get; init; }

    /// <summary>参数库默认值，编辑时用于提示「继承自参数库」的取值。</summary>
    public string? ParameterDefaultValue { get; init; }

    public string? DefaultValueOverride { get; init; }
    public bool AllowCustomValue { get; init; }
    public bool IsRequired { get; init; }
    public int SortOrder { get; init; }
}

/// <summary>
/// 设计端模板匹配：只返回适用于该设备的模板，并按「专业 + 设备类型」的精确程度排序。
/// 顺序为：精确匹配（专业+类型）→ 仅专业 → 仅类型 → 通用；同级别按模板排序与编码。
/// </summary>
public static class SpecTemplateMatcher
{
    public static IReadOnlyList<SpecTemplateDto> Match(
        IEnumerable<SpecTemplateDto> templates,
        string? discipline,
        string? equipmentTypeCode)
    {
        return templates
            .Select(template => (Template: template, Rank: Rank(template, discipline, equipmentTypeCode)))
            .Where(x => x.Rank >= 0)
            .OrderBy(x => x.Rank)
            .ThenBy(x => x.Template.SortOrder)
            .ThenBy(x => x.Template.Code, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Template)
            .ToList();
    }

    /// <summary>0=专业+类型精确，1=仅专业，2=仅类型，3=通用；-1=不适用于该设备。</summary>
    public static int Rank(
        SpecTemplateDto template,
        string? discipline,
        string? equipmentTypeCode)
    {
        var hasDiscipline = !string.IsNullOrWhiteSpace(template.Discipline);
        var hasType = !string.IsNullOrWhiteSpace(template.EquipmentTypeCode);

        if (hasDiscipline &&
            !string.Equals(template.Discipline, discipline, StringComparison.OrdinalIgnoreCase))
        {
            return -1;
        }
        if (hasType &&
            !string.Equals(template.EquipmentTypeCode, equipmentTypeCode,
                StringComparison.OrdinalIgnoreCase))
        {
            return -1;
        }

        return (hasDiscipline, hasType) switch
        {
            (true, true) => 0,
            (true, false) => 1,
            (false, true) => 2,
            _ => 3
        };
    }
}

public sealed record SpecTemplateDto
{
    public Guid Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? Discipline { get; init; }
    public string? DisciplineName { get; init; }
    public string? EquipmentTypeCode { get; init; }
    public string? EquipmentTypeName { get; init; }
    public int Version { get; init; }
    public bool IsActive { get; init; }
    public string? Description { get; init; }
    public int SortOrder { get; init; }
    public IReadOnlyList<SpecTemplateParameterDto> Parameters { get; init; } =
        Array.Empty<SpecTemplateParameterDto>();
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }

    /// <summary>列表副标题：专业 · 设备类型（未限制时显示「不限」）。</summary>
    public string ScopeText
    {
        get
        {
            var discipline = string.IsNullOrWhiteSpace(DisciplineName) ? "不限专业" : DisciplineName;
            var type = string.IsNullOrWhiteSpace(EquipmentTypeCode) ? "不限设备类型" : EquipmentTypeCode;
            return discipline + " · " + type;
        }
    }

    public string VersionText => "v" + Version;
}
