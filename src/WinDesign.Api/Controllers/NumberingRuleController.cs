using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WinDesign.Api.Common;
using WinDesign.Contracts.Common;
using WinDesign.Contracts.Numbering;
using WinDesign.Domain.Entities;
using WinDesign.Infrastructure;

namespace WinDesign.Api.Controllers;

/// <summary>
/// 项目级设备位号编号规定：管理员为每个项目定义由哪些有序段组成，
/// 设计端按同一份规则拼装/解析位号。
/// </summary>
[Route("api")]
public sealed class NumberingRuleController : ApiControllerBase
{
    private readonly WinDesignDbContext _db;

    public NumberingRuleController(WinDesignDbContext db)
    {
        _db = db;
    }

    /// <summary>管理端可读任意项目；设计端只能读当前工作区项目。</summary>
    [HttpGet("projects/{projectId:guid}/numbering-rule")]
    [Authorize(Policy = AuthorizationPolicies.ClientAccess)]
    public async Task<ActionResult<NumberingRuleDto>> Get(Guid projectId, CancellationToken ct)
    {
        if (!IsManagementMode && CurrentProjectId != projectId)
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                new ApiError("只能读取当前工作区项目的编号规定"));
        }
        if (!await _db.Projects.AnyAsync(x => x.Id == projectId, ct))
        {
            return NotFound(new ApiError("项目不存在"));
        }

        var rule = await _db.NumberingRules.AsNoTracking()
            .Include(x => x.Segments)
            .SingleOrDefaultAsync(x => x.ProjectId == projectId, ct);

        return Ok(rule is null
            ? new NumberingRuleDto(
                Guid.Empty,
                projectId,
                EquipmentTagFormat.CreateDefaultSegments())
            : ToDto(rule));
    }

    [HttpPut("projects/{projectId:guid}/numbering-rule")]
    [Authorize(Policy = AuthorizationPolicies.AdminClient)]
    [RequirePermission("numbering.update")]
    public async Task<ActionResult<NumberingRuleDto>> Save(
        Guid projectId,
        [FromBody] UpsertNumberingRuleRequest request,
        CancellationToken ct)
    {
        if (!await _db.Projects.AnyAsync(x => x.Id == projectId, ct))
        {
            return NotFound(new ApiError("项目不存在"));
        }

        var segments = (request.Segments ?? Array.Empty<UpsertNumberingSegmentRequest>())
            .Select((segment, index) => new NumberingSegmentDto(
                segment.Id ?? Guid.Empty,
                index + 1,
                Clean(segment.Source),
                Clean(segment.Separator),
                segment.Length,
                segment.Source == NumberingFields.FixedText
                    ? Clean(segment.FixedText)
                    : null))
            .ToList();

        var ruleError = EquipmentTagFormat.ValidateRule(segments);
        if (ruleError is not null)
        {
            return BadRequest(new ApiError(ruleError));
        }

        var rule = await _db.NumberingRules
            .Include(x => x.Segments)
            .SingleOrDefaultAsync(x => x.ProjectId == projectId, ct);
        if (rule is null)
        {
            rule = new NumberingRule { ProjectId = projectId };
            _db.NumberingRules.Add(rule);
        }
        else
        {
            _db.NumberingRuleSegments.RemoveRange(rule.Segments);
            rule.Segments.Clear();
        }

        var order = 1;
        foreach (var segment in segments)
        {
            _db.NumberingRuleSegments.Add(new NumberingRuleSegment
            {
                RuleId = rule.Id,
                SortOrder = order++,
                Source = segment.Source,
                Separator = segment.Separator,
                Length = segment.Length,
                FixedText = segment.Source == NumberingFields.FixedText
                    ? segment.FixedText
                    : null
            });
        }

        rule.UpdatedAt = DateTime.UtcNow;

        _db.AddAudit(CurrentUserId, CurrentUserName, "Update", "NumberingRule",
            rule.Id.ToString(), "项目编号规定 " + projectId);
        await _db.SaveChangesAsync(ct);

        var saved = await _db.NumberingRules.AsNoTracking()
            .Include(x => x.Segments)
            .SingleAsync(x => x.Id == rule.Id, ct);
        return Ok(ToDto(saved));
    }

    private static NumberingRuleDto ToDto(NumberingRule rule) => new(
        rule.Id,
        rule.ProjectId,
        rule.Segments
            .OrderBy(x => x.SortOrder)
            .Select(x => new NumberingSegmentDto(
                x.Id,
                x.SortOrder,
                x.Source,
                x.Separator,
                x.Length,
                x.FixedText))
            .ToList());

    private static string Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
}
