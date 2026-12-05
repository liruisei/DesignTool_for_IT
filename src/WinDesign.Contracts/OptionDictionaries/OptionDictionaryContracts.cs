namespace WinDesign.Contracts.OptionDictionaries;

/// <summary>字典值。数组顺序即下拉显示顺序。</summary>
public sealed record OptionDictionaryItemDto
{
    public Guid Id { get; init; }
    public string Value { get; init; } = string.Empty;
    public int SortOrder { get; init; }
}

/// <summary>通用选项字典。UsageCount 为引用它的规格书参数数量。</summary>
public sealed record OptionDictionaryDto
{
    public Guid Id { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public bool IsSystem { get; init; }
    public bool IsActive { get; init; }
    public int SortOrder { get; init; }
    public int UsageCount { get; init; }
    public IReadOnlyList<OptionDictionaryItemDto> Items { get; init; } =
        Array.Empty<OptionDictionaryItemDto>();
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }

    public string UsageText => UsageCount > 0 ? $"被 {UsageCount} 个参数引用" : "未被引用";
}

/// <summary>
/// 新建/编辑字典。Values 按数组顺序保存；更新时忽略 Code（编码创建后不可改）。
/// </summary>
public sealed record OptionDictionaryUpsertRequest
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public bool IsActive { get; init; } = true;
    public int SortOrder { get; init; }
    public IReadOnlyList<string>? Values { get; init; }
}

/// <summary>材料表使用的系统字典编码。</summary>
public static class OptionDictionaryCodes
{
    public const string MaterialUnit = "MATERIAL_ITEM.UNIT";
    public const string MaterialMaterial = "MATERIAL_ITEM.MATERIAL";

    /// <summary>规格书参数字典编码约定。</summary>
    public static string ForSpecParameter(string parameterCode) =>
        "SPEC." + parameterCode.Trim().ToUpperInvariant();
}
