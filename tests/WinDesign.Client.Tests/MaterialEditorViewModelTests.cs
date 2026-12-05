using WinDesign.Client.ViewModels;
using WinDesign.Contracts.Materials;

namespace WinDesign.Client.Tests;

public class MaterialEditorViewModelTests
{
    [Fact]
    public void NewMaterial_RequiresCodeAndName()
    {
        var viewModel = CreateEditor(new MaterialEditorContext(
            null,
            new[] { new MaterialEquipmentOption(null, "（未关联设备）") },
            IsReadOnly: false));

        var ok = viewModel.TryBuild(out _, out var error);

        Assert.False(ok);
        Assert.Contains("编码和名称", error);
    }

    [Fact]
    public void NewMaterial_DefaultsUnitAndQuantity()
    {
        var viewModel = CreateEditor(new MaterialEditorContext(
            null,
            new[] { new MaterialEquipmentOption(null, "（未关联设备）") },
            IsReadOnly: false));
        viewModel.EditCode = "MAT-100";
        viewModel.EditName = "电缆";

        var ok = viewModel.TryBuild(out var result, out var error);

        Assert.True(ok, error);
        Assert.Equal("个", result!.Unit);
        Assert.Equal(0m, result.Quantity);
        Assert.Null(result.EquipmentId);
    }

    [Fact]
    public void Quantity_MustBeNumericAndNonNegative()
    {
        var viewModel = CreateEditor(new MaterialEditorContext(
            null,
            new[] { new MaterialEquipmentOption(null, "（未关联设备）") },
            IsReadOnly: false));
        viewModel.EditCode = "MAT-100";
        viewModel.EditName = "电缆";

        viewModel.EditQuantity = "abc";
        Assert.False(viewModel.TryBuild(out _, out var numberError));
        Assert.Contains("数字", numberError);

        viewModel.EditQuantity = "-1";
        Assert.False(viewModel.TryBuild(out _, out var negativeError));
        Assert.Contains("负数", negativeError);

        viewModel.EditQuantity = "12.5";
        Assert.True(viewModel.TryBuild(out var result, out _));
        Assert.Equal(12.5m, result!.Quantity);
    }

    [Fact]
    public void ExistingMaterial_LoadsFieldsAndEquipment()
    {
        var equipmentId = Guid.NewGuid();
        var material = new MaterialItemDto
        {
            Id = Guid.NewGuid(),
            ProjectId = Guid.NewGuid(),
            EquipmentId = equipmentId,
            Code = "MAT-001",
            Name = "不锈钢管",
            Spec = "Φ14×2",
            Material = "316SS",
            Unit = "米",
            Quantity = 120m,
            Remark = "seed"
        };
        var viewModel = CreateEditor(new MaterialEditorContext(
            material,
            new[] { new MaterialEquipmentOption(equipmentId, "PT-1001  压力变送器") },
            IsReadOnly: false));

        Assert.Equal("MAT-001", viewModel.EditCode);
        Assert.Equal("120", viewModel.EditQuantity);
        Assert.Equal(equipmentId, viewModel.SelectedEquipmentId);

        viewModel.EditQuantity = "150";
        Assert.True(viewModel.TryBuild(out var result, out _));
        Assert.Equal(150m, result!.Quantity);
        Assert.Equal(equipmentId, result.EquipmentId);
    }

    [Fact]
    public void ReadOnlyMaterial_CannotBuild()
    {
        var viewModel = CreateEditor(new MaterialEditorContext(
            new MaterialItemDto { Id = Guid.NewGuid(), Code = "MAT-001", Name = "材料", Unit = "个" },
            new[] { new MaterialEquipmentOption(null, "（未关联设备）") },
            IsReadOnly: true));

        var ok = viewModel.TryBuild(out _, out var error);

        Assert.False(ok);
        Assert.Contains("只读", error);
    }

    [Fact]
    public void UnitAndMaterial_MustComeFromDictionary_WhenOptionsProvided()
    {
        var viewModel = CreateEditor(new MaterialEditorContext(
            null,
            new[] { new MaterialEquipmentOption(null, "（未关联设备）") },
            IsReadOnly: false,
            UnitOptions: new[] { "个", "米" },
            MaterialOptions: new[] { "304", "316SS" }));
        viewModel.EditCode = "MAT-100";
        viewModel.EditName = "电缆";

        viewModel.EditUnit = "光年";
        Assert.False(viewModel.TryBuild(out _, out var unitError));
        Assert.Contains("单位", unitError);

        viewModel.EditUnit = "米";
        viewModel.EditMaterial = "未知材质";
        Assert.False(viewModel.TryBuild(out _, out var materialError));
        Assert.Contains("材质", materialError);

        viewModel.EditMaterial = "316SS";
        Assert.True(viewModel.TryBuild(out var result, out _));
        Assert.Equal("米", result!.Unit);
        Assert.Equal("316SS", result.Material);
    }

    [Fact]
    public void ExistingLegacyValues_AreKeptSelectable()
    {
        var material = new MaterialItemDto
        {
            Id = Guid.NewGuid(),
            ProjectId = Guid.NewGuid(),
            Code = "MAT-LEGACY",
            Name = "历史材料",
            Material = "旧材质",
            Unit = "英制",
            Quantity = 1m
        };
        var viewModel = CreateEditor(new MaterialEditorContext(
            material,
            new[] { new MaterialEquipmentOption(null, "（未关联设备）") },
            IsReadOnly: false,
            UnitOptions: new[] { "个", "米" },
            MaterialOptions: new[] { "304" }));

        Assert.Contains("英制", viewModel.UnitOptions);
        Assert.Contains("旧材质", viewModel.MaterialOptions);
        Assert.True(viewModel.TryBuild(out var result, out var error), error);
        Assert.Equal("英制", result!.Unit);
        Assert.Equal("旧材质", result.Material);
    }

    private static MaterialEditorViewModel CreateEditor(MaterialEditorContext context) => new(context);
}
