using WinDesign.AdminClient.ViewModels;
using WinDesign.Contracts.Dictionaries;
using WinDesign.Contracts.OptionDictionaries;
using WinDesign.Contracts.SpecTemplates;
using WinDesign.Contracts.Common;

namespace WinDesign.Client.Tests;

/// <summary>
/// 管理端规格书模板模块：参数库编辑、模板参数编排（顺序/必填/默认值覆盖）、
/// 参数删除保护与专业—设备类型联动。
/// </summary>
public class SpecTemplateViewModelTests
{
    [Fact]
    public async Task Refresh_LoadsParameterLibraryAndTemplate()
    {
        var data = CreateData();
        var viewModel = new SpecTemplateViewModel(data.Api.CreateManagementSession());
        await viewModel.RefreshAsync();

        Assert.Equal(2, viewModel.Parameters.Count);
        Assert.Single(viewModel.Templates);

        // 默认选中第一项进入编辑态，但「新建」后仍可切回新建。
        Assert.False(viewModel.IsCreatingParameter);
        Assert.Equal("P_RANGE", viewModel.EditParameterCode);
        Assert.False(viewModel.IsCreatingTemplate);
        Assert.Equal("TPL-A", viewModel.EditTemplateCode);
        Assert.Equal(2, viewModel.TemplateParameterRows.Count);
        Assert.Empty(viewModel.AvailableParameters); // 两个参数都已被模板引用

        Assert.Equal(4, viewModel.DisciplineOptions.Count); // 不限 + 3 个专业
    }

    [Fact]
    public async Task NewTemplate_AddParameterAndSave_WritesOrderAndOverrides()
    {
        var data = CreateData();
        var viewModel = new SpecTemplateViewModel(data.Api.CreateManagementSession());
        await viewModel.RefreshAsync();

        viewModel.NewTemplateCommand.Execute(null);
        viewModel.EditTemplateCode = "TPL-NEW";
        viewModel.EditTemplateName = "新规格书模板";
        viewModel.EditTemplateDiscipline = "Instrument";
        viewModel.EditTemplateEquipmentTypeCode = "PT";

        viewModel.SelectedAvailableParameter =
            viewModel.AvailableParameters.Single(x => x.Parameter.Code == "P_MATERIAL");
        viewModel.AddTemplateParameterCommand.Execute(null);
        viewModel.SelectedAvailableParameter =
            viewModel.AvailableParameters.Single(x => x.Parameter.Code == "P_RANGE");
        viewModel.AddTemplateParameterCommand.Execute(null);

        Assert.Equal(2, viewModel.TemplateParameterRows.Count);
        viewModel.TemplateParameterRows[0].IsRequired = false;
        viewModel.TemplateParameterRows[0].DefaultValueOverride = "316";
        viewModel.TemplateParameterRows[1].IsRequired = true;
        viewModel.TemplateParameterRows[1].DefaultValueOverride = "0~2.5";

        await viewModel.SaveTemplateCommand.ExecuteAsync(null);

        Assert.Null(viewModel.ErrorMessage);
        var saved = data.Api.SpecTemplates.Single(x => x.Code == "TPL-NEW");
        Assert.Equal("PT", saved.EquipmentTypeCode);
        Assert.Equal("Instrument", saved.Discipline);
        Assert.Equal(2, saved.Parameters.Count);
        Assert.Equal("P_MATERIAL", saved.Parameters[0].ParameterCode);
        Assert.Equal("316", saved.Parameters[0].DefaultValueOverride);
        Assert.Equal("P_RANGE", saved.Parameters[1].ParameterCode);
        Assert.True(saved.Parameters[1].IsRequired);
        Assert.Equal("0~2.5", saved.Parameters[1].DefaultValue);
        Assert.Equal(saved.Id, viewModel.SelectedTemplate?.Id);
    }

    [Fact]
    public async Task MoveAndRemoveParameters_UpdateRowOrderBeforeSave()
    {
        var data = CreateData();
        var viewModel = new SpecTemplateViewModel(data.Api.CreateManagementSession());
        await viewModel.RefreshAsync();

        var rangeRow = viewModel.TemplateParameterRows[0];
        Assert.Equal("P_RANGE", rangeRow.Code);

        viewModel.SelectedTemplateParameterRow = rangeRow;
        viewModel.MoveTemplateParameterDownCommand.Execute(null);
        Assert.Same(rangeRow, viewModel.TemplateParameterRows[1]);

        viewModel.MoveTemplateParameterUpCommand.Execute(null);
        Assert.Same(rangeRow, viewModel.TemplateParameterRows[0]);

        viewModel.SelectedTemplateParameterRow = viewModel.TemplateParameterRows[1];
        viewModel.RemoveTemplateParameterCommand.Execute(null);
        Assert.Single(viewModel.TemplateParameterRows);

        await viewModel.SaveTemplateCommand.ExecuteAsync(null);

        Assert.Null(viewModel.ErrorMessage);
        var saved = data.Api.SpecTemplates.Single();
        Assert.Single(saved.Parameters);
        Assert.Equal(data.RangeId, saved.Parameters[0].ParameterId);
    }

    [Fact]
    public async Task SaveParameter_OptionWithoutValues_CreatesEmptyDictionary()
    {
        var data = CreateData();
        var viewModel = new SpecTemplateViewModel(data.Api.CreateManagementSession());
        await viewModel.RefreshAsync();

        viewModel.NewParameterCommand.Execute(null);
        viewModel.EditParameterCode = "P_OUTPUT";
        viewModel.EditParameterName = "输出信号";
        viewModel.EditParameterValueType = SpecParameterValueTypes.Option;

        await viewModel.SaveParameterCommand.ExecuteAsync(null);

        Assert.Null(viewModel.ErrorMessage);
        var saved = data.Api.SpecParameters.Single(x => x.Code == "P_OUTPUT");
        Assert.Equal("SPEC.P_OUTPUT", saved.OptionDictionaryCode);
        Assert.Empty(saved.Options);
        Assert.Empty(viewModel.ParameterOptionValues);
        Assert.Contains("字典", viewModel.ParameterDictionaryHint);
    }

    [Fact]
    public async Task SaveParameter_OptionWithDictionary_LoadsValuesThenAllowsDefault()
    {
        var data = CreateData();
        data.Api.OptionDictionaries.Add(new OptionDictionaryDto
        {
            Id = Guid.NewGuid(),
            Code = "SPEC.P_ACCURACY",
            Name = "精度等级",
            IsActive = true,
            Items = new[]
            {
                new OptionDictionaryItemDto { Id = Guid.NewGuid(), Value = "0.1", SortOrder = 0 },
                new OptionDictionaryItemDto { Id = Guid.NewGuid(), Value = "0.5", SortOrder = 1 }
            }
        });

        var viewModel = new SpecTemplateViewModel(data.Api.CreateManagementSession());
        await viewModel.RefreshAsync();

        viewModel.NewParameterCommand.Execute(null);
        viewModel.EditParameterCode = "P_ACCURACY";
        viewModel.EditParameterName = "精度等级";
        viewModel.EditParameterValueType = SpecParameterValueTypes.Option;

        await viewModel.SaveParameterCommand.ExecuteAsync(null);

        Assert.Null(viewModel.ErrorMessage);
        Assert.Equal(new[] { "0.1", "0.5" }, viewModel.ParameterOptionValues);

        viewModel.EditParameterDefaultValue = "0.5";
        await viewModel.SaveParameterCommand.ExecuteAsync(null);

        Assert.Null(viewModel.ErrorMessage);
        var saved = data.Api.SpecParameters.Single(x => x.Code == "P_ACCURACY");
        Assert.Equal("0.5", saved.DefaultValue);
        Assert.Equal("SPEC.P_ACCURACY", saved.OptionDictionaryCode);
    }

    [Fact]
    public async Task DeleteParameter_ReferencedByTemplate_ShowsError()
    {
        var data = CreateData();
        var viewModel = new SpecTemplateViewModel(data.Api.CreateManagementSession());
        await viewModel.RefreshAsync();

        viewModel.SelectedParameter =
            viewModel.Parameters.Single(x => x.Code == "P_RANGE");
        await viewModel.DeleteParameterCommand.ExecuteAsync(null);

        Assert.NotNull(viewModel.ErrorMessage);
        Assert.Contains("引用", viewModel.ErrorMessage!);
        Assert.Contains(data.Api.SpecParameters, x => x.Code == "P_RANGE");
    }

    [Fact]
    public async Task ChangingDiscipline_FiltersEquipmentTypesAndClearsMismatch()
    {
        var data = CreateData();
        var viewModel = new SpecTemplateViewModel(data.Api.CreateManagementSession());
        await viewModel.RefreshAsync();

        Assert.Equal("PT", viewModel.EditTemplateEquipmentTypeCode);
        Assert.Contains(viewModel.EquipmentTypeOptions, x => x.Code == "PT");

        viewModel.EditTemplateDiscipline = "Telecom";

        Assert.DoesNotContain(viewModel.EquipmentTypeOptions, x => x.Code == "PT");
        Assert.Equal(string.Empty, viewModel.EditTemplateEquipmentTypeCode);
    }

    [Fact]
    public async Task TemplateField_AllowCustomValue_SavesAndSkipsDictionaryValidation()
    {
        var api = new FakeApiClient();
        var parameterId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        api.SpecParameters.Add(new SpecParameterDefinitionDto
        {
            Id = parameterId,
            Code = "P_OUTPUT",
            Name = "输出信号",
            ValueType = SpecParameterValueTypes.Option,
            Options = new[] { "4~20mA", "0~10V" },
            OptionDictionaryId = Guid.NewGuid(),
            OptionDictionaryCode = "SPEC.P_OUTPUT",
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        });
        api.SpecTemplates.Add(new SpecTemplateDto
        {
            Id = Guid.NewGuid(),
            Code = "TPL-A",
            Name = "模板",
            Version = 1,
            IsActive = true,
            SortOrder = 10,
            CreatedAt = now,
            UpdatedAt = now,
            Parameters = new List<SpecTemplateParameterDto>
            {
                new()
                {
                    Id = Guid.NewGuid(),
                    ParameterId = parameterId,
                    ParameterCode = "P_OUTPUT",
                    ParameterName = "输出信号",
                    ValueType = SpecParameterValueTypes.Option,
                    Options = new[] { "4~20mA", "0~10V" },
                    IsRequired = false,
                    SortOrder = 0
                }
            }
        });

        var viewModel = new SpecTemplateViewModel(api.CreateManagementSession());
        await viewModel.RefreshAsync();

        var row = Assert.Single(viewModel.TemplateParameterRows);
        Assert.True(row.HasOptions);
        Assert.Contains(string.Empty, row.OptionsWithBlank);
        Assert.False(row.AllowCustomValue);

        // 关闭开关：字典外默认值被拒绝。
        row.DefaultValueOverride = "HART";
        await viewModel.SaveTemplateCommand.ExecuteAsync(null);
        Assert.NotNull(viewModel.ErrorMessage);

        // 打开开关：字典值仍作建议，但允许手输。
        row = Assert.Single(viewModel.TemplateParameterRows);
        row.AllowCustomValue = true;
        row.DefaultValueOverride = "HART";
        await viewModel.SaveTemplateCommand.ExecuteAsync(null);

        Assert.Null(viewModel.ErrorMessage);
        var saved = api.SpecTemplates.Single();
        Assert.True(saved.Parameters[0].AllowCustomValue);
        Assert.Equal("HART", saved.Parameters[0].DefaultValueOverride);
    }

    private static TestData CreateData()
    {
        var api = new FakeApiClient();
        api.EquipmentTypes.Add(new DictionaryItemDto(
            Guid.NewGuid(), Guid.NewGuid(), "EQUIPMENT_TYPE", "PT", "压力变送器", 1, true, null)
        {
            Discipline = "Instrument"
        });

        var rangeId = Guid.NewGuid();
        var materialId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        api.SpecParameters.Add(new SpecParameterDefinitionDto
        {
            Id = rangeId,
            Code = "P_RANGE",
            Name = "量程",
            ValueType = SpecParameterValueTypes.Number,
            Unit = "MPa",
            DefaultValue = "0~1.6",
            SortOrder = 10,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        });
        api.SpecParameters.Add(new SpecParameterDefinitionDto
        {
            Id = materialId,
            Code = "P_MATERIAL",
            Name = "接液材质",
            ValueType = SpecParameterValueTypes.Text,
            DefaultValue = "304",
            SortOrder = 20,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now
        });

        api.SpecTemplates.Add(new SpecTemplateDto
        {
            Id = Guid.NewGuid(),
            Code = "TPL-A",
            Name = "压力模板",
            Discipline = "Instrument",
            DisciplineName = "仪表",
            EquipmentTypeCode = "PT",
            EquipmentTypeName = "压力变送器",
            Version = 1,
            IsActive = true,
            SortOrder = 10,
            CreatedAt = now,
            UpdatedAt = now,
            Parameters = new List<SpecTemplateParameterDto>
            {
                new()
                {
                    Id = Guid.NewGuid(),
                    ParameterId = rangeId,
                    ParameterCode = "P_RANGE",
                    ParameterName = "量程",
                    ValueType = SpecParameterValueTypes.Number,
                    Unit = "MPa",
                    ParameterDefaultValue = "0~1.6",
                    DefaultValue = "0~1.6",
                    IsRequired = true,
                    SortOrder = 0
                },
                new()
                {
                    Id = Guid.NewGuid(),
                    ParameterId = materialId,
                    ParameterCode = "P_MATERIAL",
                    ParameterName = "接液材质",
                    ValueType = SpecParameterValueTypes.Text,
                    ParameterDefaultValue = "304",
                    DefaultValue = "304",
                    SortOrder = 1
                }
            }
        });

        return new TestData(api, rangeId, materialId);
    }

    private sealed record TestData(FakeApiClient Api, Guid RangeId, Guid MaterialId);
}
