using WinDesign.AdminClient.ViewModels;
using WinDesign.Contracts.Numbering;
using WinDesign.Contracts.Pbs;

namespace WinDesign.Client.Tests;

public class NumberingRuleViewModelTests
{
    [Fact]
    public void Preview_UsesSourceNamesAndSequencePlaceholder()
    {
        var segments = new[]
        {
            Seg(1, NumberingFields.UnitCode, "-", 4),
            Seg(2, NumberingFields.EquipmentTypeCode, "-", 6),
            Seg(3, NumberingFields.Sequence, string.Empty, 6),
            Seg(4, NumberingFields.Suffix, string.Empty, 1)
        };

        Assert.Equal(
            "{装置编号}-{设备类型编码}-XXXXXX{后缀}",
            EquipmentTagFormat.ComposePreview(segments));

        var withFixed = new[]
        {
            Seg(1, NumberingFields.UnitCode, "-", 4),
            Seg(2, NumberingFields.FixedText, "-", 3, "ABC"),
            Seg(3, NumberingFields.Sequence, string.Empty, 4)
        };
        Assert.Equal("{装置编号}-ABC-XXXX", EquipmentTagFormat.ComposePreview(withFixed));

        // 不足定义长度时不补空格，超出时仍按长度截断。
        Assert.Equal("PT", EquipmentTagFormat.Fit("PT", 5));
        Assert.Equal("ABCDE", EquipmentTagFormat.Fit("ABCDEF", 5));
    }

    [Fact]
    public async Task Refresh_LoadsSegmentsAndUnitCodeLength()
    {
        var api = new FakeApiClient();
        var root = api.AddDefaultPbsRoot();
        api.PbsNodes.Add(new PbsNodeDto(
            Guid.NewGuid(), api.Plant.Id, root.Id, "1279", "乙烯装置", "Unit", 1, null, 0, 0));
        api.PbsNodes.Add(new PbsNodeDto(
            Guid.NewGuid(), api.Plant.Id, root.Id, "CDU", "常减压装置", "Unit", 2, null, 0, 0));
        api.NumberingRules[api.Project.Id] = new NumberingRuleDto(
            Guid.NewGuid(),
            api.Project.Id,
            new[]
            {
                Seg(1, NumberingFields.UnitCode, "-", 4),
                Seg(2, NumberingFields.EquipmentTypeCode, "-", 5),
                Seg(3, NumberingFields.Sequence, string.Empty, 6),
                Seg(4, NumberingFields.Suffix, string.Empty, 1)
            });

        var viewModel = new NumberingRuleViewModel(api.CreateManagementSession());
        await viewModel.RefreshAsync();

        Assert.Single(viewModel.Projects);
        Assert.Equal(api.Project.Id, viewModel.SelectedProject!.Id);
        Assert.Equal(4, viewModel.SegmentRows.Count);

        var unitRow = viewModel.SegmentRows.Single(x => x.Source == NumberingFields.UnitCode);
        Assert.True(unitRow.IsUnitCode);
        Assert.False(unitRow.IsLengthEditable);
        Assert.Equal(4, unitRow.Length);

        var sequenceRow = viewModel.SegmentRows.Single(x => x.Source == NumberingFields.Sequence);
        Assert.Equal(6, sequenceRow.Length);
        Assert.Equal("{装置编号}-{设备类型编码}-XXXXXX{后缀}", viewModel.Preview);
    }

    [Fact]
    public async Task ManualPrefix_RowAllowsEditingLength()
    {
        var api = new FakeApiClient();
        api.NumberingRules[api.Project.Id] = new NumberingRuleDto(
            Guid.NewGuid(),
            api.Project.Id,
            new[]
            {
                Seg(1, NumberingFields.Manual, "-", 3),
                Seg(2, NumberingFields.EquipmentTypeCode, "-", 5),
                Seg(3, NumberingFields.Sequence, string.Empty, 4)
            });

        var viewModel = new NumberingRuleViewModel(api.CreateManagementSession());
        await viewModel.RefreshAsync();

        var manualRow = viewModel.SegmentRows.Single(x => x.Source == NumberingFields.Manual);
        Assert.True(manualRow.IsLengthEditable);
        Assert.Equal(3, manualRow.Length);
    }

    [Fact]
    public async Task AddMoveRemove_ChangesSegmentOrder()
    {
        var api = new FakeApiClient();
        var viewModel = new NumberingRuleViewModel(api.CreateManagementSession());
        await viewModel.RefreshAsync();
        var initial = viewModel.SegmentRows.Count;

        viewModel.AddSegmentCommand.Execute(null);
        Assert.Equal(initial + 1, viewModel.SegmentRows.Count);
        var added = viewModel.SelectedSegmentRow!;
        Assert.Equal(initial + 1, added.Position);

        viewModel.MoveSegmentUpCommand.Execute(null);
        Assert.Equal(initial, added.Position);

        viewModel.MoveSegmentDownCommand.Execute(null);
        Assert.Equal(initial + 1, added.Position);

        viewModel.RemoveSegmentCommand.Execute(null);
        Assert.Equal(initial, viewModel.SegmentRows.Count);
    }

    [Fact]
    public async Task Save_PersistsSegmentsForSelectedProject()
    {
        var api = new FakeApiClient();
        var viewModel = new NumberingRuleViewModel(api.CreateManagementSession());
        await viewModel.RefreshAsync();

        var typeRow = viewModel.SegmentRows.Single(x => x.Source == NumberingFields.EquipmentTypeCode);
        var sequenceRow = viewModel.SegmentRows.Single(x => x.Source == NumberingFields.Sequence);
        var suffixRow = viewModel.SegmentRows.Single(x => x.Source == NumberingFields.Suffix);
        typeRow.Length = 6;
        sequenceRow.Length = 5;
        suffixRow.Length = 2;

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.True(api.NumberingRules.TryGetValue(api.Project.Id, out var saved));
        Assert.Equal(4, saved!.Segments.Count);
        Assert.Equal(6, saved.Segments.Single(x => x.Source == NumberingFields.EquipmentTypeCode).Length);
        Assert.Equal(5, saved.Segments.Single(x => x.Source == NumberingFields.Sequence).Length);
        Assert.Equal(2, saved.Segments.Single(x => x.Source == NumberingFields.Suffix).Length);
        Assert.NotNull(viewModel.StatusMessage);
    }

    private static NumberingSegmentDto Seg(
        int order,
        string source,
        string separator,
        int length,
        string? fixedText = null) =>
        new(Guid.Empty, order, source, separator, length, fixedText);
}
