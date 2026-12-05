using WinDesign.AdminClient.ViewModels;
using WinDesign.Contracts.OptionDictionaries;
using WinDesign.Contracts.SpecTemplates;

namespace WinDesign.Client.Tests;

/// <summary>管理端通用字典页：CRUD、值排序、系统字典保护、规格书参数同步。</summary>
public class OptionDictionaryViewModelTests
{
    [Fact]
    public async Task Refresh_LoadsDictionariesAndLocksSystemCode()
    {
        var api = CreateApi();
        var viewModel = new OptionDictionaryViewModel(api.CreateManagementSession());
        await viewModel.RefreshAsync();

        Assert.Equal(2, viewModel.Dictionaries.Count);
        Assert.False(viewModel.IsCreating);
        Assert.Equal("MATERIAL_ITEM.UNIT", viewModel.EditCode);
        Assert.False(viewModel.IsCodeEditable);
        Assert.False(viewModel.CanDelete);
        Assert.Contains("系统字典", viewModel.UsageText);
        Assert.Equal(2, viewModel.ValueRows.Count);
    }

    [Fact]
    public async Task NewDictionary_Save_PersistsValuesInOrder()
    {
        var api = CreateApi();
        var viewModel = new OptionDictionaryViewModel(api.CreateManagementSession());
        await viewModel.RefreshAsync();

        viewModel.NewDictionaryCommand.Execute(null);
        viewModel.EditCode = "CUSTOM.LIST";
        viewModel.EditName = "自定义列表";
        viewModel.AddValueCommand.Execute(null);
        viewModel.ValueRows[^1].Value = "甲";
        viewModel.AddValueCommand.Execute(null);
        viewModel.ValueRows[^1].Value = "乙";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Null(viewModel.ErrorMessage);
        var saved = api.OptionDictionaries.Single(x => x.Code == "CUSTOM.LIST");
        Assert.Equal(new[] { "甲", "乙" }, saved.Items.Select(x => x.Value));
        Assert.Equal(saved.Id, viewModel.SelectedDictionary?.Id);
        Assert.True(viewModel.IsCodeEditable == false);
    }

    [Fact]
    public async Task MoveAndRemoveValues_UpdateOrderBeforeSave()
    {
        var api = CreateApi();
        var viewModel = new OptionDictionaryViewModel(api.CreateManagementSession());
        await viewModel.RefreshAsync();

        var first = viewModel.ValueRows[0];
        Assert.Equal("个", first.Value);

        viewModel.SelectedValueRow = first;
        viewModel.MoveValueDownCommand.Execute(null);
        Assert.Same(first, viewModel.ValueRows[1]);

        viewModel.MoveValueUpCommand.Execute(null);
        Assert.Same(first, viewModel.ValueRows[0]);

        viewModel.SelectedValueRow = viewModel.ValueRows[1];
        viewModel.RemoveValueCommand.Execute(null);

        await viewModel.SaveCommand.ExecuteAsync(null);

        var saved = api.OptionDictionaries.Single(x => x.Code == "MATERIAL_ITEM.UNIT");
        Assert.Equal(new[] { "个" }, saved.Items.Select(x => x.Value));
    }

    [Fact]
    public async Task DuplicateValue_IsRejectedBeforeSave()
    {
        var api = CreateApi();
        var viewModel = new OptionDictionaryViewModel(api.CreateManagementSession());
        await viewModel.RefreshAsync();

        viewModel.AddValueCommand.Execute(null);
        viewModel.ValueRows[^1].Value = "个";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(viewModel.ErrorMessage);
        Assert.Contains("重复", viewModel.ErrorMessage!);
    }

    [Fact]
    public async Task SystemDictionary_CannotBeDeleted()
    {
        var api = CreateApi();
        var viewModel = new OptionDictionaryViewModel(api.CreateManagementSession());
        await viewModel.RefreshAsync();

        await viewModel.DeleteCommand.ExecuteAsync(null);

        Assert.NotNull(viewModel.ErrorMessage);
        Assert.Contains("系统字典", viewModel.ErrorMessage!);
        Assert.Equal(2, api.OptionDictionaries.Count);
    }

    [Fact]
    public async Task DictionaryValueChange_SyncsSpecParameterOptions()
    {
        var api = CreateApi();
        var dictionaryId = api.OptionDictionaries[0].Id;
        api.SpecParameters.Add(new SpecParameterDefinitionDto
        {
            Id = Guid.NewGuid(),
            Code = "P_UNIT",
            Name = "单位测试",
            ValueType = SpecParameterValueTypes.Option,
            OptionDictionaryId = dictionaryId,
            OptionDictionaryCode = "MATERIAL_ITEM.UNIT",
            Options = new[] { "个", "米" },
            IsActive = true
        });

        var viewModel = new OptionDictionaryViewModel(api.CreateManagementSession());
        await viewModel.RefreshAsync();
        viewModel.SelectedDictionary = viewModel.Dictionaries.Single(x => x.Id == dictionaryId);

        viewModel.AddValueCommand.Execute(null);
        viewModel.ValueRows[^1].Value = "套";
        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Null(viewModel.ErrorMessage);
        Assert.Equal(new[] { "个", "米", "套" },
            api.SpecParameters.Single(x => x.Code == "P_UNIT").Options);
    }

    private static FakeApiClient CreateApi()
    {
        var api = new FakeApiClient();
        var now = DateTime.UtcNow;

        api.OptionDictionaries.Add(new OptionDictionaryDto
        {
            Id = Guid.NewGuid(),
            Code = "MATERIAL_ITEM.UNIT",
            Name = "材料单位",
            IsSystem = true,
            IsActive = true,
            SortOrder = 10,
            CreatedAt = now,
            UpdatedAt = now,
            Items = new List<OptionDictionaryItemDto>
            {
                new() { Id = Guid.NewGuid(), Value = "个", SortOrder = 0 },
                new() { Id = Guid.NewGuid(), Value = "米", SortOrder = 1 }
            }
        });
        api.OptionDictionaries.Add(new OptionDictionaryDto
        {
            Id = Guid.NewGuid(),
            Code = "MATERIAL_ITEM.MATERIAL",
            Name = "材料材质",
            IsSystem = true,
            IsActive = true,
            SortOrder = 20,
            CreatedAt = now,
            UpdatedAt = now,
            Items = new List<OptionDictionaryItemDto>
            {
                new() { Id = Guid.NewGuid(), Value = "304", SortOrder = 0 },
                new() { Id = Guid.NewGuid(), Value = "316SS", SortOrder = 1 }
            }
        });
        return api;
    }
}
