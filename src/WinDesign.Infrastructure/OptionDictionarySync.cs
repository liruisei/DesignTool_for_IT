using Microsoft.EntityFrameworkCore;
using WinDesign.Contracts.SpecTemplates;
using WinDesign.Domain.Entities;

namespace WinDesign.Infrastructure;

/// <summary>
/// 选项字典与规格书参数的同步点。
/// 字典是唯一编辑来源；参数的 OptionsJson 是投影，供模板与历史客户端读取。
/// </summary>
public static class OptionDictionarySync
{
    /// <summary>按数组顺序重排字典值：复用同值行，删除多余行，新增缺失值。</summary>
    public static void ReplaceValues(
        WinDesignDbContext db,
        OptionDictionary dictionary,
        IEnumerable<string>? values)
    {
        var desired = (values ?? Array.Empty<string>())
            .Select(x => (x ?? string.Empty).Trim())
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var existing = dictionary.Items
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var matched = new HashSet<OptionDictionaryItem>();

        for (var index = 0; index < desired.Count; index++)
        {
            var value = desired[index];
            var item = existing.FirstOrDefault(x =>
                !matched.Contains(x) &&
                string.Equals(x.Value, value, StringComparison.OrdinalIgnoreCase));
            if (item is not null)
            {
                item.Value = value;
                item.SortOrder = index;
                matched.Add(item);
                continue;
            }

            var newItem = new OptionDictionaryItem
            {
                DictionaryId = dictionary.Id,
                Value = value,
                SortOrder = index
            };
            dictionary.Items.Add(newItem);
            // 显式 Add：带非空主键的新实体只挂导航集合时可能被判定为 Modified。
            db.OptionDictionaryItems.Add(newItem);
        }

        foreach (var item in existing.Where(x => !matched.Contains(x)))
        {
            dictionary.Items.Remove(item);
            db.OptionDictionaryItems.Remove(item);
        }
    }

    /// <summary>把字典值投影回引用它的规格书参数。</summary>
    public static async Task SyncSpecParametersAsync(
        WinDesignDbContext db,
        Guid dictionaryId,
        CancellationToken ct = default)
    {
        var values = await db.OptionDictionaryItems
            .AsNoTracking()
            .Where(x => x.DictionaryId == dictionaryId)
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Value)
            .Select(x => x.Value)
            .ToListAsync(ct);
        var optionsJson = SpecParameterOptions.Serialize(values);

        var parameters = await db.SpecParameters
            .Where(x => x.OptionDictionaryId == dictionaryId)
            .ToListAsync(ct);
        foreach (var parameter in parameters)
        {
            parameter.OptionsJson = optionsJson;
        }
    }

    /// <summary>读取指定编码的字典值（仅启用字典），供材料表等表单校验。</summary>
    public static async Task<IReadOnlyList<string>> GetValuesAsync(
        WinDesignDbContext db,
        string code,
        CancellationToken ct = default) =>
        await db.OptionDictionaryItems
            .AsNoTracking()
            .Where(x => x.Dictionary.Code == code && x.Dictionary.IsActive)
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Value)
            .Select(x => x.Value)
            .ToListAsync(ct);
}
