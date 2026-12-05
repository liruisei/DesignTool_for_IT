using WinDesign.Client.ViewModels;
using WinDesign.Contracts.Equipment;
using WinDesign.Contracts.SpecTemplates;

namespace WinDesign.Client.Tests;

public class EquipmentSpecEditorViewModelTests
{
    private static readonly Guid EquipmentId = Guid.NewGuid();

    [Fact]
    public void NewSpec_RequiresCodeAndName()
    {
        var viewModel = CreateEditor(CreateContext(null));

        var ok = viewModel.TryBuild(out _, out var error);

        Assert.False(ok);
        Assert.Contains("编号和名称", error);
    }

    [Fact]
    public void NewSpec_DropsBlankRowsAndBuildsParameters()
    {
        var viewModel = CreateEditor(CreateContext(null));
        viewModel.EditSpecCode = "SPEC-NEW";
        viewModel.EditSpecName = "新规格书";
        viewModel.Parameters.Add(new SpecParameterRow { Key = "range", Value = "0~1.6MPa" });
        viewModel.Parameters.Add(new SpecParameterRow { Key = " ", Value = " " });

        var ok = viewModel.TryBuild(out var result, out var error);

        Assert.True(ok, error);
        Assert.NotNull(result);
        Assert.Equal(EquipmentId, result!.EquipmentId);
        var parameter = Assert.Single(result.Parameters);
        Assert.Equal("range", parameter.Key);
    }

    [Fact]
    public void NewSpec_DuplicateParameterNames_FailValidation()
    {
        var viewModel = CreateEditor(CreateContext(null));
        viewModel.EditSpecCode = "SPEC-NEW";
        viewModel.EditSpecName = "新规格书";
        viewModel.Parameters.Add(new SpecParameterRow { Key = "range", Value = "a" });
        viewModel.Parameters.Add(new SpecParameterRow { Key = "RANGE", Value = "b" });

        var ok = viewModel.TryBuild(out _, out var error);

        Assert.False(ok);
        Assert.Contains("重复", error);
    }

    [Fact]
    public void ExistingSpec_LoadsParametersAndKeepsEquipmentFixed()
    {
        var spec = new EquipmentSpecDto
        {
            Id = Guid.NewGuid(),
            EquipmentId = EquipmentId,
            EquipmentTagNo = "PT-1001",
            EquipmentName = "压力变送器",
            SpecCode = "SPEC-PT-1001",
            SpecName = "压力变送器规格书",
            Parameters = new[]
            {
                new SpecParameterDto { Key = "range", Value = "0~1.6MPa" },
                new SpecParameterDto { Key = "output", Value = "4~20mA" }
            },
            Version = 1
        };
        var viewModel = CreateEditor(CreateContext(spec));

        Assert.Equal(2, viewModel.Parameters.Count);
        Assert.Equal("range", viewModel.Parameters[0].Key);
        Assert.False(viewModel.IsEquipmentEditable);

        viewModel.EditSpecName = "更新规格书";
        var ok = viewModel.TryBuild(out var result, out var error);

        Assert.True(ok, error);
        Assert.Equal(EquipmentId, result!.EquipmentId);
        Assert.Equal("更新规格书", result.SpecName);
    }

    [Fact]
    public void ReadOnlySpec_CannotBuild()
    {
        var spec = new EquipmentSpecDto
        {
            Id = Guid.NewGuid(),
            EquipmentId = EquipmentId,
            SpecCode = "SPEC-PT-1001",
            SpecName = "压力变送器规格书"
        };
        var viewModel = CreateEditor(CreateContext(spec, isReadOnly: true));

        var ok = viewModel.TryBuild(out _, out var error);

        Assert.False(ok);
        Assert.Contains("只读", error);
        Assert.True(viewModel.IsReadOnly);
    }

    [Fact]
    public void NewSpec_LoadsMatchingTemplates_ExactFirst()
    {
        var viewModel = CreateEditor(CreateContextWithTemplates());

        Assert.True(viewModel.IsTemplatePickerVisible);
        Assert.Equal(
            new[] { "TPL-EXACT", "TPL-DISCIPLINE", "TPL-GENERIC" },
            viewModel.TemplateOptions.Select(x => x.Template.Code));
        Assert.Equal("TPL-EXACT", viewModel.SelectedTemplate?.Template.Code);
    }

    [Fact]
    public void NewSpec_ApplyTemplate_FillsRowsAndBlocksEmptyRequiredValue()
    {
        var viewModel = CreateEditor(CreateContextWithTemplates());
        viewModel.EditSpecCode = "SPEC-NEW";

        viewModel.ApplyTemplateCommand.Execute(null);

        Assert.Equal(3, viewModel.Parameters.Count);
        Assert.Equal("压力变送器规格书", viewModel.EditSpecName);
        Assert.Equal("量程", viewModel.Parameters[0].Key);
        Assert.Equal("0~1.6", viewModel.Parameters[0].Value);
        Assert.True(viewModel.Parameters[0].IsRequired);
        Assert.Equal("必填", viewModel.Parameters[0].RequirementText);

        var ok = viewModel.TryBuild(out _, out var error);
        Assert.False(ok);
        Assert.Contains("输出信号", error);

        viewModel.Parameters[1].Value = "4~20mA";
        ok = viewModel.TryBuild(out var result, out error);
        Assert.True(ok, error);
        Assert.Equal(
            new[] { "量程", "输出信号", "接液材质" },
            result!.Parameters.Select(x => x.Key));
        Assert.Equal(viewModel.SelectedTemplate!.Template.Id, result.TemplateId);
    }

    [Fact]
    public void ApplyTemplate_RequiredRow_CannotBeRemovedOrRenamed()
    {
        var viewModel = CreateEditor(CreateContextWithTemplates());
        viewModel.EditSpecCode = "SPEC-NEW";
        viewModel.ApplyTemplateCommand.Execute(null);

        var requiredRow = viewModel.Parameters[0];
        viewModel.SelectedParameter = requiredRow;
        viewModel.RemoveParameterCommand.Execute(null);
        Assert.Contains("不能删除", viewModel.ErrorMessage);
        Assert.Equal(3, viewModel.Parameters.Count);

        requiredRow.Key = "range";
        viewModel.Parameters[1].Value = "4~20mA";
        var ok = viewModel.TryBuild(out _, out var error);
        Assert.False(ok);
        Assert.Contains("不能修改", error);
    }

    [Fact]
    public void ExistingSpec_WithRequiredSnapshot_MarksRowsAndBlocksDelete()
    {
        var spec = new EquipmentSpecDto
        {
            Id = Guid.NewGuid(),
            EquipmentId = EquipmentId,
            SpecCode = "SPEC-PT-1001",
            SpecName = "模板规格书",
            TemplateCode = "TPL-EXACT",
            RequiredKeys = new[] { "量程" },
            Parameters = new[]
            {
                new SpecParameterDto { Key = "量程", Value = "0~1.6" },
                new SpecParameterDto { Key = "接液材质", Value = "304" }
            }
        };
        var viewModel = CreateEditor(CreateContextWithTemplates(spec));

        Assert.Equal("模板：TPL-EXACT（必填项按创建时快照校验）", viewModel.TemplateInfoText);
        Assert.True(viewModel.Parameters[0].IsRequired);
        Assert.False(viewModel.Parameters[1].IsRequired);

        viewModel.SelectedParameter = viewModel.Parameters[0];
        viewModel.RemoveParameterCommand.Execute(null);

        Assert.Contains("不能删除", viewModel.ErrorMessage);
        Assert.Equal(2, viewModel.Parameters.Count);
    }

    [Fact]
    public void ExistingSpec_HidesTemplatePickerAndKeepsOriginalRows()
    {
        var spec = new EquipmentSpecDto
        {
            Id = Guid.NewGuid(),
            EquipmentId = EquipmentId,
            SpecCode = "SPEC-PT-1001",
            SpecName = "已有规格书",
            Parameters = new[] { new SpecParameterDto { Key = "range", Value = "0~1.6MPa" } }
        };
        var viewModel = CreateEditor(CreateContextWithTemplates(spec));

        Assert.False(viewModel.IsTemplatePickerVisible);
        Assert.Empty(viewModel.TemplateOptions);
        var parameter = Assert.Single(viewModel.Parameters);
        Assert.Equal("range", parameter.Key);
        Assert.False(parameter.IsRequired);
    }

    [Fact]
    public void ApplyTemplate_DictionaryFieldsRespectAllowCustom()
    {
        var templates = new[]
        {
            Template(
                "TPL-A", "Instrument", "PT",
                Parameter("输出信号", null, true, 0, new[] { "4~20mA", "0~10V" }),
                Parameter("备注", null, false, 1, new[] { "标准", "特殊" }, allowCustom: true))
        };
        var options = new[]
        {
            new EquipmentSpecEquipmentOption(EquipmentId, "PT-1001  压力变送器", "Instrument", "PT")
        };
        var viewModel = CreateEditor(new EquipmentSpecEditorContext(
            null, options, IsReadOnly: false, Templates: templates));
        viewModel.EditSpecCode = "SPEC-NEW";
        viewModel.ApplyTemplateCommand.Execute(null);

        var output = viewModel.Parameters.Single(x => x.Key == "输出信号");
        Assert.True(output.HasOptions);
        Assert.False(output.AllowCustomValue);
        Assert.Contains(string.Empty, output.Options);

        output.Value = "HART";
        Assert.False(viewModel.TryBuild(out _, out var dictionaryError));
        Assert.Contains("必须来自字典", dictionaryError);

        output.Value = "4~20mA";
        var note = viewModel.Parameters.Single(x => x.Key == "备注");
        Assert.True(note.HasOptions);
        Assert.True(note.AllowCustomValue);
        note.Value = "任意内容";

        Assert.True(viewModel.TryBuild(out var result, out var error), error);
        Assert.Equal("任意内容",
            result!.Parameters.Single(x => x.Key == "备注").Value);
    }

    [Fact]
    public void NewSpec_NoMatchingTemplates_ShowsHint()
    {
        var templates = new[] { Template("TPL-TELECOM", "Telecom", null) };
        var options = new[]
        {
            new EquipmentSpecEquipmentOption(EquipmentId, "PT-1001  压力变送器", "Instrument", "PT")
        };
        var viewModel = CreateEditor(new EquipmentSpecEditorContext(
            null, options, IsReadOnly: false, Templates: templates));

        Assert.Empty(viewModel.TemplateOptions);
        Assert.Contains("没有匹配", viewModel.TemplateHint);
    }

    private static EquipmentSpecEditorContext CreateContext(
        EquipmentSpecDto? spec,
        bool isReadOnly = false) => new(
        spec,
        new[] { new EquipmentSpecEquipmentOption(EquipmentId, "PT-1001  压力变送器") },
        isReadOnly);

    private static EquipmentSpecEditorContext CreateContextWithTemplates(EquipmentSpecDto? spec = null)
    {
        var templates = new[]
        {
            Template("TPL-GENERIC", null, null),
            Template("TPL-DISCIPLINE", "Instrument", null),
            Template(
                "TPL-EXACT", "Instrument", "PT",
                Parameter("量程", "0~1.6", true, 0),
                Parameter("输出信号", null, true, 1),
                Parameter("接液材质", "304", false, 2)) with
            {
                Name = "压力变送器规格书"
            }
        };
        var options = new[]
        {
            new EquipmentSpecEquipmentOption(EquipmentId, "PT-1001  压力变送器", "Instrument", "PT")
        };
        return new EquipmentSpecEditorContext(
            spec, options, IsReadOnly: false, Templates: templates);
    }

    private static SpecTemplateDto Template(
        string code,
        string? discipline,
        string? typeCode,
        params SpecTemplateParameterDto[] parameters) => new()
    {
        Id = Guid.NewGuid(),
        Code = code,
        Name = code,
        Discipline = discipline,
        EquipmentTypeCode = typeCode,
        IsActive = true,
        Parameters = parameters
    };

    private static SpecTemplateParameterDto Parameter(
        string name,
        string? defaultValue,
        bool isRequired,
        int sortOrder,
        string[]? options = null,
        bool allowCustom = false) => new()
    {
        Id = Guid.NewGuid(),
        ParameterId = Guid.NewGuid(),
        ParameterCode = "P_" + sortOrder,
        ParameterName = name,
        DefaultValue = defaultValue,
        Options = options ?? Array.Empty<string>(),
        AllowCustomValue = allowCustom,
        IsRequired = isRequired,
        SortOrder = sortOrder
    };

    private static EquipmentSpecEditorViewModel CreateEditor(EquipmentSpecEditorContext context) =>
        new(context);
}
