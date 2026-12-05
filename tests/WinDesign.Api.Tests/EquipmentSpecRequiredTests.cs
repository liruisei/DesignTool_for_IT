using System.Net;
using System.Net.Http.Json;
using WinDesign.Contracts.Equipment;
using WinDesign.Contracts.SpecTemplates;

namespace WinDesign.Api.Tests;

/// <summary>
/// 服务端模板必填强制：模板可选，套用后按创建时快照校验；
/// 必填行缺失时新建与编辑都拒绝，模板后续调整不影响历史规格书。
/// </summary>
public class EquipmentSpecRequiredTests : ApiTestBase
{
    public EquipmentSpecRequiredTests(ApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task CreateWithTemplate_RequiresSnapshotAndRejectsMissingRequiredOnEdit()
    {
        var template = await CreateTemplateAsync(required: true);
        var equipment = await LoginAndCreateEquipmentAsync();

        var missing = await Client.PostAsJsonAsync($"/api/equipments/{equipment.Id}/specs", new
        {
            specCode = UniqueCode("SPEC"),
            specName = "缺少必填",
            templateId = template.TemplateId,
            parameters = Array.Empty<object>()
        });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);

        var specCode = UniqueCode("SPEC");
        var create = await Client.PostAsJsonAsync($"/api/equipments/{equipment.Id}/specs", new
        {
            specCode,
            specName = "模板规格书",
            templateId = template.TemplateId,
            parameters = new[]
            {
                new { key = template.RequiredKey, value = "0~1.6" },
                new { key = template.OptionalKey, value = "304" }
            }
        });
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var spec = (await create.Content.ReadFromJsonAsync<EquipmentSpecDto>())!;
        Assert.Equal(template.TemplateId, spec.TemplateId);
        Assert.Equal(template.TemplateCode, spec.TemplateCode);
        Assert.Contains(template.RequiredKey, spec.RequiredKeys);

        // 编辑时删掉必填键 -> 服务端拒绝。
        var updateMissing = await Client.PutAsJsonAsync($"/api/specs/{spec.Id}", new
        {
            specCode,
            specName = "模板规格书",
            parameters = new[] { new { key = template.OptionalKey, value = "316" } }
        });
        Assert.Equal(HttpStatusCode.BadRequest, updateMissing.StatusCode);

        // 补齐必填后可保存。
        var update = await Client.PutAsJsonAsync($"/api/specs/{spec.Id}", new
        {
            specCode,
            specName = "模板规格书-更新",
            parameters = new[]
            {
                new { key = template.OptionalKey, value = "316" },
                new { key = template.RequiredKey, value = "0~2.5" }
            }
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
    }

    [Fact]
    public async Task Snapshot_IsStableWhenTemplateChangesLater()
    {
        var template = await CreateTemplateAsync(required: true);
        var equipment = await LoginAndCreateEquipmentAsync();

        var specCode = UniqueCode("SPEC");
        var create = await Client.PostAsJsonAsync($"/api/equipments/{equipment.Id}/specs", new
        {
            specCode,
            specName = "快照规格书",
            templateId = template.TemplateId,
            parameters = new[] { new { key = template.RequiredKey, value = "0~1.6" } }
        });
        create.EnsureSuccessStatusCode();
        var spec = (await create.Content.ReadFromJsonAsync<EquipmentSpecDto>())!;

        // 管理员后来给模板增加一个新的必填参数。
        await LoginManagementAsync();
        var added = await CreateParameterAsync("后加必填");
        var updateTemplate = await Client.PutAsJsonAsync(
            $"/api/spec-templates/{template.TemplateId}",
            new
            {
                code = template.TemplateCode,
                name = "服务端必填模板",
                discipline = "Instrument",
                equipmentTypeCode = "PT",
                version = 2,
                isActive = true,
                parameters = new[]
                {
                    new { parameterId = template.RequiredParameterId, isRequired = true },
                    new { parameterId = template.OptionalParameterId, isRequired = false },
                    new { parameterId = added.Id, isRequired = true }
                }
            });
        Assert.True(updateTemplate.StatusCode == HttpStatusCode.OK,
            await updateTemplate.Content.ReadAsStringAsync());

        // 旧规格书按创建时快照校验：不包含后加的必填参数也应允许保存。
        await LoginAsync();
        var updateOld = await Client.PutAsJsonAsync($"/api/specs/{spec.Id}", new
        {
            specCode,
            specName = "快照规格书-仍可保存",
            parameters = new[] { new { key = template.RequiredKey, value = "0~2.5" } }
        });
        Assert.Equal(HttpStatusCode.OK, updateOld.StatusCode);

        // 新规格书必须带上后加的必填参数。
        var equipment2 = await CreateEquipmentAsync();
        var newMissing = await Client.PostAsJsonAsync($"/api/equipments/{equipment2.Id}/specs", new
        {
            specCode = UniqueCode("SPEC"),
            specName = "新规格书缺少后加必填",
            templateId = template.TemplateId,
            parameters = new[] { new { key = template.RequiredKey, value = "0~1.6" } }
        });
        Assert.Equal(HttpStatusCode.BadRequest, newMissing.StatusCode);

        var newOk = await Client.PostAsJsonAsync($"/api/equipments/{equipment2.Id}/specs", new
        {
            specCode = UniqueCode("SPEC"),
            specName = "新规格书完整",
            templateId = template.TemplateId,
            parameters = new[]
            {
                new { key = template.RequiredKey, value = "0~1.6" },
                new { key = added.Name, value = "20" }
            }
        });
        Assert.Equal(HttpStatusCode.OK, newOk.StatusCode);
    }

    [Fact]
    public async Task InapplicableOrInactiveTemplate_IsRejected()
    {
        var telecomTemplate = await CreateTemplateAsync(
            required: false, discipline: "Telecom", typeCode: null);
        var equipment = await LoginAndCreateEquipmentAsync();

        var wrongDiscipline = await Client.PostAsJsonAsync($"/api/equipments/{equipment.Id}/specs", new
        {
            specCode = UniqueCode("SPEC"),
            specName = "跨专业模板",
            templateId = telecomTemplate.TemplateId,
            parameters = Array.Empty<object>()
        });
        Assert.Equal(HttpStatusCode.BadRequest, wrongDiscipline.StatusCode);

        // 停用后同样拒绝。
        await LoginManagementAsync();
        var deactivate = await Client.PutAsJsonAsync(
            $"/api/spec-templates/{telecomTemplate.TemplateId}",
            new
            {
                code = telecomTemplate.TemplateCode,
                name = "电信模板",
                discipline = "Telecom",
                equipmentTypeCode = (string?)null,
                version = 1,
                isActive = false,
                parameters = new[]
                {
                    new { parameterId = telecomTemplate.RequiredParameterId, isRequired = false }
                }
            });
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);

        // 换回设计令牌：规格书写入接口只接受设计客户端令牌。
        await LoginAsync();
        var inactive = await Client.PostAsJsonAsync($"/api/equipments/{equipment.Id}/specs", new
        {
            specCode = UniqueCode("SPEC"),
            specName = "停用模板",
            templateId = telecomTemplate.TemplateId,
            parameters = Array.Empty<object>()
        });
        Assert.Equal(HttpStatusCode.BadRequest, inactive.StatusCode);
    }

    [Fact]
    public async Task ManualSpecWithoutTemplate_IsStillAllowed()
    {
        await LoginAsync();
        var equipment = await CreateEquipmentAsync();

        var create = await Client.PostAsJsonAsync($"/api/equipments/{equipment.Id}/specs", new
        {
            specCode = UniqueCode("SPEC"),
            specName = "手工规格书",
            parameters = new[] { new { key = "任意参数", value = "任意值" } }
        });

        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var spec = (await create.Content.ReadFromJsonAsync<EquipmentSpecDto>())!;
        Assert.Null(spec.TemplateId);
        Assert.Empty(spec.RequiredKeys);
    }

    private async Task<(Guid TemplateId, string TemplateCode, string RequiredKey,
        Guid RequiredParameterId, string OptionalKey, Guid OptionalParameterId)>
        CreateTemplateAsync(
            bool required,
            string? discipline = "Instrument",
            string? typeCode = "PT")
    {
        await LoginManagementAsync();
        var suffix = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var requiredParameter = await CreateParameterAsync("必填-" + suffix);
        var optionalParameter = await CreateParameterAsync("可选-" + suffix);
        var templateCode = "TPL-" + suffix;

        var response = await Client.PostAsJsonAsync("/api/spec-templates", new
        {
            code = templateCode,
            name = "服务端必填模板",
            discipline,
            equipmentTypeCode = typeCode,
            version = 1,
            isActive = true,
            sortOrder = 10,
            parameters = new[]
            {
                new { parameterId = requiredParameter.Id, isRequired = required, defaultValue = (string?)null },
                new { parameterId = optionalParameter.Id, isRequired = false, defaultValue = (string?)null }
            }
        });
        response.EnsureSuccessStatusCode();
        var template = (await response.Content.ReadFromJsonAsync<SpecTemplateDto>())!;

        return (template.Id, template.Code, requiredParameter.Name,
            requiredParameter.Id, optionalParameter.Name, optionalParameter.Id);
    }

    private async Task<SpecParameterDefinitionDto> CreateParameterAsync(string name)
    {
        var response = await Client.PostAsJsonAsync("/api/spec-parameters", new
        {
            code = UniqueCode("P"),
            name,
            valueType = "Text",
            sortOrder = 10,
            isActive = true
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<SpecParameterDefinitionDto>())!;
    }

    private async Task<EquipmentDto> LoginAndCreateEquipmentAsync()
    {
        await LoginAsync();
        return await CreateEquipmentAsync();
    }

    private async Task<EquipmentDto> CreateEquipmentAsync()
    {
        var project = await GetDemoProjectAsync();
        var response = await Client.PostAsJsonAsync($"/api/projects/{project.Id}/equipments", new
        {
            tagNo = "TEST-" + Guid.NewGuid().ToString("N")[..8],
            name = "服务端必填测试设备",
            typeCode = "PT",
            discipline = "Instrument",
            location = "",
            description = ""
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<EquipmentDto>())!;
    }

    private static string UniqueCode(string prefix) =>
        prefix + "-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
}
