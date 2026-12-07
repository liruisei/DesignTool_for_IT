using WinDesign.Contracts.Telecom;
using WinDesign.DesignClient.ViewModels;

namespace WinDesign.Client.Tests;

public class TelecomSwitchCalculatorTests
{
    private static readonly SwitchModelDto Access24 = Model("SW-24A", 24);
    private static readonly SwitchModelDto Access48 = Model("SW-48A", 48);
    private static readonly SwitchModelDto Poe24 = Model("SW-24P", 24, poe: true);

    [Fact]
    public void Optimize_PrefersOneLargeSwitch_For26Points()
    {
        // 26 个点、80% 可用率：24 口只有 19.2 个可用口，放不下；
        // 48 口有 38.4 个可用口，1 台即可，台数最少。
        var mix = TelecomSwitchCalculator.Optimize(
            26, new[] { Access24, Access48 }, 80);

        Assert.Equal(1, mix.Count);
        var item = Assert.Single(mix.Items);
        Assert.Equal("SW-48A", item.Model.Code);
        Assert.Equal(1, item.Count);
    }

    [Fact]
    public void Optimize_UsesMixedPorts_WhenTwoSwitchesAreRequired()
    {
        // 50 个点：2×24 口仅 38.4 个可用口，不够；最少 2 台。
        // 48+24（57.6）比 48+48（76.8）更贴近点数，避免多买端口。
        var mix = TelecomSwitchCalculator.Optimize(
            50, new[] { Access24, Access48 }, 80);

        Assert.Equal(2, mix.Count);
        Assert.Collection(mix.Items,
            x => Assert.Equal(("SW-48A", 1), (x.Model.Code, x.Count)),
            x => Assert.Equal(("SW-24A", 1), (x.Model.Code, x.Count)));
    }

    [Fact]
    public void Optimize_PicksSmallSwitch_WhenItFits()
    {
        // 19 个点：24 口 × 80% = 19.2，1 台就够，不必选 48 口。
        var mix = TelecomSwitchCalculator.Optimize(
            19, new[] { Access24, Access48 }, 80);

        Assert.Equal(1, mix.Count);
        Assert.Equal("SW-24A", Assert.Single(mix.Items).Model.Code);
    }

    [Fact]
    public void Optimize_PicksLargeSwitch_WhenSmallSwitchIsJustShort()
    {
        // 20 个点：24 口 × 80% = 19.2，差一点放不下，只能选 48 口。
        var mix = TelecomSwitchCalculator.Optimize(
            20, new[] { Access24, Access48 }, 80);

        Assert.Equal(1, mix.Count);
        Assert.Equal("SW-48A", Assert.Single(mix.Items).Model.Code);
    }

    [Fact]
    public void Optimize_ChoosesCombinationThatFitsWithoutOverProvisioning()
    {
        // 可用率 100%、候选 48/24/8 口、50 个点：2 台最少。
        // 48+8 = 56 个口刚好够；48+24 = 72、2×48 = 96 都更浪费。
        var models = new[]
        {
            Model("SW-24A", 24),
            Model("SW-48A", 48),
            Model("SW-8A", 8)
        };

        var mix = TelecomSwitchCalculator.Optimize(50, models, 100);

        Assert.Equal(2, mix.Count);
        Assert.Collection(mix.Items,
            x => Assert.Equal(("SW-48A", 1), (x.Model.Code, x.Count)),
            x => Assert.Equal(("SW-8A", 1), (x.Model.Code, x.Count)));
    }

    [Fact]
    public void Optimize_ReturnsEmpty_WhenNoUsableModel()
    {
        var cabinet = Model("CAB-01", 0);

        var mix = TelecomSwitchCalculator.Optimize(10, new[] { cabinet }, 80);

        Assert.True(mix.IsEmpty);
        Assert.Equal("—", mix.Display);
    }

    [Fact]
    public void ByBuildingFloor_SeparatesFloorsOfTheSameBuilding()
    {
        var building = Guid.NewGuid();
        var models = new[] { Access24, Access48, Poe24 };

        var rows = TelecomSwitchCalculator.ByBuildingFloor(
            new[]
            {
                (building, "FAR2-01", "1F", 10, 0),
                (building, "FAR2-01", "2F", 10, 0)
            },
            models,
            80);

        // 同一栋楼的 1F、2F 是两个计算单元，各 1 台；合并计算会只剩 1 台。
        Assert.Equal(2, rows.Count);
        Assert.All(rows, x => Assert.Equal(1, x.AccessSwitchCount));
        Assert.Equal(2, rows.Sum(x => x.AccessSwitchCount));
    }

    [Fact]
    public void ByBuildingFloor_UsesOnlyMatchingSwitchCategory()
    {
        var building = Guid.NewGuid();

        var rows = TelecomSwitchCalculator.ByBuildingFloor(
            new[] { (building, "B1", "1F", 10, 10) },
            new[] { Access24, Access48, Poe24 },
            80);

        var row = Assert.Single(rows);
        Assert.Equal("SW-24A", Assert.Single(row.Access.Items).Model.Code);
        Assert.Equal("SW-24P", Assert.Single(row.Poe.Items).Model.Code);
    }

    [Fact]
    public void Summarize_MergesModelsAcrossCalculationUnits()
    {
        var mix1 = TelecomSwitchCalculator.Optimize(
            50, new[] { Access24, Access48 }, 80); // 48+24
        var mix2 = TelecomSwitchCalculator.Optimize(
            26, new[] { Access24, Access48 }, 80); // 48

        var summary = TelecomSwitchCalculator.Summarize(new[] { mix1, mix2 });

        Assert.Equal("SW-48A×2 + SW-24A×1", summary);
    }

    private static SwitchModelDto Model(string code, int ports, bool poe = false) =>
        new(Guid.NewGuid(), code, code, "Telecom",
            poe ? "POE" : "SW", poe ? "PoE 交换机" : "交换机",
            ports, 4, true, 0, null);
}
