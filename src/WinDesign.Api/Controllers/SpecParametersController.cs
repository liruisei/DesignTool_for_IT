using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WinDesign.Api.Common;
using WinDesign.Contracts.Common;
using WinDesign.Contracts.OptionDictionaries;
using WinDesign.Contracts.SpecTemplates;
using WinDesign.Domain;
using WinDesign.Domain.Entities;
using WinDesign.Infrastructure;

namespace WinDesign.Api.Controllers;

/// <summary>
/// 规格书参数库：管理端维护全局参数定义，模板通过 ID 引用。
/// 单选参数的选项值来自通用字典（每个参数 1:1 自动创建），
/// OptionsJson 仅作为字典值的投影，供模板与历史客户端读取。
/// </summary>
[Route("api/spec-parameters")]
[Authorize(Policy = AuthorizationPolicies.AdminClient)]
public sealed class SpecParametersController : ApiControllerBase
{
    private readonly WinDesignDbContext _db;

    public SpecParametersController(WinDesignDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    [RequirePermission("spec-templates.read")]
    public async Task<ActionResult<IReadOnlyList<SpecParameterDefinitionDto>>> Get(
        [FromQuery] bool includeInactive = true,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        var query = _db.SpecParameters.AsNoTracking();
        if (!includeInactive)
        {
            query = query.Where(x => x.IsActive);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var keyword = search.Trim();
            query = query.Where(x => x.Code.Contains(keyword) ||
                                     x.Name.Contains(keyword) ||
                                     (x.Description != null && x.Description.Contains(keyword)));
        }

        var items = await query
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Code)
            .Select(x => new { Parameter = x, UsageCount = x.TemplateUsages.Count })
            .ToListAsync(ct);

        var dictionaryIds = items
            .Where(x => x.Parameter.OptionDictionaryId is not null)
            .Select(x => x.Parameter.OptionDictionaryId!.Value)
            .Distinct()
            .ToList();
        var dictionaryCodes = dictionaryIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.OptionDictionaries.AsNoTracking()
                .Where(x => dictionaryIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.Code, ct);

        return Ok(items
            .Select(x => ToDto(
                x.Parameter,
                x.UsageCount,
                x.Parameter.OptionDictionaryId is Guid id
                    ? dictionaryCodes.GetValueOrDefault(id)
                    : null))
            .ToList());
    }

    [HttpPost]
    [RequirePermission("spec-templates.create")]
    public async Task<ActionResult<SpecParameterDefinitionDto>> Create(
        [FromBody] SpecParameterUpsertRequest request,
        CancellationToken ct)
    {
        var error = Validate(request,
            out var code, out var name, out var valueType, out var defaultValue, out var description);
        if (error is not null)
        {
            return error;
        }

        if (await _db.SpecParameters.AnyAsync(x => x.Code == code, ct))
        {
            return Conflict(new ApiError("参数编码已存在"));
        }

        OptionDictionary? dictionary = null;
        IReadOnlyList<string> options = Array.Empty<string>();
        if (valueType == SpecParameterValueType.Option)
        {
            dictionary = await EnsureParameterDictionaryAsync(
                code, name, request.SortOrder, request.Options, ct);
            options = OrderedValues(dictionary);
            if (ValidateDefaultValue(defaultValue, options) is ActionResult invalidDefault)
            {
                return invalidDefault;
            }
        }

        var parameter = new SpecParameter
        {
            Code = code,
            Name = name,
            ValueType = valueType,
            Unit = Clean(request.Unit),
            OptionsJson = valueType == SpecParameterValueType.Option
                ? SpecParameterOptions.Serialize(options)
                : null,
            OptionDictionaryId = dictionary?.Id,
            DefaultValue = defaultValue,
            Description = description,
            SortOrder = request.SortOrder,
            IsActive = request.IsActive
        };
        _db.SpecParameters.Add(parameter);
        _db.AddAudit(CurrentUserId, CurrentUserName, "Create", "SpecParameter",
            parameter.Id.ToString(), parameter.Code);
        await _db.SaveChangesAsync(ct);

        return Ok(ToDto(parameter, 0, dictionary?.Code));
    }

    [HttpPut("{id:guid}")]
    [RequirePermission("spec-templates.update")]
    public async Task<ActionResult<SpecParameterDefinitionDto>> Update(
        Guid id,
        [FromBody] SpecParameterUpsertRequest request,
        CancellationToken ct)
    {
        var parameter = await _db.SpecParameters
            .Include(x => x.OptionDictionary)
                .ThenInclude(x => x!.Items)
            .SingleOrDefaultAsync(x => x.Id == id, ct);
        if (parameter is null)
        {
            return NotFound(new ApiError("参数不存在"));
        }

        var error = Validate(request,
            out var code, out var name, out var valueType, out var defaultValue, out var description);
        if (error is not null)
        {
            return error;
        }

        if (await _db.SpecParameters.AnyAsync(x => x.Code == code && x.Id != id, ct))
        {
            return Conflict(new ApiError("参数编码已存在"));
        }

        OptionDictionary? dictionary = null;
        OptionDictionary? orphanDictionary = null;
        IReadOnlyList<string> options = Array.Empty<string>();
        if (valueType == SpecParameterValueType.Option)
        {
            dictionary = parameter.OptionDictionary
                         ?? await EnsureParameterDictionaryAsync(
                             code, name, request.SortOrder, request.Options, ct);
            dictionary.Name = name;
            dictionary.SortOrder = request.SortOrder;
            dictionary.UpdatedAt = DateTime.UtcNow;
            if (request.Options is not null)
            {
                OptionDictionarySync.ReplaceValues(_db, dictionary, request.Options);
            }

            options = OrderedValues(dictionary);
            if (ValidateDefaultValue(defaultValue, options) is ActionResult invalidDefault)
            {
                return invalidDefault;
            }
        }
        else if (parameter.OptionDictionary is not null)
        {
            // 从单选改为其他类型：解除字典绑定，若无人引用则稍后删除自动字典。
            orphanDictionary = parameter.OptionDictionary;
            parameter.OptionDictionaryId = null;
            parameter.OptionDictionary = null;
        }

        parameter.Code = code;
        parameter.Name = name;
        parameter.ValueType = valueType;
        parameter.Unit = Clean(request.Unit);
        parameter.OptionsJson = valueType == SpecParameterValueType.Option
            ? SpecParameterOptions.Serialize(options)
            : null;
        parameter.OptionDictionaryId = dictionary?.Id;
        parameter.DefaultValue = defaultValue;
        parameter.Description = description;
        parameter.SortOrder = request.SortOrder;
        parameter.IsActive = request.IsActive;
        parameter.UpdatedAt = DateTime.UtcNow;

        _db.AddAudit(CurrentUserId, CurrentUserName, "Update", "SpecParameter",
            parameter.Id.ToString(), parameter.Code);
        await _db.SaveChangesAsync(ct);

        if (orphanDictionary is not null)
        {
            await DeleteAutoDictionaryIfUnusedAsync(orphanDictionary, ct);
        }

        var usageCount = await _db.SpecTemplateParameters.CountAsync(x => x.ParameterId == id, ct);
        return Ok(ToDto(parameter, usageCount, dictionary?.Code));
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission("spec-templates.delete")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var parameter = await _db.SpecParameters
            .Include(x => x.OptionDictionary)
                .ThenInclude(x => x!.Items)
            .SingleOrDefaultAsync(x => x.Id == id, ct);
        if (parameter is null)
        {
            return NotFound(new ApiError("参数不存在"));
        }

        var usageCount = await _db.SpecTemplateParameters.CountAsync(x => x.ParameterId == id, ct);
        if (usageCount > 0)
        {
            return BadRequest(new ApiError(
                $"参数「{parameter.Name}」已被 {usageCount} 个模板引用，不能删除。请先在模板中移除该参数。"));
        }

        var dictionary = parameter.OptionDictionary;
        _db.SpecParameters.Remove(parameter);
        _db.AddAudit(CurrentUserId, CurrentUserName, "Delete", "SpecParameter",
            parameter.Id.ToString(), parameter.Code);
        await _db.SaveChangesAsync(ct);

        if (dictionary is not null)
        {
            await DeleteAutoDictionaryIfUnusedAsync(dictionary, ct);
        }

        return NoContent();
    }

    /// <summary>按「SPEC.{参数编码}」找到或创建参数自己的字典；提交了可选值时整体替换。</summary>
    private async Task<OptionDictionary> EnsureParameterDictionaryAsync(
        string parameterCode,
        string parameterName,
        int sortOrder,
        IReadOnlyList<string>? values,
        CancellationToken ct)
    {
        var dictionaryCode = OptionDictionaryCodes.ForSpecParameter(parameterCode);
        var dictionary = await _db.OptionDictionaries
            .Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.Code == dictionaryCode, ct);

        if (dictionary is null)
        {
            dictionary = new OptionDictionary
            {
                Code = dictionaryCode,
                Name = parameterName,
                IsActive = true,
                SortOrder = sortOrder
            };
            _db.OptionDictionaries.Add(dictionary);
        }
        else
        {
            dictionary.Name = parameterName;
            dictionary.SortOrder = sortOrder;
            dictionary.UpdatedAt = DateTime.UtcNow;
        }

        if (values is not null)
        {
            OptionDictionarySync.ReplaceValues(_db, dictionary, values);
        }

        return dictionary;
    }

    /// <summary>解除绑定的自动字典若已无参数引用则删除；系统字典永不删除。</summary>
    private async Task DeleteAutoDictionaryIfUnusedAsync(OptionDictionary dictionary, CancellationToken ct)
    {
        if (dictionary.IsSystem)
        {
            return;
        }
        if (await _db.SpecParameters.AnyAsync(x => x.OptionDictionaryId == dictionary.Id, ct))
        {
            return;
        }

        var items = await _db.OptionDictionaryItems
            .Where(x => x.DictionaryId == dictionary.Id)
            .ToListAsync(ct);
        _db.OptionDictionaryItems.RemoveRange(items);
        _db.OptionDictionaries.Remove(dictionary);
        await _db.SaveChangesAsync(ct);
    }

    private static IReadOnlyList<string> OrderedValues(OptionDictionary dictionary) =>
        dictionary.Items
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Value, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Value)
            .ToList();

    private static ActionResult? ValidateDefaultValue(
        string? defaultValue,
        IReadOnlyList<string> options)
    {
        if (defaultValue is not null &&
            !options.Contains(defaultValue, StringComparer.OrdinalIgnoreCase))
        {
            return new BadRequestObjectResult(new ApiError(
                "默认值必须来自字典中的可选值；请先在「字典管理」中补充该值。"));
        }
        return null;
    }

    /// <summary>
    /// 校验参数基础字段。单选类型的可选值由字典管理，这里只校验字典值数量与长度上限；
    /// 空字典是允许的（参数保存后再去字典管理补充），因此不再要求至少一个可选值。
    /// </summary>
    private static ActionResult? Validate(
        SpecParameterUpsertRequest request,
        out string code,
        out string name,
        out SpecParameterValueType valueType,
        out string? defaultValue,
        out string? description)
    {
        code = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
        name = (request.Name ?? string.Empty).Trim();
        valueType = SpecParameterValueType.Text;
        defaultValue = Clean(request.DefaultValue);
        description = Clean(request.Description);

        if (code.Length == 0 || name.Length == 0)
        {
            return new BadRequestObjectResult(new ApiError("参数编码和名称不能为空"));
        }
        if (code.Length > 64)
        {
            return new BadRequestObjectResult(new ApiError("参数编码不能超过 64 个字符"));
        }
        if (name.Length > 200)
        {
            return new BadRequestObjectResult(new ApiError("参数名称不能超过 200 个字符"));
        }

        var matchedType = SpecParameterValueTypes.All.FirstOrDefault(x =>
            string.Equals(x.Code, request.ValueType, StringComparison.OrdinalIgnoreCase));
        if (matchedType is null)
        {
            return new BadRequestObjectResult(new ApiError("参数值类型无效"));
        }
        valueType = Enum.Parse<SpecParameterValueType>(matchedType.Code, ignoreCase: true);

        if (Clean(request.Unit) is { Length: > 32 })
        {
            return new BadRequestObjectResult(new ApiError("单位不能超过 32 个字符"));
        }
        if (description is { Length: > 500 })
        {
            return new BadRequestObjectResult(new ApiError("说明不能超过 500 个字符"));
        }
        if (defaultValue is { Length: > 500 })
        {
            return new BadRequestObjectResult(new ApiError("默认值不能超过 500 个字符"));
        }

        if (valueType == SpecParameterValueType.Option && request.Options is not null)
        {
            var rawOptions = request.Options;
            if (rawOptions.Count > SpecParameterOptions.MaxOptions)
            {
                return new BadRequestObjectResult(
                    new ApiError($"可选值不能超过 {SpecParameterOptions.MaxOptions} 个"));
            }
            if (rawOptions.Any(x =>
                    (x ?? string.Empty).Trim().Length > SpecParameterOptions.MaxOptionLength))
            {
                return new BadRequestObjectResult(
                    new ApiError($"单个可选值不能超过 {SpecParameterOptions.MaxOptionLength} 个字符"));
            }
        }

        return null;
    }

    private static SpecParameterDefinitionDto ToDto(
        SpecParameter parameter,
        int usageCount,
        string? optionDictionaryCode) => new()
    {
        Id = parameter.Id,
        Code = parameter.Code,
        Name = parameter.Name,
        ValueType = parameter.ValueType.ToString(),
        Unit = parameter.Unit,
        Options = SpecParameterOptions.Parse(parameter.OptionsJson),
        OptionDictionaryId = parameter.OptionDictionaryId,
        OptionDictionaryCode = optionDictionaryCode,
        DefaultValue = parameter.DefaultValue,
        Description = parameter.Description,
        SortOrder = parameter.SortOrder,
        IsActive = parameter.IsActive,
        UsageCount = usageCount,
        CreatedAt = parameter.CreatedAt,
        UpdatedAt = parameter.UpdatedAt
    };

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
