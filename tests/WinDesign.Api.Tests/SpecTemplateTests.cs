using System.Net;
using System.Net.Http.Json;
using WinDesign.Contracts.Common;
using WinDesign.Contracts.SpecTemplates;

namespace WinDesign.Api.Tests;

/// <summary>
/// 规格书参数库与模板接口。参数库是全局定义，模板只保存编排；
/// 参数被模板引用时禁止删除，管理接口只接受管理客户端令牌。
/// </summary>
public class SpecTemplateTests : ApiTestBase
{
    public SpecTemplateTests(ApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task SeedCatalog_ProvidesParametersAndTemplate()
    {
        await LoginManagementAsync();

        var parameters = await Client.GetFromJsonAsync<List<SpecParameterDefinitionDto>>(
            "/api/spec-parameters");
        var range = Assert.Single(parameters!, x => x.Code == "P_RANGE");
        Assert.Equal("量程", range.Name);
        Assert.Equal("Number", range.ValueType);
        Assert.Equal("MPa", range.Unit);
        Assert.Equal(1, range.UsageCount);

        var templates = await Client.GetFromJsonAsync<List<SpecTemplateDto>>("/api/spec-templates");
        var template = Assert.Single(templates!, x => x.Code == "TPL-INSTRUMENT-GENERAL");
        Assert.Equal("Instrument", template.Discipline);
        Assert.Equal("仪表", template.DisciplineName);
        Assert.Null(template.EquipmentTypeCode);
        Assert.Equal(4, template.Parameters.Count);
        Assert.True(Assert.Single(template.Parameters, x => x.ParameterCode == "P_RANGE").IsRequired);
        Assert.Equal("4~20mA",
            Assert.Single(template.Parameters, x => x.ParameterCode == "P_OUTPUT").DefaultValue);
        Assert.True(template.Parameters.SequenceEqual(template.Parameters.OrderBy(x => x.SortOrder)));
    }

    [Fact]
    public async Task ParameterCrud_ValidatesOptionsAndBlocksDeleteWhileUsed()
    {
        await LoginManagementAsync();

        var output = await CreateParameterAsync(
            "输出信号", "Option", "4~20mA", new[] { "4~20mA", "0~10V" });
        Assert.Equal(new[] { "4~20mA", "0~10V" }, output.Options);

        // 单选类型默认值必须落在可选值内。
        var invalidDefault = await Client.PostAsJsonAsync("/api/spec-parameters", new
        {
            code = UniqueCode("P"),
            name = "非法默认值",
            valueType = "Option",
            options = new[] { "A", "B" },
            defaultValue = "C"
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidDefault.StatusCode);

        // 单选类型允许先建空字典，值到「字典管理」补充。
        var noOptions = await Client.PostAsJsonAsync("/api/spec-parameters", new
        {
            code = UniqueCode("P"),
            name = "空字典参数",
            valueType = "Option",
            options = Array.Empty<string>()
        });
        Assert.Equal(HttpStatusCode.OK, noOptions.StatusCode);
        var emptyOption = (await noOptions.Content.ReadFromJsonAsync<SpecParameterDefinitionDto>())!;
        Assert.Empty(emptyOption.Options);
        Assert.Equal("SPEC." + emptyOption.Code, emptyOption.OptionDictionaryCode);

        // 编码唯一（大小写不敏感）。
        var duplicate = await Client.PostAsJsonAsync("/api/spec-parameters", new
        {
            code = output.Code.ToLowerInvariant(),
            name = "重复参数",
            valueType = "Text"
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var update = await Client.PutAsJsonAsync($"/api/spec-parameters/{output.Id}", new
        {
            code = output.Code,
            name = "输出信号-更新",
            valueType = "Option",
            options = new[] { "4~20mA", "0~10V", "HART" },
            defaultValue = "HART",
            sortOrder = 20,
            isActive = true
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var updated = (await update.Content.ReadFromJsonAsync<SpecParameterDefinitionDto>())!;
        Assert.Equal("输出信号-更新", updated.Name);
        Assert.Contains("HART", updated.Options);

        var template = await CreateTemplateAsync((output.Id, true, null));

        var blocked = await Client.DeleteAsync($"/api/spec-parameters/{output.Id}");
        Assert.Equal(HttpStatusCode.BadRequest, blocked.StatusCode);

        var deleteTemplate = await Client.DeleteAsync($"/api/spec-templates/{template.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteTemplate.StatusCode);

        var deleteParameter = await Client.DeleteAsync($"/api/spec-parameters/{output.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleteParameter.StatusCode);
    }

    [Fact]
    public async Task TemplateCrud_PersistsOrderDefaultsAndScope()
    {
        await LoginManagementAsync();

        var range = await CreateParameterAsync("量程", defaultValue: "0~1.6");
        var material = await CreateParameterAsync("接液材质", defaultValue: "304");

        // 请求顺序为 material → range，保存后必须按该顺序返回。
        var template = await CreateTemplateAsync(
            (material.Id, false, "316"),
            (range.Id, true, null));

        Assert.Equal("PT", template.EquipmentTypeCode);
        Assert.Equal("压力变送器", template.EquipmentTypeName);
        Assert.Equal("Instrument", template.Discipline);
        Assert.Equal(2, template.Parameters.Count);
        Assert.Equal(material.Id, template.Parameters[0].ParameterId);
        Assert.Equal("316", template.Parameters[0].DefaultValueOverride);
        Assert.Equal(range.Id, template.Parameters[1].ParameterId);
        Assert.True(template.Parameters[1].IsRequired);
        Assert.Equal("0~1.6", template.Parameters[1].DefaultValue); // 继承参数库默认值

        var duplicateParameter = await Client.PutAsJsonAsync($"/api/spec-templates/{template.Id}", new
        {
            code = template.Code,
            name = template.Name,
            discipline = "Instrument",
            equipmentTypeCode = "PT",
            version = 1,
            isActive = true,
            parameters = new[]
            {
                new { parameterId = range.Id, isRequired = true },
                new { parameterId = range.Id, isRequired = false }
            }
        });
        Assert.Equal(HttpStatusCode.BadRequest, duplicateParameter.StatusCode);

        var invalidType = await Client.PutAsJsonAsync($"/api/spec-templates/{template.Id}", new
        {
            code = template.Code,
            name = template.Name,
            discipline = "Instrument",
            equipmentTypeCode = "NOT-A-TYPE",
            version = 1,
            isActive = true,
            parameters = Array.Empty<object>()
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidType.StatusCode);

        // 重排 + 改默认值 + 新增必填。
        var update = await Client.PutAsJsonAsync($"/api/spec-templates/{template.Id}", new
        {
            code = template.Code,
            name = "测试模板-更新",
            discipline = "Instrument",
            equipmentTypeCode = "PT",
            version = 2,
            isActive = true,
            description = "更新后的模板",
            sortOrder = 60,
            parameters = new[]
            {
                new { parameterId = range.Id, isRequired = true, defaultValue = (string?)"0~2.5" },
                new { parameterId = material.Id, isRequired = true, defaultValue = (string?)null }
            }
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var updated = (await update.Content.ReadFromJsonAsync<SpecTemplateDto>())!;
        Assert.Equal("测试模板-更新", updated.Name);
        Assert.Equal(2, updated.Version);
        Assert.Equal(range.Id, updated.Parameters[0].ParameterId);
        Assert.Equal("0~2.5", updated.Parameters[0].DefaultValueOverride);
        Assert.True(updated.Parameters[1].IsRequired);
        Assert.Equal("304", updated.Parameters[1].DefaultValue); // 恢复参数库默认值

        var duplicateCode = await Client.PostAsJsonAsync("/api/spec-templates", new
        {
            code = template.Code,
            name = "重复编码",
            version = 1,
            isActive = true
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicateCode.StatusCode);

        var list = await Client.GetFromJsonAsync<List<SpecTemplateDto>>("/api/spec-templates");
        Assert.Contains(list!, x => x.Id == template.Id && x.Name == "测试模板-更新");

        var delete = await Client.DeleteAsync($"/api/spec-templates/{template.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.DoesNotContain(
            (await Client.GetFromJsonAsync<List<SpecTemplateDto>>("/api/spec-templates"))!,
            x => x.Id == template.Id);

        await Client.DeleteAsync($"/api/spec-parameters/{range.Id}");
        await Client.DeleteAsync($"/api/spec-parameters/{material.Id}");
    }

    [Fact]
    public async Task DesignerToken_CanReadTemplates()
    {
        await LoginAsync("designer", "designer123");

        var templates = await Client.GetAsync("/api/spec-templates?activeOnly=true");
        Assert.Equal(HttpStatusCode.OK, templates.StatusCode);
    }

    [Fact]
    public async Task DesignClientToken_CanReadTemplatesButNotWrite()
    {
        await LoginAsync(); // 设计客户端令牌（client = design）

        // 设计端新建规格书时需要读取可用模板。
        var templates = await Client.GetAsync("/api/spec-templates?activeOnly=true");
        Assert.Equal(HttpStatusCode.OK, templates.StatusCode);
        Assert.Contains("TPL-INSTRUMENT-GENERAL",
            (await templates.Content.ReadFromJsonAsync<List<SpecTemplateDto>>())!
            .Select(x => x.Code));

        // 参数库与模板写入仍只属于管理端。
        var parameters = await Client.GetAsync("/api/spec-parameters");
        Assert.Equal(HttpStatusCode.Forbidden, parameters.StatusCode);

        var create = await Client.PostAsJsonAsync("/api/spec-templates", new
        {
            code = UniqueCode("TPL-DESIGN"),
            name = "设计端不应能建模板",
            version = 1,
            isActive = true
        });
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
    }

    [Fact]
    public async Task TemplateParameter_AllowCustomValue_ControlsDefaultValidation()
    {
        await LoginManagementAsync();
        var parameter = await CreateParameterAsync(
            "输出信号", "Option", null, new[] { "4~20mA", "0~10V" });
        var templateCode = UniqueCode("TPL");

        var strict = await Client.PostAsJsonAsync("/api/spec-templates", new
        {
            code = templateCode,
            name = "严格字典模板",
            version = 1,
            isActive = true,
            parameters = new[]
            {
                new
                {
                    parameterId = parameter.Id,
                    isRequired = false,
                    allowCustomValue = false,
                    defaultValue = "HART"
                }
            }
        });
        Assert.Equal(HttpStatusCode.BadRequest, strict.StatusCode);

        var custom = await Client.PostAsJsonAsync("/api/spec-templates", new
        {
            code = templateCode,
            name = "允许自定义模板",
            version = 1,
            isActive = true,
            parameters = new[]
            {
                new
                {
                    parameterId = parameter.Id,
                    isRequired = false,
                    allowCustomValue = true,
                    defaultValue = "HART"
                }
            }
        });
        Assert.True(custom.StatusCode == HttpStatusCode.OK,
            await custom.Content.ReadAsStringAsync());
        var template = (await custom.Content.ReadFromJsonAsync<SpecTemplateDto>())!;
        var saved = Assert.Single(template.Parameters);
        Assert.True(saved.AllowCustomValue);
        Assert.Equal("HART", saved.DefaultValueOverride);
        Assert.Equal("HART", saved.DefaultValue);

        await Client.DeleteAsync($"/api/spec-templates/{template.Id}");
        await Client.DeleteAsync($"/api/spec-parameters/{parameter.Id}");
    }

    private async Task<SpecParameterDefinitionDto> CreateParameterAsync(
        string name,
        string valueType = "Text",
        string? defaultValue = null,
        string[]? options = null)
    {
        var response = await Client.PostAsJsonAsync("/api/spec-parameters", new
        {
            code = UniqueCode("P"),
            name,
            valueType,
            unit = "MPa",
            options,
            defaultValue,
            description = "测试参数",
            sortOrder = 10,
            isActive = true
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<SpecParameterDefinitionDto>())!;
    }

    private async Task<SpecTemplateDto> CreateTemplateAsync(
        params (Guid ParameterId, bool Required, string? DefaultValue)[] parameters)
    {
        var response = await Client.PostAsJsonAsync("/api/spec-templates", new
        {
            code = UniqueCode("TPL"),
            name = "测试模板",
            discipline = "Instrument",
            equipmentTypeCode = "PT",
            version = 1,
            isActive = true,
            description = "测试模板",
            sortOrder = 50,
            parameters = parameters.Select(x => new
            {
                parameterId = x.ParameterId,
                isRequired = x.Required,
                defaultValue = x.DefaultValue
            }).ToArray()
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<SpecTemplateDto>())!;
    }

    private static string UniqueCode(string prefix) =>
        prefix + "-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
}
