using WinDesign.Client.ViewModels;
using WinDesign.Contracts.Dictionaries;
using WinDesign.Contracts.Equipment;
using WinDesign.Contracts.Numbering;

namespace WinDesign.Client.Tests;

public class EquipmentEditorViewModelTests
{
    private static readonly Guid BuildingId = Guid.NewGuid();

    [Fact]
    public void NewEquipment_Defaults()
    {
        var context = CreateContext(null, false);

        var viewModel = new EquipmentEditorViewModel(context);

        Assert.Equal("新建设备", viewModel.Title);
        Assert.Equal("Instrument", viewModel.EditDiscipline);
        Assert.True(viewModel.IsLoopNoEditable);
        Assert.Equal(1, viewModel.EditQuantity);
        Assert.True(string.IsNullOrEmpty(viewModel.EditTagNo));
        Assert.Null(viewModel.EditPbsNodeId);
    }

    [Fact]
    public void CopyEquipment_ClearsTagAndKeepsFields()
    {
        var source = CreateEquipment();
        var viewModel = new EquipmentEditorViewModel(CreateContext(source, true));

        Assert.Equal("复制设备", viewModel.Title);
        Assert.True(string.IsNullOrEmpty(viewModel.EditTagNo));
        Assert.Equal("LIC-1001", viewModel.EditLoopNo);
        Assert.Equal("压力变送器", viewModel.EditName);
        Assert.Equal(2, viewModel.EditQuantity);
    }

    [Fact]
    public void EditEquipment_PopulatesFields()
    {
        var source = CreateEquipment();
        var viewModel = new EquipmentEditorViewModel(CreateContext(source, false));

        Assert.StartsWith("编辑设备", viewModel.Title);
        Assert.Equal("PT-1001", viewModel.EditTagNo);
        Assert.Equal("PID-001", viewModel.EditPidDrawingNo);
        Assert.Equal("AI-01", viewModel.EditIoSetting);
        Assert.Equal(3, viewModel.EditSortOrder);
    }

    [Fact]
    public void TryBuild_EmptyTag_ReturnsError()
    {
        var viewModel = new EquipmentEditorViewModel(CreateContext(null, false))
        {
            EditTagNo = string.Empty,
            EditName = "设备"
        };

        var ok = viewModel.TryBuild(out _, out var error);

        Assert.False(ok);
        Assert.Contains("不能为空", error);
    }

    [Fact]
    public void TryBuild_NewEquipmentWithoutBuilding_AllowsSave()
    {
        var viewModel = new EquipmentEditorViewModel(CreateContext(null, false))
        {
            EditTagNo = "PT-3001"
        };

        var ok = viewModel.TryBuild(out var result, out var error);

        // 新建只要求位号：名称、建筑物可在索引表行内稍后补填。
        Assert.True(ok, error);
        Assert.Null(result!.PbsNodeId);
        Assert.Equal(string.Empty, result.Name);
    }

    [Fact]
    public void TryBuild_MapsAllFields()
    {
        var viewModel = new EquipmentEditorViewModel(CreateContext(null, false))
        {
            EditTagNo = "PT-3001",
            EditLoopNo = "LIC-3001",
            EditName = "压力变送器",
            EditDiscipline = "Instrument",
            EditPbsNodeId = BuildingId,
            EditQuantity = 3,
            EditPidDrawingNo = "PID-3001",
            EditSpecNo = "SPEC-3001",
            EditIoSetting = "AI-03"
        };

        var ok = viewModel.TryBuild(out var result, out _);

        Assert.True(ok);
        Assert.Equal("PT-3001", result!.TagNo);
        Assert.Equal("LIC-3001", result.LoopNo);
        Assert.Equal(3, result.Quantity);
        Assert.Equal("PID-3001", result.PidDrawingNo);
        Assert.Equal("SPEC-3001", result.SpecNo);
        Assert.Equal("AI-03", result.IoSetting);
    }

    [Fact]
    public void DisciplineChangedToIt_DisablesLoopNo_AndClearsValue()
    {
        var viewModel = new EquipmentEditorViewModel(CreateContext(null, false))
        {
            EditLoopNo = "LIC-3001"
        };

        viewModel.EditDiscipline = "IT";

        Assert.False(viewModel.IsLoopNoEditable);
        Assert.Equal(string.Empty, viewModel.EditLoopNo);
    }

    [Fact]
    public void TryBuild_ItDiscipline_OmitsLoopNo()
    {
        var viewModel = new EquipmentEditorViewModel(CreateContext(null, false))
        {
            EditTagNo = "SW-3001",
            EditName = "接入交换机",
            EditDiscipline = "IT",
            EditPbsNodeId = BuildingId,
            EditLoopNo = "LIC-3001"
        };

        var ok = viewModel.TryBuild(out var result, out _);

        Assert.True(ok);
        Assert.Null(result!.LoopNo);
    }

    [Fact]
    public void SelectingEquipmentType_AutoFillsAndLocksDiscipline()
    {
        var viewModel = new EquipmentEditorViewModel(CreateContextWithTypeDiscipline("IT"));

        viewModel.EditTypeCode = "PT";

        Assert.Equal("IT", viewModel.EditDiscipline);
        Assert.False(viewModel.IsDisciplineEditable);
        Assert.False(viewModel.IsLoopNoEditable);
    }

    [Fact]
    public void SelectingTypeWithoutDiscipline_KeepsManualSelection()
    {
        var viewModel = new EquipmentEditorViewModel(CreateContext(null, false));

        viewModel.EditTypeCode = "PT";

        Assert.Equal("Instrument", viewModel.EditDiscipline);
        Assert.True(viewModel.IsDisciplineEditable);
    }

    [Fact]
    public void EditingEquipmentWithConfiguredType_UsesTypeDiscipline()
    {
        var viewModel = new EquipmentEditorViewModel(CreateContextWithTypeDiscipline("IT", CreateEquipment()));

        Assert.Equal("IT", viewModel.EditDiscipline);
        Assert.False(viewModel.IsDisciplineEditable);
    }

    [Fact]
    public void NewEquipment_WithSegments_ComposesPaddedTag()
    {
        var pbsNodeId = Guid.NewGuid();
        var rule = DefaultRule();
        var context = new EquipmentEditorContext(
            null,
            false,
            new[] { new PbsNodeOption(pbsNodeId, "PBS") },
            new[]
            {
                new DictionaryItemDto(Guid.NewGuid(), Guid.NewGuid(), "EQUIPMENT_TYPE",
                    "PT", "压力变送器", 1, true, null)
            },
            DefaultPbsNodeId: pbsNodeId,
            NumberingRule: rule,
            UnitCodeByPbsNodeId: new Dictionary<Guid, string> { [pbsNodeId] = "1279" },
            DefaultUnitCode: "1279");

        var viewModel = new EquipmentEditorViewModel(context);
        viewModel.EditTypeCode = "PT";
        Row(viewModel, NumberingFields.Sequence).Value = "12";
        Row(viewModel, NumberingFields.Suffix).Value = "A";

        Assert.True(viewModel.UseComposedTag);
        Assert.Equal(4, viewModel.TagSegments.Count);
        Assert.Equal("1279", viewModel.TagPrefix);
        Assert.Equal("PT", Row(viewModel, NumberingFields.EquipmentTypeCode).DisplayValue);
        Assert.Equal("1279-PT-0012A", viewModel.EditTagNo);

        var ok = viewModel.TryBuild(out var result, out var error);
        Assert.True(ok, error);
        Assert.Equal("1279-PT-0012A", result!.TagNo);
    }

    [Fact]
    public void NewEquipment_ManualSegment_IsEditableAndComposes()
    {
        var pbsNodeId = Guid.NewGuid();
        var rule = Rule(
            Seg(1, NumberingFields.UnitCode, "-", 4),
            Seg(2, NumberingFields.Manual, "-", 5),
            Seg(3, NumberingFields.Sequence, string.Empty, 4));
        var context = new EquipmentEditorContext(
            null,
            false,
            new[] { new PbsNodeOption(pbsNodeId, "PBS") },
            Array.Empty<DictionaryItemDto>(),
            DefaultPbsNodeId: pbsNodeId,
            NumberingRule: rule,
            UnitCodeByPbsNodeId: new Dictionary<Guid, string> { [pbsNodeId] = "1279" },
            DefaultUnitCode: "1279");

        var viewModel = new EquipmentEditorViewModel(context);
        var manual = Row(viewModel, NumberingFields.Manual);
        Assert.True(manual.IsEditable);

        manual.Value = "PT";
        Row(viewModel, NumberingFields.Sequence).Value = "12";

        Assert.Equal("1279-PT-0012", viewModel.EditTagNo);
    }

    [Fact]
    public void ExistingEquipment_NonConformingTag_KeepsOriginal()
    {
        var equipment = CreateEquipment();
        var context = new EquipmentEditorContext(
            equipment,
            false,
            new[] { new PbsNodeOption(null, "（未分配）") },
            Array.Empty<DictionaryItemDto>(),
            NumberingRule: DefaultRule());

        var viewModel = new EquipmentEditorViewModel(context);

        Assert.True(viewModel.UseComposedTag);
        Assert.False(viewModel.UsePlainTagInput);
        Assert.Equal("PT-1001", viewModel.EditTagNo);

        // 历史位号未变：保存其他字段不受格式校验阻止。
        var ok = viewModel.TryBuild(out var result, out var error);
        Assert.True(ok, error);
        Assert.Equal("PT-1001", result!.TagNo);
    }

    [Fact]
    public void ExistingEquipment_ConformingTag_ParsesSegments()
    {
        var equipment = CreateEquipment() with
        {
            TagNo = "1279-PT-0001A",
            PbsNodeId = BuildingId
        };
        var context = new EquipmentEditorContext(
            equipment,
            false,
            new[] { new PbsNodeOption(BuildingId, "B1") },
            new[]
            {
                new DictionaryItemDto(Guid.NewGuid(), Guid.NewGuid(), "EQUIPMENT_TYPE",
                    "PT", "压力变送器", 1, true, null)
            },
            NumberingRule: DefaultRule(),
            UnitCodeByPbsNodeId: new Dictionary<Guid, string> { [BuildingId] = "1279" },
            DefaultUnitCode: "1279");

        var viewModel = new EquipmentEditorViewModel(context);

        Assert.Equal("1279-PT-0001A", viewModel.EditTagNo);
        Assert.Equal("1279", viewModel.TagPrefix);
        Assert.Equal("PT", viewModel.EditTypeCode);
        Assert.Equal("0001", Row(viewModel, NumberingFields.Sequence).Value);
        Assert.Equal("A", Row(viewModel, NumberingFields.Suffix).Value);
    }

    [Fact]
    public void ExistingEquipment_RenamedTypeCode_KeepsTagUntilEdited()
    {
        var equipment = CreateEquipment() with
        {
            TagNo = "1279-PT-0001",
            TypeCode = "PTA",
            PbsNodeId = BuildingId
        };
        var context = new EquipmentEditorContext(
            equipment,
            false,
            new[] { new PbsNodeOption(BuildingId, "B1") },
            new[]
            {
                new DictionaryItemDto(Guid.NewGuid(), Guid.NewGuid(),
                    "EQUIPMENT_TYPE", "PTA", "压力变送器", 1, true, null)
            },
            NumberingRule: DefaultRule(),
            UnitCodeByPbsNodeId: new Dictionary<Guid, string> { [BuildingId] = "1279" },
            DefaultUnitCode: "1279");

        var viewModel = new EquipmentEditorViewModel(context);

        // 历史位号不符合当前类型编码：先保留原值。
        Assert.Equal("1279-PT-0001", viewModel.EditTagNo);

        // 用户主动改顺序号后按当前规则重拼（类型使用当前编码 PTA）。
        Row(viewModel, NumberingFields.Sequence).Value = "0002";
        Assert.Equal("1279-PTA-0002", viewModel.EditTagNo);
    }

    [Fact]
    public void ExistingEquipment_TypeCodeWithSeparator_ParsesSegments()
    {
        var rule = Rule(
            Seg(1, NumberingFields.UnitCode, "-", 4),
            Seg(2, NumberingFields.EquipmentTypeCode, "-", 10),
            Seg(3, NumberingFields.Sequence, string.Empty, 4));
        var equipment = CreateEquipment() with
        {
            TagNo = "1279-SW-ACC-0001",
            TypeCode = "SW-ACC",
            PbsNodeId = BuildingId
        };
        var context = new EquipmentEditorContext(
            equipment,
            false,
            new[] { new PbsNodeOption(BuildingId, "B1") },
            new[]
            {
                new DictionaryItemDto(Guid.NewGuid(), Guid.NewGuid(),
                    "EQUIPMENT_TYPE", "SW-ACC", "接入交换机", 1, true, null)
            },
            NumberingRule: rule,
            UnitCodeByPbsNodeId: new Dictionary<Guid, string> { [BuildingId] = "1279" },
            DefaultUnitCode: "1279");

        var viewModel = new EquipmentEditorViewModel(context);

        // 类型编码 SW-ACC 自带连字符，不能被拆成 SW + ACC-0。
        Assert.Equal("1279", viewModel.TagPrefix);
        Assert.Equal("SW-ACC", Row(viewModel, NumberingFields.EquipmentTypeCode).DisplayValue);
        Assert.Equal("0001", Row(viewModel, NumberingFields.Sequence).Value);
        Assert.Equal("1279-SW-ACC-0001", viewModel.EditTagNo);
    }

    [Fact]
    public void NewEquipment_AutoSequence_PrefillsAndManualOverrideWins()
    {
        var pbsNodeId = Guid.NewGuid();
        var calls = 0;
        var context = new EquipmentEditorContext(
            null,
            false,
            new[] { new PbsNodeOption(pbsNodeId, "PBS") },
            new[]
            {
                new DictionaryItemDto(Guid.NewGuid(), Guid.NewGuid(), "EQUIPMENT_TYPE",
                    "PT", "压力变送器", 1, true, null),
                new DictionaryItemDto(Guid.NewGuid(), Guid.NewGuid(), "EQUIPMENT_TYPE",
                    "PT2", "压力变送器2", 2, true, null)
            },
            DefaultPbsNodeId: pbsNodeId,
            NumberingRule: DefaultRule(),
            UnitCodeByPbsNodeId: new Dictionary<Guid, string> { [pbsNodeId] = "1279" },
            DefaultUnitCode: "1279",
            NextSequenceAsync: (prefix, suffix, length, ct) =>
            {
                calls++;
                Assert.Equal("1279-PT-", prefix);
                Assert.Equal(string.Empty, suffix);
                Assert.Equal(4, length);
                return Task.FromResult<string?>("0008");
            });

        var viewModel = new EquipmentEditorViewModel(context);
        viewModel.EditTypeCode = "PT";

        var sequence = Row(viewModel, NumberingFields.Sequence);
        Assert.Equal("0008", sequence.Value);
        Assert.Equal(1, calls);
        Assert.Equal("已取号 0008", viewModel.AutoSequenceStatus);

        // 人工修改后，再改类型不再自动覆盖。
        sequence.Value = "0099";
        viewModel.EditTypeCode = "PT2";
        Assert.Equal("0099", sequence.Value);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void NewEquipment_WithoutBuilding_AllowsSaveWithDefaultUnit()
    {
        var pbsNodeId = Guid.NewGuid();
        var rule = Rule(
            Seg(1, NumberingFields.UnitCode, "-", 4),
            Seg(2, NumberingFields.EquipmentTypeCode, "-", 10),
            Seg(3, NumberingFields.Sequence, string.Empty, 5),
            Seg(4, NumberingFields.Suffix, string.Empty, 2));
        var context = new EquipmentEditorContext(
            null,
            false,
            new[] { new PbsNodeOption(pbsNodeId, "B1") },
            new[]
            {
                new DictionaryItemDto(Guid.NewGuid(), Guid.NewGuid(),
                    "EQUIPMENT_TYPE", "SW-ACC", "接入交换机", 1, true, null)
            },
            NumberingRule: rule,
            UnitCodeByPbsNodeId: new Dictionary<Guid, string> { [pbsNodeId] = "1279" },
            DefaultUnitCode: "1279");

        var viewModel = new EquipmentEditorViewModel(context);
        viewModel.EditTypeCode = "SW-ACC";
        Row(viewModel, NumberingFields.Sequence).Value = "9";

        var ok = viewModel.TryBuild(out var result, out var error);

        Assert.True(ok, error);
        Assert.Null(result!.PbsNodeId);
        Assert.Equal("1279-SW-ACC-00009", result.TagNo);
    }

    private static NumberingSegmentDto Seg(
        int order,
        string source,
        string separator,
        int length,
        string? fixedText = null) =>
        new(Guid.Empty, order, source, separator, length, fixedText);

    private static NumberingRuleDto Rule(params NumberingSegmentDto[] segments) =>
        new(Guid.NewGuid(), Guid.NewGuid(), segments);

    private static NumberingRuleDto DefaultRule() => Rule(
        Seg(1, NumberingFields.UnitCode, "-", 4),
        Seg(2, NumberingFields.EquipmentTypeCode, "-", 5),
        Seg(3, NumberingFields.Sequence, string.Empty, 4),
        Seg(4, NumberingFields.Suffix, string.Empty, 1));

    private static EquipmentTagSegmentRowViewModel Row(
        EquipmentEditorViewModel viewModel,
        string source) =>
        viewModel.TagSegments.First(x => x.Source == source);

    private static EquipmentEditorContext CreateContextWithTypeDiscipline(
        string discipline, EquipmentDto? equipment = null) => new(
        equipment,
        false,
        new[] { new PbsNodeOption(null, "（未分配）") },
        new[]
        {
            new DictionaryItemDto(Guid.NewGuid(), Guid.NewGuid(), "EQUIPMENT_TYPE", "PT", "压力变送器", 1, true, null)
            {
                Discipline = discipline
            }
        });

    private static EquipmentEditorContext CreateContext(EquipmentDto? equipment, bool isCopy) => new(
        equipment,
        isCopy,
        new[] { new PbsNodeOption(BuildingId, "B1  机柜室") },
        new[]
        {
            new DictionaryItemDto(Guid.NewGuid(), Guid.NewGuid(), "EQUIPMENT_TYPE", "PT", "压力变送器", 1, true, null)
        });

    private static EquipmentDto CreateEquipment() => new()
    {
        Id = Guid.NewGuid(),
        ProjectId = Guid.NewGuid(),
        TagNo = "PT-1001",
        LoopNo = "LIC-1001",
        Name = "压力变送器",
        TypeCode = "PT",
        Discipline = "Instrument",
        Quantity = 2,
        PidDrawingNo = "PID-001",
        IoSetting = "AI-01",
        SortOrder = 3,
        CreatedAt = DateTime.UtcNow
    };
}
