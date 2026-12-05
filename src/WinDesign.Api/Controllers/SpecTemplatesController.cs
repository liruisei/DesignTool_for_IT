using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WinDesign.Api.Common;
using WinDesign.Contracts.Common;
using WinDesign.Contracts.Dictionaries;
using WinDesign.Contracts.SpecTemplates;
using WinDesign.Domain;
using WinDesign.Domain.Entities;
using WinDesign.Infrastructure;

namespace WinDesign.Api.Controllers;

/// <summary>
/// 规格书模板：模板只编排参数（顺序、必填、默认值覆盖），不保存具体规格书。
/// 适用范围为「专业 + 设备类型」，两者都可为空表示通用。
/// </summary>
[Route("api/spec-templates")]
public sealed class SpecTemplatesController : ApiControllerBase
{
    private const string EquipmentTypeDictionaryCode = "EQUIPMENT_TYPE";

    private readonly WinDesignDbContext _db;

    public SpecTemplatesController(WinDesignDbContext db)
    {
        _db = db;
    }

    /// <summary>
    /// 管理端维护模板；设计端新建规格书时只读消费，因此读取对两种令牌开放，
    /// 但要求规格书查看权限（specs.read），写入仍只接受管理令牌。
    /// </summary>
    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.ClientAccess)]
    [RequirePermission("specs.read")]
    public async Task<ActionResult<IReadOnlyList<SpecTemplateDto>>> Get(
        [FromQuery] bool activeOnly = false,
        CancellationToken ct = default)
    {
        IQueryable<SpecTemplate> query = _db.SpecTemplates
            .AsNoTracking()
            .Include(x => x.Parameters)
                .ThenInclude(x => x.Parameter);
        if (activeOnly)
        {
            query = query.Where(x => x.IsActive);
        }

        var templates = await query
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Code)
            .ToListAsync(ct);
        var typeNames = await GetEquipmentTypeNamesAsync(ct);

        return Ok(templates
            .Select(x => ToDto(x, typeNames))
            .ToList());
    }

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.AdminClient)]
    [RequirePermission("spec-templates.create")]
    public async Task<ActionResult<SpecTemplateDto>> Create(
        [FromBody] SpecTemplateUpsertRequest request,
        CancellationToken ct)
    {
        var validation = await ValidateAsync(request, null, ct);
        if (validation.Error is not null)
        {
            return validation.Error;
        }

        var template = new SpecTemplate
        {
            Code = validation.Code,
            Name = validation.Name,
            Discipline = validation.Discipline,
            EquipmentTypeCode = validation.TypeCode,
            Version = request.Version,
            IsActive = request.IsActive,
            Description = Clean(request.Description),
            SortOrder = request.SortOrder
        };

        var order = 0;
        foreach (var item in validation.RequestedParameters)
        {
            template.Parameters.Add(new SpecTemplateParameter
            {
                ParameterId = item.ParameterId,
                Parameter = validation.ParameterLookup[item.ParameterId],
                IsRequired = item.IsRequired,
                AllowCustomValue = item.AllowCustomValue,
                DefaultValueOverride = Clean(item.DefaultValue),
                SortOrder = order++
            });
        }

        _db.SpecTemplates.Add(template);
        _db.AddAudit(CurrentUserId, CurrentUserName, "Create", "SpecTemplate",
            template.Id.ToString(), template.Code);
        await _db.SaveChangesAsync(ct);

        return Ok(ToDto(template, validation.TypeCode, validation.TypeName));
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AdminClient)]
    [RequirePermission("spec-templates.update")]
    public async Task<ActionResult<SpecTemplateDto>> Update(
        Guid id,
        [FromBody] SpecTemplateUpsertRequest request,
        CancellationToken ct)
    {
        var template = await _db.SpecTemplates
            .Include(x => x.Parameters)
                .ThenInclude(x => x.Parameter)
            .SingleOrDefaultAsync(x => x.Id == id, ct);
        if (template is null)
        {
            return NotFound(new ApiError("规格书模板不存在"));
        }

        var validation = await ValidateAsync(request, id, ct);
        if (validation.Error is not null)
        {
            return validation.Error;
        }

        template.Code = validation.Code;
        template.Name = validation.Name;
        template.Discipline = validation.Discipline;
        template.EquipmentTypeCode = validation.TypeCode;
        template.Version = request.Version;
        template.IsActive = request.IsActive;
        template.Description = Clean(request.Description);
        template.SortOrder = request.SortOrder;
        template.UpdatedAt = DateTime.UtcNow;

        // 原地对齐编排行：不整体删除重建，避免同一次 SaveChanges 内
        // 先插入后删除触发 (TemplateId, ParameterId) 唯一索引冲突。
        var existing = template.Parameters.ToDictionary(x => x.ParameterId);
        var requestedIds = validation.RequestedParameters
            .Select(x => x.ParameterId)
            .ToHashSet();

        foreach (var row in template.Parameters
                     .Where(x => !requestedIds.Contains(x.ParameterId))
                     .ToList())
        {
            template.Parameters.Remove(row);
        }

        var order = 0;
        foreach (var item in validation.RequestedParameters)
        {
            if (existing.TryGetValue(item.ParameterId, out var row))
            {
                row.IsRequired = item.IsRequired;
                row.AllowCustomValue = item.AllowCustomValue;
                row.DefaultValueOverride = Clean(item.DefaultValue);
                row.SortOrder = order++;
                continue;
            }

            var newRow = new SpecTemplateParameter
            {
                TemplateId = template.Id,
                ParameterId = item.ParameterId,
                Parameter = validation.ParameterLookup[item.ParameterId],
                IsRequired = item.IsRequired,
                AllowCustomValue = item.AllowCustomValue,
                DefaultValueOverride = Clean(item.DefaultValue),
                SortOrder = order++
            };
            template.Parameters.Add(newRow);
            // 显式 Add 确保新编排行以 Added 状态插入；只挂到已跟踪实体的导航集合时，
            // 带非空主键的新实体可能被判定为 Modified，导致 UPDATE 影响 0 行。
            _db.SpecTemplateParameters.Add(newRow);
        }

        _db.AddAudit(CurrentUserId, CurrentUserName, "Update", "SpecTemplate",
            template.Id.ToString(), template.Code);
        await _db.SaveChangesAsync(ct);

        return Ok(ToDto(template, validation.TypeCode, validation.TypeName));
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AdminClient)]
    [RequirePermission("spec-templates.delete")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var template = await _db.SpecTemplates
            .Include(x => x.Parameters)
            .SingleOrDefaultAsync(x => x.Id == id, ct);
        if (template is null)
        {
            return NotFound(new ApiError("规格书模板不存在"));
        }

        _db.SpecTemplateParameters.RemoveRange(template.Parameters);
        _db.SpecTemplates.Remove(template);
        _db.AddAudit(CurrentUserId, CurrentUserName, "Delete", "SpecTemplate",
            template.Id.ToString(), template.Code);
        await _db.SaveChangesAsync(ct);
        return NoContent();
    }

    private sealed record SpecTemplateValidation(
        ActionResult? Error,
        string Code,
        string Name,
        Discipline? Discipline,
        string? TypeCode,
        string? TypeName,
        IReadOnlyDictionary<Guid, SpecParameter> ParameterLookup,
        IReadOnlyList<SpecTemplateParameterUpsertRequest> RequestedParameters);

    /// <summary>
    /// 校验模板：编码/名称、专业与设备类型一致性、版本号、参数引用与默认值。
    /// 异步方法不能用 out 参数，因此把规范化结果与错误一起返回。
    /// </summary>
    private async Task<SpecTemplateValidation> ValidateAsync(
        SpecTemplateUpsertRequest request,
        Guid? excludeId,
        CancellationToken ct)
    {
        var code = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
        var name = (request.Name ?? string.Empty).Trim();
        Discipline? discipline = null;
        var typeCode = Clean(request.EquipmentTypeCode);
        string? typeName = null;
        IReadOnlyDictionary<Guid, SpecParameter> parameterLookup =
            new Dictionary<Guid, SpecParameter>();
        IReadOnlyList<SpecTemplateParameterUpsertRequest> requestedParameters =
            Array.Empty<SpecTemplateParameterUpsertRequest>();

        SpecTemplateValidation Fail(ActionResult error) => new(
            error, code, name, discipline, typeCode, typeName, parameterLookup, requestedParameters);

        if (code.Length == 0 || name.Length == 0)
        {
            return Fail(new BadRequestObjectResult(new ApiError("模板编码和名称不能为空")));
        }
        if (code.Length > 64)
        {
            return Fail(new BadRequestObjectResult(new ApiError("模板编码不能超过 64 个字符")));
        }
        if (name.Length > 200)
        {
            return Fail(new BadRequestObjectResult(new ApiError("模板名称不能超过 200 个字符")));
        }
        if (Clean(request.Description) is { Length: > 1000 })
        {
            return Fail(new BadRequestObjectResult(new ApiError("说明不能超过 1000 个字符")));
        }
        if (request.Version is < 1 or > 9999)
        {
            return Fail(new BadRequestObjectResult(new ApiError("版本号必须在 1 到 9999 之间")));
        }

        if (!string.IsNullOrWhiteSpace(request.Discipline))
        {
            if (!Enum.TryParse<Discipline>(request.Discipline.Trim(), true, out var parsed))
            {
                return Fail(new BadRequestObjectResult(new ApiError("专业无效")));
            }
            discipline = parsed;
        }

        // 设备类型可空；一旦指定，专业必须与类型定义的专业一致。
        if (typeCode is not null)
        {
            var type = await _db.DictionaryItems.AsNoTracking()
                .Include(x => x.Type)
                .FirstOrDefaultAsync(
                    x => x.Type.Code == EquipmentTypeDictionaryCode && x.Code == typeCode, ct);
            if (type is null)
            {
                return Fail(new BadRequestObjectResult(new ApiError("设备类型不存在")));
            }

            typeName = type.Name;
            var typeDiscipline = DictionaryItemExtras.GetDiscipline(type.ExtraJson);
            if (typeDiscipline is not null)
            {
                if (!Enum.TryParse<Discipline>(typeDiscipline, true, out var parsedTypeDiscipline))
                {
                    return Fail(new BadRequestObjectResult(new ApiError("设备类型的专业配置无效")));
                }
                if (discipline is null)
                {
                    discipline = parsedTypeDiscipline;
                }
                else if (discipline != parsedTypeDiscipline)
                {
                    return Fail(new BadRequestObjectResult(new ApiError("所选设备类型不属于该专业")));
                }
            }
        }

        if (await _db.SpecTemplates.AnyAsync(
                x => x.Code == code && (excludeId == null || x.Id != excludeId), ct))
        {
            return Fail(new ConflictObjectResult(new ApiError("模板编码已存在")));
        }

        requestedParameters = request.Parameters ?? Array.Empty<SpecTemplateParameterUpsertRequest>();
        var seen = new HashSet<Guid>();
        foreach (var item in requestedParameters)
        {
            if (item is null || item.ParameterId == Guid.Empty)
            {
                return Fail(new BadRequestObjectResult(new ApiError("参数行无效")));
            }
            if (!seen.Add(item.ParameterId))
            {
                return Fail(new BadRequestObjectResult(new ApiError("同一模板不能重复引用同一参数")));
            }
            if (Clean(item.DefaultValue) is { Length: > 500 })
            {
                return Fail(new BadRequestObjectResult(new ApiError("参数默认值不能超过 500 个字符")));
            }
        }

        if (seen.Count > 0)
        {
            var ids = seen.ToList();
            var definitions = await _db.SpecParameters
                .Where(x => ids.Contains(x.Id))
                .ToListAsync(ct);
            if (definitions.Count != seen.Count)
            {
                return Fail(new BadRequestObjectResult(new ApiError("存在无效的参数引用")));
            }

            parameterLookup = definitions.ToDictionary(x => x.Id);
            foreach (var item in requestedParameters)
            {
                var definition = parameterLookup[item.ParameterId];
                var defaultValue = Clean(item.DefaultValue);
                if (!item.AllowCustomValue &&
                    definition.ValueType == SpecParameterValueType.Option &&
                    defaultValue is not null &&
                    !SpecParameterOptions.Parse(definition.OptionsJson)
                        .Contains(defaultValue, StringComparer.OrdinalIgnoreCase))
                {
                    return Fail(new BadRequestObjectResult(
                        new ApiError($"参数「{definition.Name}」的默认值必须来自可选值")));
                }
            }
        }

        return new SpecTemplateValidation(
            null, code, name, discipline, typeCode, typeName, parameterLookup, requestedParameters);
    }

    private async Task<Dictionary<string, string>> GetEquipmentTypeNamesAsync(CancellationToken ct)
    {
        var items = await _db.DictionaryItems.AsNoTracking()
            .Where(x => x.Type.Code == EquipmentTypeDictionaryCode)
            .Select(x => new { x.Code, x.Name })
            .ToListAsync(ct);

        return items
            .GroupBy(x => x.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);
    }

    private static SpecTemplateDto ToDto(
        SpecTemplate template,
        Dictionary<string, string> typeNames) =>
        ToDto(
            template,
            template.EquipmentTypeCode,
            template.EquipmentTypeCode is { Length: > 0 } code
                ? typeNames.GetValueOrDefault(code)
                : null);

    private static SpecTemplateDto ToDto(
        SpecTemplate template,
        string? typeCode,
        string? typeName) => new()
    {
        Id = template.Id,
        Code = template.Code,
        Name = template.Name,
        Discipline = template.Discipline?.ToString(),
        DisciplineName = DisciplineDisplay(template.Discipline),
        EquipmentTypeCode = typeCode,
        EquipmentTypeName = typeName,
        Version = template.Version,
        IsActive = template.IsActive,
        Description = template.Description,
        SortOrder = template.SortOrder,
        Parameters = template.Parameters
            .OrderBy(x => x.SortOrder)
            .Select(x => new SpecTemplateParameterDto
            {
                Id = x.Id,
                ParameterId = x.ParameterId,
                ParameterCode = x.Parameter?.Code ?? string.Empty,
                ParameterName = x.Parameter?.Name ?? string.Empty,
                ValueType = x.Parameter?.ValueType.ToString() ?? SpecParameterValueTypes.Text,
                Unit = x.Parameter?.Unit,
                Options = SpecParameterOptions.Parse(x.Parameter?.OptionsJson),
                DefaultValueOverride = x.DefaultValueOverride,
                ParameterDefaultValue = x.Parameter?.DefaultValue,
                DefaultValue = string.IsNullOrWhiteSpace(x.DefaultValueOverride)
                    ? x.Parameter?.DefaultValue
                    : x.DefaultValueOverride,
                AllowCustomValue = x.AllowCustomValue,
                IsRequired = x.IsRequired,
                SortOrder = x.SortOrder
            })
            .ToList(),
        CreatedAt = template.CreatedAt,
        UpdatedAt = template.UpdatedAt
    };

    private static string? DisciplineDisplay(Discipline? discipline) => discipline switch
    {
        Discipline.Instrument => "仪表",
        Discipline.Telecom => "电信",
        Discipline.IT => "IT",
        _ => null
    };

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
