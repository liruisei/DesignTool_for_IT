using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WinDesign.Api.Common;
using WinDesign.Contracts.Common;
using WinDesign.Contracts.OptionDictionaries;
using WinDesign.Domain.Entities;
using WinDesign.Infrastructure;

namespace WinDesign.Api.Controllers;

/// <summary>
/// 通用选项字典。管理端维护，设计端与系统表单只读消费；
/// 规格书单选参数按 1:1 自动拥有一个字典，字典值变更会同步参数的 OptionsJson 投影。
/// </summary>
[Route("api/option-dictionaries")]
public sealed class OptionDictionariesController : ApiControllerBase
{
    private readonly WinDesignDbContext _db;

    public OptionDictionariesController(WinDesignDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.ClientAccess)]
    public async Task<ActionResult<IReadOnlyList<OptionDictionaryDto>>> Get(
        [FromQuery] bool activeOnly = false,
        CancellationToken ct = default)
    {
        IQueryable<OptionDictionary> query = _db.OptionDictionaries
            .AsNoTracking()
            .Include(x => x.Items);
        if (activeOnly)
        {
            query = query.Where(x => x.IsActive);
        }

        var dictionaries = await query
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Code)
            .ToListAsync(ct);
        var usage = await _db.SpecParameters
            .Where(x => x.OptionDictionaryId != null)
            .GroupBy(x => x.OptionDictionaryId!.Value)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.Count, ct);

        return Ok(dictionaries
            .Select(x => ToDto(x, usage.GetValueOrDefault(x.Id)))
            .ToList());
    }

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.AdminClient)]
    [RequirePermission("option-dictionaries.create")]
    public async Task<ActionResult<OptionDictionaryDto>> Create(
        [FromBody] OptionDictionaryUpsertRequest request,
        CancellationToken ct)
    {
        var error = Normalize(request, requireCode: true,
            out var code, out var name, out var description, out var values);
        if (error is not null)
        {
            return error;
        }

        if (await _db.OptionDictionaries.AnyAsync(x => x.Code == code, ct))
        {
            return Conflict(new ApiError("字典编码已存在"));
        }

        var dictionary = new OptionDictionary
        {
            Code = code,
            Name = name,
            Description = description,
            IsActive = request.IsActive,
            SortOrder = request.SortOrder
        };
        _db.OptionDictionaries.Add(dictionary);
        OptionDictionarySync.ReplaceValues(_db, dictionary, values);
        _db.AddAudit(CurrentUserId, CurrentUserName, "Create", "OptionDictionary",
            dictionary.Id.ToString(), dictionary.Code);
        await _db.SaveChangesAsync(ct);

        return Ok(ToDto(dictionary, 0));
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AdminClient)]
    [RequirePermission("option-dictionaries.update")]
    public async Task<ActionResult<OptionDictionaryDto>> Update(
        Guid id,
        [FromBody] OptionDictionaryUpsertRequest request,
        CancellationToken ct)
    {
        var dictionary = await _db.OptionDictionaries
            .Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.Id == id, ct);
        if (dictionary is null)
        {
            return NotFound(new ApiError("字典不存在"));
        }

        var error = Normalize(request, requireCode: false,
            out _, out var name, out var description, out var values);
        if (error is not null)
        {
            return error;
        }
        if (dictionary.IsSystem && values.Count == 0)
        {
            return BadRequest(new ApiError("系统字典至少需要一个值"));
        }

        dictionary.Name = name;
        dictionary.Description = description;
        dictionary.IsActive = request.IsActive;
        dictionary.SortOrder = request.SortOrder;
        dictionary.UpdatedAt = DateTime.UtcNow;
        OptionDictionarySync.ReplaceValues(_db, dictionary, values);

        _db.AddAudit(CurrentUserId, CurrentUserName, "Update", "OptionDictionary",
            dictionary.Id.ToString(), dictionary.Code);
        await _db.SaveChangesAsync(ct);

        // 字典是规格书可选值的唯一编辑来源，保存后刷新参数的 OptionsJson 投影。
        await OptionDictionarySync.SyncSpecParametersAsync(_db, dictionary.Id, ct);
        await _db.SaveChangesAsync(ct);

        var usageCount = await _db.SpecParameters
            .CountAsync(x => x.OptionDictionaryId == dictionary.Id, ct);
        return Ok(ToDto(dictionary, usageCount));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AdminClient)]
    [RequirePermission("option-dictionaries.delete")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var dictionary = await _db.OptionDictionaries
            .Include(x => x.Items)
            .SingleOrDefaultAsync(x => x.Id == id, ct);
        if (dictionary is null)
        {
            return NotFound(new ApiError("字典不存在"));
        }
        if (dictionary.IsSystem)
        {
            return BadRequest(new ApiError("系统字典不能删除"));
        }

        var usageCount = await _db.SpecParameters
            .CountAsync(x => x.OptionDictionaryId == id, ct);
        if (usageCount > 0)
        {
            return BadRequest(new ApiError(
                $"字典「{dictionary.Name}」被 {usageCount} 个规格书参数引用，不能删除。"));
        }

        _db.OptionDictionaryItems.RemoveRange(dictionary.Items);
        _db.OptionDictionaries.Remove(dictionary);
        _db.AddAudit(CurrentUserId, CurrentUserName, "Delete", "OptionDictionary",
            dictionary.Id.ToString(), dictionary.Code);
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    private static ActionResult? Normalize(
        OptionDictionaryUpsertRequest request,
        bool requireCode,
        out string code,
        out string name,
        out string? description,
        out IReadOnlyList<string> values)
    {
        code = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
        name = (request.Name ?? string.Empty).Trim();
        description = Clean(request.Description);
        values = Array.Empty<string>();

        if (requireCode && code.Length == 0)
        {
            return new BadRequestObjectResult(new ApiError("字典编码不能为空"));
        }
        if (code.Length > 128)
        {
            return new BadRequestObjectResult(new ApiError("字典编码不能超过 128 个字符"));
        }
        if (name.Length == 0)
        {
            return new BadRequestObjectResult(new ApiError("字典名称不能为空"));
        }
        if (name.Length > 200)
        {
            return new BadRequestObjectResult(new ApiError("字典名称不能超过 200 个字符"));
        }
        if (description is { Length: > 500 })
        {
            return new BadRequestObjectResult(new ApiError("说明不能超过 500 个字符"));
        }

        var raw = request.Values ?? Array.Empty<string>();
        if (raw.Count > 500)
        {
            return new BadRequestObjectResult(new ApiError("字典值不能超过 500 个"));
        }
        var cleaned = new List<string>();
        foreach (var item in raw)
        {
            var value = (item ?? string.Empty).Trim();
            if (value.Length == 0)
            {
                continue;
            }
            if (value.Length > 200)
            {
                return new BadRequestObjectResult(new ApiError("单个字典值不能超过 200 个字符"));
            }
            if (!cleaned.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                cleaned.Add(value);
            }
        }

        values = cleaned;
        return null;
    }

    private static OptionDictionaryDto ToDto(OptionDictionary dictionary, int usageCount) => new()
    {
        Id = dictionary.Id,
        Code = dictionary.Code,
        Name = dictionary.Name,
        Description = dictionary.Description,
        IsSystem = dictionary.IsSystem,
        IsActive = dictionary.IsActive,
        SortOrder = dictionary.SortOrder,
        UsageCount = usageCount,
        Items = dictionary.Items
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .Select(x => new OptionDictionaryItemDto
            {
                Id = x.Id,
                Value = x.Value,
                SortOrder = x.SortOrder
            })
            .ToList(),
        CreatedAt = dictionary.CreatedAt,
        UpdatedAt = dictionary.UpdatedAt
    };

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
