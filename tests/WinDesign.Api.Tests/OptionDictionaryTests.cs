using System.Net;
using System.Net.Http.Json;
using WinDesign.Contracts.Materials;
using WinDesign.Contracts.OptionDictionaries;
using WinDesign.Contracts.SpecTemplates;

namespace WinDesign.Api.Tests;

/// <summary>
/// 通用选项字典：材料单位/材质系统字典、规格书参数字典同步、设计端只读、材料表严格校验。
/// </summary>
public class OptionDictionaryTests : ApiTestBase
{
    public OptionDictionaryTests(ApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task Seed_ProvidesMaterialDictionariesAndMigratesSpecOptions()
    {
        await LoginManagementAsync();

        var dictionaries = await Client.GetFromJsonAsync<List<OptionDictionaryDto>>(
            "/api/option-dictionaries");
        var units = Assert.Single(dictionaries!, x => x.Code == "MATERIAL_ITEM.UNIT");
        Assert.True(units.IsSystem);
        Assert.Contains("个", units.Items.Select(x => x.Value));
        Assert.Contains("米", units.Items.Select(x => x.Value));

        var materials = Assert.Single(dictionaries!, x => x.Code == "MATERIAL_ITEM.MATERIAL");
        Assert.True(materials.IsSystem);
        Assert.Contains("316SS", materials.Items.Select(x => x.Value));

        // 内置单选参数已迁移为 1:1 字典，参数值仍可从 OptionsJson 读取。
        var parameters = await Client.GetFromJsonAsync<List<SpecParameterDefinitionDto>>(
            "/api/spec-parameters");
        var output = Assert.Single(parameters!, x => x.Code == "P_OUTPUT");
        Assert.Equal("SPEC.P_OUTPUT", output.OptionDictionaryCode);
        Assert.Equal(new[] { "4~20mA", "0~10V", "HART" }, output.Options);
        Assert.Equal(1, output.UsageCount);
    }

    [Fact]
    public async Task DictionaryCrud_SyncsSpecParameterOptionsAndProtectsUsage()
    {
        await LoginManagementAsync();
        var suffix = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var parameterCode = "P_" + suffix;

        var createParameter = await Client.PostAsJsonAsync("/api/spec-parameters", new
        {
            code = parameterCode,
            name = "字典同步参数",
            valueType = "Option",
            options = new[] { "A", "B" }
        });
        createParameter.EnsureSuccessStatusCode();
        var parameter = (await createParameter.Content
            .ReadFromJsonAsync<SpecParameterDefinitionDto>())!;
        Assert.Equal("SPEC." + parameterCode, parameter.OptionDictionaryCode);

        var dictionaries = await Client.GetFromJsonAsync<List<OptionDictionaryDto>>(
            "/api/option-dictionaries");
        var dictionary = Assert.Single(dictionaries!, x => x.Id == parameter.OptionDictionaryId);

        var update = await Client.PutAsJsonAsync(
            $"/api/option-dictionaries/{dictionary.Id}",
            new
            {
                code = dictionary.Code,
                name = dictionary.Name,
                isActive = true,
                sortOrder = dictionary.SortOrder,
                values = new[] { "A", "C" }
            });
        update.EnsureSuccessStatusCode();

        var reloaded = await Client.GetFromJsonAsync<List<SpecParameterDefinitionDto>>(
            "/api/spec-parameters");
        Assert.Equal(new[] { "A", "C" },
            reloaded!.Single(x => x.Code == parameterCode).Options);

        // 被参数引用的字典不能删除。
        var blocked = await Client.DeleteAsync($"/api/option-dictionaries/{dictionary.Id}");
        Assert.Equal(HttpStatusCode.BadRequest, blocked.StatusCode);

        // 删除参数会连带清理自动字典。
        var deleteParameter = await Client.DeleteAsync($"/api/spec-parameters/{parameter.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteParameter.StatusCode);
        var afterDelete = await Client.GetFromJsonAsync<List<OptionDictionaryDto>>(
            "/api/option-dictionaries");
        Assert.DoesNotContain(afterDelete!, x => x.Id == dictionary.Id);
    }

    [Fact]
    public async Task CustomDictionary_CrudAndSystemProtection()
    {
        await LoginManagementAsync();
        var code = "CUSTOM." + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

        var create = await Client.PostAsJsonAsync("/api/option-dictionaries", new
        {
            code,
            name = "自定义字典",
            values = new[] { "甲", "乙" }
        });
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var dictionary = (await create.Content.ReadFromJsonAsync<OptionDictionaryDto>())!;
        Assert.False(dictionary.IsSystem);

        var duplicate = await Client.PostAsJsonAsync("/api/option-dictionaries", new
        {
            code = code.ToLowerInvariant(),
            name = "重复字典"
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var update = await Client.PutAsJsonAsync($"/api/option-dictionaries/{dictionary.Id}", new
        {
            code,
            name = "自定义字典-更新",
            sortOrder = 99,
            values = new[] { "乙", "甲", "丙" }
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var updated = (await update.Content.ReadFromJsonAsync<OptionDictionaryDto>())!;
        Assert.Equal(new[] { "乙", "甲", "丙" }, updated.Items.Select(x => x.Value));

        var delete = await Client.DeleteAsync($"/api/option-dictionaries/{dictionary.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        var system = (await Client.GetFromJsonAsync<List<OptionDictionaryDto>>(
            "/api/option-dictionaries"))!
            .Single(x => x.Code == "MATERIAL_ITEM.UNIT");
        var deleteSystem = await Client.DeleteAsync($"/api/option-dictionaries/{system.Id}");
        Assert.Equal(HttpStatusCode.BadRequest, deleteSystem.StatusCode);
    }

    [Fact]
    public async Task DesignToken_CanReadButNotWrite()
    {
        await LoginAsync();

        var read = await Client.GetAsync("/api/option-dictionaries?activeOnly=true");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);

        var write = await Client.PostAsJsonAsync("/api/option-dictionaries", new
        {
            code = "CUSTOM.DESIGN",
            name = "设计端不能建"
        });
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
    }

    [Fact]
    public async Task Material_UnknownUnitOrMaterial_IsRejected()
    {
        await LoginAsync();
        var project = await GetDemoProjectAsync();

        var badUnit = await Client.PostAsJsonAsync($"/api/projects/{project.Id}/materials", new
        {
            code = UniqueCode("MAT"),
            name = "非法单位材料",
            unit = "光年",
            quantity = 1m
        });
        Assert.Equal(HttpStatusCode.BadRequest, badUnit.StatusCode);

        var badMaterial = await Client.PostAsJsonAsync($"/api/projects/{project.Id}/materials", new
        {
            code = UniqueCode("MAT"),
            name = "非法材质材料",
            material = "未知材质",
            unit = "米",
            quantity = 1m
        });
        Assert.Equal(HttpStatusCode.BadRequest, badMaterial.StatusCode);

        var ok = await Client.PostAsJsonAsync($"/api/projects/{project.Id}/materials", new
        {
            code = UniqueCode("MAT"),
            name = "合法材料",
            material = "316SS",
            unit = "米",
            quantity = 1m
        });
        Assert.True(ok.StatusCode == HttpStatusCode.OK,
            await ok.Content.ReadAsStringAsync());
    }

    private static string UniqueCode(string prefix) =>
        prefix + "-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
}
