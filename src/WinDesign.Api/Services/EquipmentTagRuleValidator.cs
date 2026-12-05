using Microsoft.EntityFrameworkCore;
using WinDesign.Contracts.Numbering;
using WinDesign.Domain;
using WinDesign.Infrastructure;

namespace WinDesign.Api.Services;

/// <summary>
/// 按项目编号规定校验设备位号格式。
/// 自动来源（装置编号/类型/专业/区域）由服务端根据请求的 PBS/类型计算期望值，
/// Manual/Suffix/Sequence 从位号中拆段校验。
/// </summary>
public sealed class EquipmentTagRuleValidator
{
    private readonly WinDesignDbContext _db;

    public EquipmentTagRuleValidator(WinDesignDbContext db)
    {
        _db = db;
    }

    /// <summary>返回 null 表示通过；无编号规定/无段时跳过。</summary>
    public async Task<string?> ValidateAsync(
        Guid projectId,
        Guid plantId,
        Guid? pbsNodeId,
        string tagNo,
        string? typeCode,
        string discipline,
        CancellationToken ct)
    {
        var rule = await _db.NumberingRules.AsNoTracking()
            .Include(x => x.Segments)
            .SingleOrDefaultAsync(x => x.ProjectId == projectId, ct);
        if (rule is null || rule.Segments.Count == 0)
        {
            return null;
        }

        var nodes = await _db.PbsNodes.AsNoTracking()
            .Where(x => x.PlantId == plantId)
            .Select(x => new PbsNodeInfo(x.Id, x.ParentId, x.NodeType, x.Code))
            .ToListAsync(ct);
        var byId = nodes.ToDictionary(x => x.Id);
        var unitCode = ResolveAncestorCode(pbsNodeId, PbsNodeType.Unit, byId);
        var areaCode = ResolveAncestorCode(pbsNodeId, PbsNodeType.Area, byId);

        // 建筑物可空（设计端允许先建位号、行内再选建筑物）。没有 PBS 节点时，
        // 装置编号/区域段无法计算期望值，按 Manual 段验证长度和分隔符，不校验具体编码。
        var segments = rule.Segments
            .OrderBy(x => x.SortOrder)
            .Select(x => new NumberingSegmentDto(
                x.Id,
                x.SortOrder,
                pbsNodeId is null &&
                x.Source is NumberingFields.UnitCode or NumberingFields.Area
                    ? NumberingFields.Manual
                    : x.Source,
                x.Separator,
                x.Length,
                x.FixedText))
            .ToList();

        string? Expected(NumberingSegmentDto segment) => segment.Source switch
        {
            NumberingFields.UnitCode => unitCode,
            NumberingFields.EquipmentTypeCode => typeCode,
            NumberingFields.Discipline => discipline,
            NumberingFields.Area => areaCode,
            NumberingFields.FixedText => segment.FixedText,
            _ => null
        };

        return EquipmentTagFormat.Validate(tagNo, segments, Expected);
    }

    private static string? ResolveAncestorCode(
        Guid? nodeId,
        PbsNodeType nodeType,
        IReadOnlyDictionary<Guid, PbsNodeInfo> byId)
    {
        PbsNodeInfo? current = nodeId is Guid id && byId.TryGetValue(id, out var start)
            ? start
            : null;

        var visited = new HashSet<Guid>();
        while (current is not null && visited.Add(current.Id))
        {
            if (current.NodeType == nodeType)
            {
                return current.Code;
            }

            current = current.ParentId is Guid parentId && byId.TryGetValue(parentId, out var parent)
                ? parent
                : null;
        }

        return null;
    }

    private sealed record PbsNodeInfo(Guid Id, Guid? ParentId, PbsNodeType NodeType, string Code);
}
