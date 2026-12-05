using System.Net;
using System.Net.Http.Json;
using WinDesign.Contracts.Common;
using WinDesign.Contracts.Equipment;
using WinDesign.Contracts.Numbering;
using WinDesign.Contracts.Pbs;
using WinDesign.Contracts.Projects;

namespace WinDesign.Api.Tests;

public class NumberingRuleTests : ApiTestBase
{
    public NumberingRuleTests(ApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task NumberingRule_SaveAndGet_IsPerProject()
    {
        await LoginManagementAsync();
        var projects = await GetProjectsAsync();
        var project = projects.Single(x => x.Code == "DEMO-001");
        var other = projects.Single(x => x.Code == "DEMO-002");

        var save = await Client.PutAsJsonAsync($"/api/projects/{project.Id}/numbering-rule", new
        {
            segments = FourSegments(typeLength: 6, sequenceLength: 5, suffixLength: 2)
        });
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);
        var saved = await save.Content.ReadFromJsonAsync<NumberingRuleDto>();
        Assert.NotNull(saved);
        Assert.Equal(project.Id, saved!.ProjectId);
        Assert.Equal(4, saved.Segments.Count);
        Assert.Equal(NumberingFields.UnitCode, saved.Segments[0].Source);
        Assert.Equal(6, saved.Segments[1].Length);
        Assert.Equal(5, saved.Segments[2].Length);
        Assert.Equal(2, saved.Segments[3].Length);

        var fetched = await Client.GetFromJsonAsync<NumberingRuleDto>(
            $"/api/projects/{project.Id}/numbering-rule");
        Assert.Equal(saved.Id, fetched!.Id);
        Assert.Equal(NumberingFields.EquipmentTypeCode, fetched.Segments[1].Source);

        // 另一个项目不应读到这条规定，返回默认四段。
        var otherRule = await Client.GetFromJsonAsync<NumberingRuleDto>(
            $"/api/projects/{other.Id}/numbering-rule");
        Assert.Equal(Guid.Empty, otherRule!.Id);
        Assert.Equal(4, otherRule.Segments.Count);
    }

    [Fact]
    public async Task NumberingRule_SupportsThreeAndFiveSegments()
    {
        await LoginManagementAsync();
        var project = (await GetProjectsAsync()).Single(x => x.Code == "DEMO-001");

        var three = await Client.PutAsJsonAsync($"/api/projects/{project.Id}/numbering-rule", new
        {
            segments = new object[]
            {
                Segment(1, NumberingFields.UnitCode, "-", 4),
                Segment(2, NumberingFields.EquipmentTypeCode, "-", 10),
                Segment(3, NumberingFields.Sequence, string.Empty, 5)
            }
        });
        Assert.Equal(HttpStatusCode.OK, three.StatusCode);
        var threeSaved = await three.Content.ReadFromJsonAsync<NumberingRuleDto>();
        Assert.Equal(3, threeSaved!.Segments.Count);

        var five = await Client.PutAsJsonAsync($"/api/projects/{project.Id}/numbering-rule", new
        {
            segments = new object[]
            {
                Segment(1, NumberingFields.UnitCode, "-", 4),
                Segment(2, NumberingFields.Area, "-", 4),
                Segment(3, NumberingFields.EquipmentTypeCode, "-", 10),
                Segment(4, NumberingFields.Sequence, "-", 3),
                Segment(5, NumberingFields.Suffix, string.Empty, 2)
            }
        });
        Assert.Equal(HttpStatusCode.OK, five.StatusCode);
        var fiveSaved = await five.Content.ReadFromJsonAsync<NumberingRuleDto>();
        Assert.Equal(5, fiveSaved!.Segments.Count);
        Assert.Equal(NumberingFields.Area, fiveSaved.Segments[1].Source);
    }

    [Fact]
    public async Task DesignClient_CanReadOnlyItsWorkspaceProjectRule()
    {
        await LoginManagementAsync();
        var projects = await GetProjectsAsync();
        var project = projects.Single(x => x.Code == "DEMO-001");
        var other = projects.Single(x => x.Code == "DEMO-002");

        var save = await Client.PutAsJsonAsync($"/api/projects/{project.Id}/numbering-rule", new
        {
            segments = FourSegments()
        });
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);

        await LoginAsync();
        var fetched = await Client.GetFromJsonAsync<NumberingRuleDto>(
            $"/api/projects/{project.Id}/numbering-rule");
        Assert.Equal(project.Id, fetched!.ProjectId);

        var forbidden = await Client.GetAsync($"/api/projects/{other.Id}/numbering-rule");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task NumberingRule_InvalidSegments_ReturnsBadRequest()
    {
        await LoginManagementAsync();
        var project = (await GetProjectsAsync()).Single(x => x.Code == "DEMO-001");

        var invalidSource = await Client.PutAsJsonAsync(
            $"/api/projects/{project.Id}/numbering-rule", new
            {
                segments = new object[] { Segment(1, "NotAField", "-", 4) }
            });
        Assert.Equal(HttpStatusCode.BadRequest, invalidSource.StatusCode);

        var invalidSeparator = await Client.PutAsJsonAsync(
            $"/api/projects/{project.Id}/numbering-rule", new
            {
                segments = new object[] { Segment(1, NumberingFields.UnitCode, "_", 4) }
            });
        Assert.Equal(HttpStatusCode.BadRequest, invalidSeparator.StatusCode);

        var duplicateSequence = await Client.PutAsJsonAsync(
            $"/api/projects/{project.Id}/numbering-rule", new
            {
                segments = new object[]
                {
                    Segment(1, NumberingFields.Sequence, "-", 4),
                    Segment(2, NumberingFields.Sequence, string.Empty, 4)
                }
            });
        Assert.Equal(HttpStatusCode.BadRequest, duplicateSequence.StatusCode);

        var empty = await Client.PutAsJsonAsync(
            $"/api/projects/{project.Id}/numbering-rule", new { segments = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
    }

    [Fact]
    public async Task Equipment_Create_ValidatesConfiguredSegments()
    {
        await LoginManagementAsync();
        var project = (await GetProjectsAsync()).Single(x => x.Code == "DEMO-001");
        var save = await SaveManualRuleAsync(project.Id, 5);
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);

        await LoginAsync();
        var workspaceProject = await GetDemoProjectAsync();
        var root = await GetRootAsync();

        var valid = await Client.PostAsJsonAsync($"/api/projects/{workspaceProject.Id}/equipments", new
        {
            pbsNodeId = root.Id,
            tagNo = "ABCD-EFGH-00001",
            name = "格式测试",
            discipline = "Instrument"
        });
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        var created = await valid.Content.ReadFromJsonAsync<EquipmentDto>();

        try
        {
            var invalid = await Client.PostAsJsonAsync(
                $"/api/projects/{workspaceProject.Id}/equipments",
                new
                {
                    pbsNodeId = root.Id,
                    tagNo = "ABCD-EFGH-001",
                    name = "格式错误",
                    discipline = "Instrument"
                });
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        finally
        {
            if (created is not null)
            {
                await Client.DeleteAsync($"/api/equipments/{created.Id}");
            }
        }
    }

    [Fact]
    public async Task Equipment_Update_GrandfathersUnchangedHistoricalTag()
    {
        await LoginManagementAsync();
        var project = (await GetProjectsAsync()).Single(x => x.Code == "DEMO-001");
        Assert.Equal(HttpStatusCode.OK, (await SaveManualRuleAsync(project.Id, 5)).StatusCode);

        await LoginAsync();
        var workspaceProject = await GetDemoProjectAsync();
        var root = await GetRootAsync();

        var create = await Client.PostAsJsonAsync($"/api/projects/{workspaceProject.Id}/equipments", new
        {
            pbsNodeId = root.Id,
            tagNo = "ABCD-EFGH-00002",
            name = "历史位号",
            discipline = "Instrument"
        });
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var created = await create.Content.ReadFromJsonAsync<EquipmentDto>();

        try
        {
            // 规则升级为 6 位顺序号，原位号变为“不合规”。
            await LoginManagementAsync();
            Assert.Equal(HttpStatusCode.OK, (await SaveManualRuleAsync(project.Id, 6)).StatusCode);

            await LoginAsync();
            var sameTag = await Client.PutAsJsonAsync($"/api/equipments/{created!.Id}", new
            {
                pbsNodeId = root.Id,
                tagNo = "ABCD-EFGH-00002",
                name = "历史位号-改名",
                discipline = "Instrument"
            });
            Assert.Equal(HttpStatusCode.OK, sameTag.StatusCode);

            var changedTag = await Client.PutAsJsonAsync($"/api/equipments/{created.Id}", new
            {
                pbsNodeId = root.Id,
                tagNo = "ABCD-EFGH-00003",
                name = "历史位号-改名",
                discipline = "Instrument"
            });
            Assert.Equal(HttpStatusCode.BadRequest, changedTag.StatusCode);
        }
        finally
        {
            await LoginAsync();
            await Client.DeleteAsync($"/api/equipments/{created!.Id}");
        }
    }

    [Fact]
    public async Task NextSequence_ReturnsMaxPlusOneForConfiguredSegments()
    {
        await LoginManagementAsync();
        var project = (await GetProjectsAsync()).Single(x => x.Code == "DEMO-001");
        Assert.Equal(HttpStatusCode.OK, (await SaveManualRuleAsync(project.Id, 5)).StatusCode);

        await LoginAsync();
        var workspaceProject = await GetDemoProjectAsync();
        var root = await GetRootAsync();
        var created = new List<EquipmentDto>();

        try
        {
            created.Add(await CreateEquipmentAsync(workspaceProject.Id, root.Id, "ABCD-EFGH-00001"));
            created.Add(await CreateEquipmentAsync(workspaceProject.Id, root.Id, "ABCD-EFGH-00003"));

            var next = await Client.GetFromJsonAsync<NextSequenceDto>(
                $"/api/projects/{workspaceProject.Id}/equipments/next-sequence" +
                "?prefix=ABCD-EFGH-&suffix=&length=5");

            Assert.Equal("00004", next!.Sequence);
        }
        finally
        {
            foreach (var equipment in created)
            {
                await Client.DeleteAsync($"/api/equipments/{equipment.Id}");
            }
        }
    }

    [Fact]
    public async Task Equipment_Create_WithoutBuilding_AllowsDeferredBuildingSelection()
    {
        await LoginManagementAsync();
        var project = (await GetProjectsAsync()).Single(x => x.Code == "DEMO-001");
        var save = await Client.PutAsJsonAsync($"/api/projects/{project.Id}/numbering-rule", new
        {
            segments = new object[]
            {
                Segment(1, NumberingFields.UnitCode, "-", 4),
                Segment(2, NumberingFields.EquipmentTypeCode, "-", 10),
                Segment(3, NumberingFields.Sequence, string.Empty, 5),
                Segment(4, NumberingFields.Suffix, string.Empty, 2)
            }
        });
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);

        await LoginAsync();
        var workspaceProject = await GetDemoProjectAsync();

        // 建筑物留空：设计端先建位号，稍后在索引表行内选建筑物。
        var response = await Client.PostAsJsonAsync(
            $"/api/projects/{workspaceProject.Id}/equipments",
            new
            {
                tagNo = "1279-SW-ACC-00009",
                name = "无建筑物设备",
                typeCode = "SW-ACC",
                discipline = "IT"
            });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<EquipmentDto>();

        try
        {
            Assert.Null(created!.PbsNodeId);
        }
        finally
        {
            await Client.DeleteAsync($"/api/equipments/{created!.Id}");
        }
    }

    private Task<HttpResponseMessage> SaveManualRuleAsync(Guid projectId, int sequenceLength) =>
        Client.PutAsJsonAsync($"/api/projects/{projectId}/numbering-rule", new
        {
            segments = new object[]
            {
                Segment(1, NumberingFields.Manual, "-", 4),
                Segment(2, NumberingFields.Manual, "-", 5),
                Segment(3, NumberingFields.Sequence, string.Empty, sequenceLength)
            }
        });

    private async Task<PbsNodeDto> GetRootAsync()
    {
        var nodes = await Client.GetFromJsonAsync<List<PbsNodeDto>>($"/api/plants/{PlantId}/pbs");
        return nodes!.First(x => x.ParentId is null);
    }

    private async Task<EquipmentDto> CreateEquipmentAsync(
        Guid projectId,
        Guid pbsNodeId,
        string tagNo)
    {
        var response = await Client.PostAsJsonAsync($"/api/projects/{projectId}/equipments", new
        {
            pbsNodeId,
            tagNo,
            name = "顺序号测试",
            discipline = "Instrument"
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<EquipmentDto>())!;
    }

    private static object[] FourSegments(
        int typeLength = 5,
        int sequenceLength = 4,
        int suffixLength = 1) => new object[]
    {
        Segment(1, NumberingFields.UnitCode, "-", 4),
        Segment(2, NumberingFields.EquipmentTypeCode, "-", typeLength),
        Segment(3, NumberingFields.Sequence, string.Empty, sequenceLength),
        Segment(4, NumberingFields.Suffix, string.Empty, suffixLength)
    };

    private static object Segment(int order, string source, string separator, int length) => new
    {
        id = (Guid?)null,
        sortOrder = order,
        source,
        separator,
        length,
        fixedText = (string?)null
    };

    private async Task<List<ProjectDto>> GetProjectsAsync()
    {
        var result = await Client.GetFromJsonAsync<PagedResult<ProjectDto>>("/api/projects");
        return result!.Items.ToList();
    }
}
