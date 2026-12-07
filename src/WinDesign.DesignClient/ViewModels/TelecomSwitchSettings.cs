using CommunityToolkit.Mvvm.ComponentModel;
using WinDesign.Contracts.Telecom;

namespace WinDesign.DesignClient.ViewModels;

/// <summary>
/// 交换机计算的共享参数。选型不再由用户指定：系统按样本库中的可用端口自动组合。
/// 可用率由「信息设计」页调整，「索引设计」页只读展示。
/// </summary>
public sealed partial class TelecomSwitchSettings : ObservableObject
{
    [ObservableProperty]
    private double utilizationPercent = 80;
}

/// <summary>按建筑物汇总的交换机台数（由建筑物 + 楼层的计算结果相加得到）。</summary>
public sealed record BuildingSwitchRow(
    string Building,
    int DataPointCount,
    int ApCount,
    int AccessSwitchCount,
    int PoeSwitchCount)
{
    /// <summary>建筑物 PBS 节点 Id；用于扣除归属于该建筑的已建交换机。</summary>
    public Guid PbsNodeId { get; init; }

    /// <summary>接入交换机剩余 = 该楼计算台数 − 该楼已建台数，可为负数（冗余）。</summary>
    public int AccessSwitchRemaining { get; init; }

    /// <summary>PoE 交换机剩余 = 该楼计算台数 − 该楼已建台数，可为负数（冗余）。</summary>
    public int PoeSwitchRemaining { get; init; }
}

/// <summary>某一类交换机的一种型号与台数，例如 SW-48A × 2。</summary>
public sealed record SwitchMixItem(SwitchModelDto Model, int Count);

/// <summary>
/// 某个计算单元（建筑物 + 楼层）的交换机选型结果。
/// Items 按端口数从大到小排列；没有可用样本时为空组合。
/// </summary>
public sealed record SwitchMix(IReadOnlyList<SwitchMixItem> Items)
{
    public static SwitchMix Empty { get; } = new(Array.Empty<SwitchMixItem>());

    public int Count => Items.Sum(x => x.Count);

    public bool IsEmpty => Count == 0;

    /// <summary>型号组合文本，例如「SW-48A×2 + SW-24A×1」。</summary>
    public string Summary => string.Join(" + ", Items.Select(x => $"{x.Model.Code}×{x.Count}"));

    /// <summary>表格展示文本，例如「2 台 · SW-48A×2」；没有交换机时显示占位符。</summary>
    public string Display => Count == 0 ? "—" : $"{Count} 台 · {Summary}";
}

/// <summary>按「建筑物 + 楼层」计算的交换机台数；交换机台数与型号组合都在这里给出。</summary>
public sealed record FloorSwitchRow(
    string Building,
    string Floor,
    int DataPointCount,
    int ApCount,
    SwitchMix Access,
    SwitchMix Poe)
{
    /// <summary>建筑物 PBS 节点 Id；用于按建筑物汇总和扣除已建交换机。</summary>
    public Guid PbsNodeId { get; init; }

    public int AccessSwitchCount => Access.Count;

    public int PoeSwitchCount => Poe.Count;

    public string AccessSwitchDisplay => Access.Display;

    public string PoeSwitchDisplay => Poe.Display;
}

/// <summary>
/// 交换机台数计算：以「建筑物 + 楼层」为计算单元，按样本库中的端口数自动组合型号。
/// 优化原则：先让交换机台数最少，再让选出的组合的可用容量尽量贴近实际点数，
/// 避免出现「26 个点却配 1 台 24 口」或「几个点也配一台 48 口」的浪费。
/// 信息设计与索引设计共用同一套算法，保证两个页面数字一致。
/// </summary>
public static class TelecomSwitchCalculator
{
    /// <summary>按可用端口数向上取整；电话点不参与计算。</summary>
    public static int Count(int pointCount, int ports, double utilizationPercent)
    {
        if (pointCount <= 0 || ports <= 0 || utilizationPercent <= 0)
        {
            return 0;
        }

        var usablePorts = ports * utilizationPercent / 100.0;
        return (int)Math.Ceiling(pointCount / usablePorts);
    }

    /// <summary>
    /// 为单个计算单元选出交换机型号组合。
    /// 先求最少台数 k（每台最多提供 最大端口数 × 可用率），
    /// 再在固定 k 台的前提下，把「相对最大端口数的容量缺口」尽量用满，
    /// 使可用总容量最接近点数，从而避免不必要的端口和费用浪费。
    /// </summary>
    public static SwitchMix Optimize(
        int pointCount,
        IEnumerable<SwitchModelDto> candidates,
        double utilizationPercent)
    {
        if (pointCount <= 0 || utilizationPercent <= 0)
        {
            return SwitchMix.Empty;
        }

        var options = Normalize(candidates);
        if (options.Count == 0)
        {
            return SwitchMix.Empty;
        }

        var utilization = Math.Clamp(utilizationPercent, 1, 100);
        var maxPorts = options[0].ElectricalPorts;

        // 容量统一用「端口 × 0.1%」为单位：端口×util10。
        // 点数需求为 pointCount×1000；最大端口全配时的总容量为 count×maxPorts×util10。
        var util10 = (int)Math.Round(utilization * 10);
        var requiredUnits = pointCount * 1000L;

        // 最少台数：ceil(点数 ÷（最大端口数 × 可用率）)。
        var count = (int)Math.Ceiling(pointCount * 100.0 / (maxPorts * utilization));
        if (count <= 0)
        {
            return SwitchMix.Empty;
        }

        // 防御浮点误差：确保取到的台数确实能覆盖点数。
        while (count * (long)maxPorts * util10 < requiredUnits)
        {
            count++;
        }

        var totalUnits = (long)count * maxPorts * util10;

        // 允许的最大容量缺口（以端口数计）：换用较小端口型号会按 (maxPorts - ports) 扣减容量。
        // k 取的是最少台数，因此该缺口一定小于 maxPorts。
        var maxDeficit = (int)((totalUnits - requiredUnits) / util10);
        if (maxDeficit < 0)
        {
            maxDeficit = 0;
        }

        // 完全背包：达到缺口 d 所需的最少「非满配」交换机台数。
        // 其余台数全部用最大端口型号补齐（缺口为 0）。
        var deficits = options
            .Skip(1)
            .Select(x => maxPorts - x.ElectricalPorts)
            .Distinct()
            .OrderBy(x => x)
            .ToArray();

        var minItems = new int[maxDeficit + 1];
        var previous = new int[maxDeficit + 1];
        var usedDeficit = new int[maxDeficit + 1];
        Array.Fill(minItems, int.MaxValue);
        minItems[0] = 0;

        for (var deficit = 1; deficit <= maxDeficit; deficit++)
        {
            foreach (var step in deficits)
            {
                if (step > deficit)
                {
                    continue;
                }

                var prior = deficit - step;
                if (minItems[prior] == int.MaxValue)
                {
                    continue;
                }

                var candidate = minItems[prior] + 1;
                if (candidate < minItems[deficit])
                {
                    minItems[deficit] = candidate;
                    previous[deficit] = prior;
                    usedDeficit[deficit] = step;
                }
            }
        }

        // 取不超过上限、且能在 k 台之内凑出的最大缺口。
        var best = maxDeficit;
        while (best > 0 && minItems[best] > count)
        {
            best--;
        }

        var counts = new Dictionary<int, int>();
        var remainingDeficit = best;
        var nonMaxCount = 0;
        while (remainingDeficit > 0)
        {
            var step = usedDeficit[remainingDeficit];
            var ports = maxPorts - step;
            counts[ports] = counts.GetValueOrDefault(ports) + 1;
            nonMaxCount++;
            remainingDeficit = previous[remainingDeficit];
        }

        var maxCount = count - nonMaxCount;
        if (maxCount > 0)
        {
            counts[maxPorts] = counts.GetValueOrDefault(maxPorts) + maxCount;
        }

        var items = counts
            .OrderByDescending(x => x.Key)
            .Select(x => new SwitchMixItem(
                options.First(o => o.ElectricalPorts == x.Key), x.Value))
            .ToList();

        return new SwitchMix(items);
    }

    /// <summary>
    /// 按「建筑物 + 楼层」分组计算。接入交换机按信息点、PoE 交换机按无线 AP，
    /// 两类样本分别从设备样本库中自动选择，电话点不占用交换机电口。
    /// </summary>
    public static IReadOnlyList<FloorSwitchRow> ByBuildingFloor(
        IEnumerable<(Guid PbsNodeId, string Building, string Floor, int DataPointCount, int ApCount)> rooms,
        IEnumerable<SwitchModelDto> models,
        double utilizationPercent)
    {
        var modelList = models.ToList();
        var accessModels = modelList.Where(x => !x.IsPoe);
        var poeModels = modelList.Where(x => x.IsPoe);

        return rooms
            .GroupBy(x => (x.PbsNodeId, Floor: NormalizeFloor(x.Floor)))
            .Select(g =>
            {
                var dataPoints = g.Sum(x => x.DataPointCount);
                var aps = g.Sum(x => x.ApCount);
                return new FloorSwitchRow(
                    NormalizeBuilding(g.First().Building),
                    g.Key.Floor,
                    dataPoints,
                    aps,
                    Optimize(dataPoints, accessModels, utilizationPercent),
                    Optimize(aps, poeModels, utilizationPercent))
                {
                    PbsNodeId = g.Key.PbsNodeId
                };
            })
            .OrderBy(x => x.Building, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Floor, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>把楼层级结果按建筑物汇总，供索引设计的「剩余台数」按建筑物扣除。</summary>
    public static IReadOnlyList<BuildingSwitchRow> AggregateByBuilding(
        IEnumerable<FloorSwitchRow> rows) =>
        rows
            .GroupBy(x => x.PbsNodeId)
            .Select(g => new BuildingSwitchRow(
                g.First().Building,
                g.Sum(x => x.DataPointCount),
                g.Sum(x => x.ApCount),
                g.Sum(x => x.AccessSwitchCount),
                g.Sum(x => x.PoeSwitchCount))
            {
                PbsNodeId = g.Key
            })
            .OrderBy(x => x.Building, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static int TotalAccess(IEnumerable<BuildingSwitchRow> rows) =>
        rows.Sum(x => x.AccessSwitchCount);

    public static int TotalPoe(IEnumerable<BuildingSwitchRow> rows) =>
        rows.Sum(x => x.PoeSwitchCount);

    /// <summary>把多个计算单元的选型合并成一份采购清单，例如「SW-48A×3 + SW-24A×1」。</summary>
    public static string Summarize(IEnumerable<SwitchMix> mixes)
    {
        var byCode = new Dictionary<string, SwitchMixItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in mixes.SelectMany(x => x.Items))
        {
            if (byCode.TryGetValue(item.Model.Code, out var existing))
            {
                byCode[item.Model.Code] = existing with { Count = existing.Count + item.Count };
            }
            else
            {
                byCode[item.Model.Code] = item;
            }
        }

        return string.Join(" + ", byCode.Values
            .OrderByDescending(x => x.Model.ElectricalPorts)
            .ThenBy(x => x.Model.Code, StringComparer.OrdinalIgnoreCase)
            .Select(x => $"{x.Model.Code}×{x.Count}"));
    }

    /// <summary>同一端口数的样本只保留一个代表（排序号、编码最小），端口数决定容量。</summary>
    private static List<SwitchModelDto> Normalize(IEnumerable<SwitchModelDto> candidates) =>
        candidates
            .Where(x => x.IsActive && x.ElectricalPorts > 0)
            .GroupBy(x => x.ElectricalPorts)
            .Select(g => g
                .OrderBy(x => x.SortOrder)
                .ThenBy(x => x.Code, StringComparer.OrdinalIgnoreCase)
                .First())
            .OrderByDescending(x => x.ElectricalPorts)
            .ToList();

    private static string NormalizeFloor(string floor) =>
        string.IsNullOrWhiteSpace(floor) ? "未填写" : floor.Trim();

    private static string NormalizeBuilding(string building) =>
        string.IsNullOrWhiteSpace(building) ? "未指定建筑" : building;
}
