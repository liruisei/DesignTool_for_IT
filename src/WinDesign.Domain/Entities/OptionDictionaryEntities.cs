using WinDesign.Domain.Common;

namespace WinDesign.Domain.Entities;

/// <summary>
/// 通用选项字典：一个命名字典对应一组可选值，供规格书参数、材料表等单位/材质字段引用。
/// 规格书单选参数按「每个参数一份字典」自动创建，编码约定为 SPEC.{参数编码}。
/// </summary>
public class OptionDictionary : EntityBase
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }

    /// <summary>系统字典（如材料单位/材质）不允许删除或改编码。</summary>
    public bool IsSystem { get; set; }

    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }

    public ICollection<OptionDictionaryItem> Items { get; set; } =
        new List<OptionDictionaryItem>();

    public ICollection<SpecParameter> Parameters { get; set; } =
        new List<SpecParameter>();
}

/// <summary>字典值。数组顺序即下拉框顺序；同一字典内值不区分大小写唯一。</summary>
public class OptionDictionaryItem : EntityBase
{
    public Guid DictionaryId { get; set; }
    public OptionDictionary Dictionary { get; set; } = null!;
    public string Value { get; set; } = string.Empty;
    public int SortOrder { get; set; }
}
