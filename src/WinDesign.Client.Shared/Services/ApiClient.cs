using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using WinDesign.Contracts.Auth;
using WinDesign.Contracts.Common;
using WinDesign.Contracts.Dictionaries;
using WinDesign.Contracts.Equipment;
using WinDesign.Contracts.Materials;
using WinDesign.Contracts.Numbering;
using WinDesign.Contracts.OptionDictionaries;
using WinDesign.Contracts.Pbs;
using WinDesign.Contracts.Permissions;
using WinDesign.Contracts.Projects;
using WinDesign.Contracts.Plants;
using WinDesign.Contracts.SpecTemplates;
using WinDesign.Contracts.Telecom;
using WinDesign.Contracts.Users;
using WinDesign.Contracts.Workspaces;

namespace WinDesign.Client.Services;

public sealed class ApiException : Exception
{
    public ApiException(string message) : base(message)
    {
    }
}

public sealed class ApiClient : IApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public string BaseUrl { get; private set; } = "http://localhost:5080";
    public string? Token { get; private set; }

    public void Configure(string baseUrl)
    {
        BaseUrl = string.IsNullOrWhiteSpace(baseUrl) ? "http://localhost:5080" : baseUrl.Trim().TrimEnd('/');
    }

    public void SetToken(string? token)
    {
        Token = token;
    }

    private Uri Build(string path) => new(new Uri(BaseUrl + "/"), path.TrimStart('/'));

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, Build(path));
        if (!string.IsNullOrWhiteSpace(Token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        }
        return request;
    }

    private async Task<T> SendAsync<T>(HttpRequestMessage request, CancellationToken ct)
    {
        using var response = await _http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
        var result = await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct);
        return result ?? throw new ApiException("服务端返回了空响应");
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var text = await response.Content.ReadAsStringAsync(ct);
        if (!string.IsNullOrWhiteSpace(text))
        {
            try
            {
                var error = JsonSerializer.Deserialize<ApiError>(text, JsonOptions);
                if (!string.IsNullOrWhiteSpace(error?.Message))
                {
                    throw new ApiException(error!.Message);
                }
            }
            catch (JsonException)
            {
                // fall through to raw text
            }
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            throw new ApiException("登录已失效，请重新登录");
        }
        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            throw new ApiException("没有权限执行该操作");
        }
        throw new ApiException(string.IsNullOrWhiteSpace(text)
            ? $"请求失败（{(int)response.StatusCode}）"
            : text);
    }

    private async Task SendNoContentAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var response = await _http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
    }

    // ---------- auth ----------
    public async Task<LoginResponse> LoginAsync(string userName, string password, CancellationToken ct = default)
    {
        var request = Request(HttpMethod.Post, "api/auth/login");
        request.Content = JsonContent.Create(new LoginRequest(userName, password), options: JsonOptions);
        var result = await SendAsync<LoginResponse>(request, ct);
        Token = result.AccessToken;
        return result;
    }

    public Task<CurrentUserDto> GetMeAsync(CancellationToken ct = default) =>
        SendAsync<CurrentUserDto>(Request(HttpMethod.Get, "api/auth/me"), ct);

    // ---------- workspace ----------
    public Task<IReadOnlyList<WorkspacePlantDto>> GetWorkspacesAsync(CancellationToken ct = default) =>
        SendAsync<IReadOnlyList<WorkspacePlantDto>>(
            Request(HttpMethod.Get, "api/auth/workspaces"), ct);

    public async Task<WorkspaceResponse> SelectWorkspaceAsync(
        Guid plantId,
        Guid projectId,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Post, "api/auth/workspace");
        message.Content = JsonContent.Create(new SelectWorkspaceRequest(plantId, projectId), options: JsonOptions);
        var result = await SendAsync<WorkspaceResponse>(message, ct);
        Token = result.AccessToken;
        return result;
    }

    public async Task<ManagementSessionResponse> EnterManagementModeAsync(CancellationToken ct = default)
    {
        var result = await SendAsync<ManagementSessionResponse>(
            Request(HttpMethod.Post, "api/auth/management"), ct);
        Token = result.AccessToken;
        return result;
    }

    // ---------- dashboard ----------
    public Task<DashboardDto> GetDashboardAsync(CancellationToken ct = default) =>
        SendAsync<DashboardDto>(Request(HttpMethod.Get, "api/dashboard"), ct);

    // ---------- users ----------
    public Task<PagedResult<UserDto>> GetUsersAsync(string? search, int page = 1, int pageSize = 200, CancellationToken ct = default)
    {
        var query = $"api/users?page={page}&pageSize={pageSize}";
        if (!string.IsNullOrWhiteSpace(search))
        {
            query += "&search=" + Uri.EscapeDataString(search);
        }
        return SendAsync<PagedResult<UserDto>>(Request(HttpMethod.Get, query), ct);
    }

    public Task<UserDto> CreateUserAsync(CreateUserRequest request, CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Post, "api/users");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<UserDto>(message, ct);
    }

    public Task<UserDto> UpdateUserAsync(Guid id, UpdateUserRequest request, CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Put, $"api/users/{id}");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<UserDto>(message, ct);
    }

    public Task ResetPasswordAsync(Guid id, string newPassword, CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Post, $"api/users/{id}/reset-password");
        message.Content = JsonContent.Create(new ResetPasswordRequest(newPassword), options: JsonOptions);
        return SendNoContentAsync(message, ct);
    }

    public Task DeleteUserAsync(Guid id, CancellationToken ct = default) =>
        SendNoContentAsync(Request(HttpMethod.Delete, $"api/users/{id}"), ct);

    public Task<UserDto> ToggleUserActiveAsync(Guid id, CancellationToken ct = default) =>
        SendAsync<UserDto>(Request(HttpMethod.Post, $"api/users/{id}/toggle-active"), ct);

    public Task<IReadOnlyList<RoleDto>> GetRolesAsync(CancellationToken ct = default) =>
        SendAsync<IReadOnlyList<RoleDto>>(Request(HttpMethod.Get, "api/roles"), ct);

    public Task<RolePermissionDto> GetRolePermissionsAsync(Guid roleId, CancellationToken ct = default) =>
        SendAsync<RolePermissionDto>(Request(HttpMethod.Get, $"api/roles/{roleId}/permissions"), ct);

    public Task<RolePermissionDto> UpdateRolePermissionsAsync(
        Guid roleId,
        IReadOnlyList<string> permissionCodes,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Put, $"api/roles/{roleId}/permissions");
        message.Content = JsonContent.Create(
            new UpdateRolePermissionsRequest(permissionCodes), options: JsonOptions);
        return SendAsync<RolePermissionDto>(message, ct);
    }

    // ---------- plants ----------
    public Task<IReadOnlyList<PlantDto>> GetPlantsAsync(CancellationToken ct = default) =>
        SendAsync<IReadOnlyList<PlantDto>>(Request(HttpMethod.Get, "api/plants"), ct);

    public Task<PlantDto> CreatePlantAsync(CreatePlantRequest request, CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Post, "api/plants");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<PlantDto>(message, ct);
    }

    public Task<PlantDto> UpdatePlantAsync(Guid id, UpdatePlantRequest request, CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Put, $"api/plants/{id}");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<PlantDto>(message, ct);
    }

    public Task DeletePlantAsync(Guid id, CancellationToken ct = default) =>
        SendNoContentAsync(Request(HttpMethod.Delete, $"api/plants/{id}"), ct);

    // ---------- projects ----------
    public Task<PagedResult<ProjectDto>> GetProjectsAsync(string? search = null, string? status = null, CancellationToken ct = default)
    {
        var query = "api/projects?pageSize=200";
        if (!string.IsNullOrWhiteSpace(search))
        {
            query += "&search=" + Uri.EscapeDataString(search);
        }
        if (!string.IsNullOrWhiteSpace(status))
        {
            query += "&status=" + Uri.EscapeDataString(status);
        }
        return SendAsync<PagedResult<ProjectDto>>(Request(HttpMethod.Get, query), ct);
    }

    public Task<ProjectDto> CreateProjectAsync(CreateProjectRequest request, CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Post, "api/projects");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<ProjectDto>(message, ct);
    }

    public Task<ProjectDto> UpdateProjectAsync(Guid id, UpdateProjectRequest request, CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Put, $"api/projects/{id}");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<ProjectDto>(message, ct);
    }

    public Task ArchiveProjectAsync(Guid id, CancellationToken ct = default) =>
        SendNoContentAsync(Request(HttpMethod.Delete, $"api/projects/{id}"), ct);

    // ---------- project members ----------
    public Task<IReadOnlyList<ProjectMemberDto>> GetProjectMembersAsync(
        Guid projectId,
        CancellationToken ct = default) =>
        SendAsync<IReadOnlyList<ProjectMemberDto>>(
            Request(HttpMethod.Get, $"api/projects/{projectId}/members"), ct);

    public Task<ProjectMemberDto> AddProjectMemberAsync(
        Guid projectId,
        UpsertProjectMemberRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Post, $"api/projects/{projectId}/members");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<ProjectMemberDto>(message, ct);
    }

    public Task<ProjectMemberDto> UpdateProjectMemberAsync(
        Guid projectId,
        Guid userId,
        UpsertProjectMemberRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Put, $"api/projects/{projectId}/members/{userId}");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<ProjectMemberDto>(message, ct);
    }

    public Task RemoveProjectMemberAsync(Guid projectId, Guid userId, CancellationToken ct = default) =>
        SendNoContentAsync(Request(HttpMethod.Delete, $"api/projects/{projectId}/members/{userId}"), ct);

    public Task<IReadOnlyList<ProjectMemberDto>> BulkGrantProjectMembersAsync(
        Guid projectId,
        BulkGrantProjectMembersRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Post, $"api/projects/{projectId}/members/bulk");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<IReadOnlyList<ProjectMemberDto>>(message, ct);
    }

    // ---------- dictionaries ----------
    public Task<IReadOnlyList<DictionaryTypeDto>> GetDictionaryTypesAsync(CancellationToken ct = default) =>
        SendAsync<IReadOnlyList<DictionaryTypeDto>>(Request(HttpMethod.Get, "api/dictionaries/types"), ct);

    public Task<DictionaryTypeDto> CreateDictionaryTypeAsync(CreateDictionaryTypeRequest request, CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Post, "api/dictionaries/types");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<DictionaryTypeDto>(message, ct);
    }

    public Task<DictionaryTypeDto> UpdateDictionaryTypeAsync(Guid id, UpdateDictionaryTypeRequest request, CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Put, $"api/dictionaries/types/{id}");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<DictionaryTypeDto>(message, ct);
    }

    public Task DeleteDictionaryTypeAsync(Guid id, CancellationToken ct = default) =>
        SendNoContentAsync(Request(HttpMethod.Delete, $"api/dictionaries/types/{id}"), ct);

    public Task<IReadOnlyList<DictionaryItemDto>> GetDictionaryItemsAsync(string typeCode, CancellationToken ct = default) =>
        SendAsync<IReadOnlyList<DictionaryItemDto>>(
            Request(HttpMethod.Get, $"api/dictionaries/types/{Uri.EscapeDataString(typeCode)}/items"), ct);

    public Task<DictionaryItemDto> CreateDictionaryItemAsync(string typeCode, CreateDictionaryItemRequest request, CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Post, $"api/dictionaries/types/{Uri.EscapeDataString(typeCode)}/items");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<DictionaryItemDto>(message, ct);
    }

    public Task<DictionaryItemDto> UpdateDictionaryItemAsync(Guid id, UpdateDictionaryItemRequest request, CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Put, $"api/dictionaries/items/{id}");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<DictionaryItemDto>(message, ct);
    }

    public Task DeleteDictionaryItemAsync(Guid id, CancellationToken ct = default) =>
        SendNoContentAsync(Request(HttpMethod.Delete, $"api/dictionaries/items/{id}"), ct);

    // ---------- PBS ----------
    public Task<IReadOnlyList<PbsNodeDto>> GetPbsNodesAsync(Guid plantId, CancellationToken ct = default) =>
        SendAsync<IReadOnlyList<PbsNodeDto>>(
            Request(HttpMethod.Get, $"api/plants/{plantId}/pbs"), ct);

    public Task<PbsNodeDto> CreatePbsNodeAsync(
        Guid plantId,
        CreatePbsNodeRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Post, $"api/plants/{plantId}/pbs");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<PbsNodeDto>(message, ct);
    }

    public Task<PbsNodeDto> UpdatePbsNodeAsync(
        Guid id,
        UpdatePbsNodeRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Put, $"api/pbs/{id}");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<PbsNodeDto>(message, ct);
    }

    public Task DeletePbsNodeAsync(Guid id, CancellationToken ct = default) =>
        SendNoContentAsync(Request(HttpMethod.Delete, $"api/pbs/{id}"), ct);

    public Task<PbsNodeDto> CreateUnitChildAsync(
        Guid unitId,
        CreateUnitChildRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Post, $"api/units/{unitId}/pbs-children");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<PbsNodeDto>(message, ct);
    }

    public Task<PbsNodeDto> UpdateUnitChildAsync(
        Guid unitId,
        Guid id,
        UpdateUnitChildRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Put, $"api/units/{unitId}/pbs-children/{id}");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<PbsNodeDto>(message, ct);
    }

    // ---------- equipment ----------
    public Task<PagedResult<EquipmentDto>> GetEquipmentsAsync(
        Guid projectId,
        string? search = null,
        string? discipline = null,
        Guid? pbsNodeId = null,
        int pageSize = 500,
        CancellationToken ct = default)
    {
        var query = $"api/projects/{projectId}/equipments?pageSize={pageSize}";
        if (!string.IsNullOrWhiteSpace(search))
        {
            query += "&search=" + Uri.EscapeDataString(search);
        }
        if (!string.IsNullOrWhiteSpace(discipline))
        {
            query += "&discipline=" + Uri.EscapeDataString(discipline);
        }
        if (pbsNodeId is Guid nodeId)
        {
            query += "&pbsNodeId=" + nodeId;
        }
        return SendAsync<PagedResult<EquipmentDto>>(Request(HttpMethod.Get, query), ct);
    }

    public Task<EquipmentDto> GetEquipmentAsync(Guid id, CancellationToken ct = default) =>
        SendAsync<EquipmentDto>(Request(HttpMethod.Get, $"api/equipments/{id}"), ct);

    public Task<EquipmentDto> CreateEquipmentAsync(
        Guid projectId,
        EquipmentUpsertRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Post, $"api/projects/{projectId}/equipments");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<EquipmentDto>(message, ct);
    }

    public Task<NextSequenceDto> GetNextSequenceAsync(
        Guid projectId,
        string prefix,
        string suffix,
        int length,
        CancellationToken ct = default) =>
        SendAsync<NextSequenceDto>(
            Request(
                HttpMethod.Get,
                $"api/projects/{projectId}/equipments/next-sequence" +
                $"?prefix={Uri.EscapeDataString(prefix)}" +
                $"&suffix={Uri.EscapeDataString(suffix)}" +
                $"&length={length}"),
            ct);

    public Task<EquipmentDto> UpdateEquipmentAsync(
        Guid id,
        EquipmentUpsertRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Put, $"api/equipments/{id}");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<EquipmentDto>(message, ct);
    }

    public Task DeleteEquipmentAsync(Guid id, CancellationToken ct = default) =>
        SendNoContentAsync(Request(HttpMethod.Delete, $"api/equipments/{id}"), ct);

    // ---------- equipment specs ----------
    public Task<PagedResult<EquipmentSpecDto>> GetEquipmentSpecsAsync(
        Guid projectId,
        string? search = null,
        Guid? equipmentId = null,
        int pageSize = 500,
        CancellationToken ct = default)
    {
        var query = $"api/projects/{projectId}/specs?pageSize={pageSize}";
        if (!string.IsNullOrWhiteSpace(search))
        {
            query += "&search=" + Uri.EscapeDataString(search);
        }
        if (equipmentId is Guid filterEquipmentId)
        {
            query += "&equipmentId=" + filterEquipmentId;
        }
        return SendAsync<PagedResult<EquipmentSpecDto>>(Request(HttpMethod.Get, query), ct);
    }

    public Task<EquipmentSpecDto> CreateEquipmentSpecAsync(
        Guid equipmentId,
        EquipmentSpecUpsertRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Post, $"api/equipments/{equipmentId}/specs");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<EquipmentSpecDto>(message, ct);
    }

    public Task<EquipmentSpecDto> UpdateEquipmentSpecAsync(
        Guid id,
        EquipmentSpecUpsertRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Put, $"api/specs/{id}");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<EquipmentSpecDto>(message, ct);
    }

    public Task DeleteEquipmentSpecAsync(Guid id, CancellationToken ct = default) =>
        SendNoContentAsync(Request(HttpMethod.Delete, $"api/specs/{id}"), ct);

    // ---------- 通用选项字典 ----------
    public Task<IReadOnlyList<OptionDictionaryDto>> GetOptionDictionariesAsync(
        bool activeOnly = false,
        CancellationToken ct = default) =>
        SendAsync<IReadOnlyList<OptionDictionaryDto>>(
            Request(HttpMethod.Get, $"api/option-dictionaries?activeOnly={activeOnly}"), ct);

    public Task<OptionDictionaryDto> CreateOptionDictionaryAsync(
        OptionDictionaryUpsertRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Post, "api/option-dictionaries");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<OptionDictionaryDto>(message, ct);
    }

    public Task<OptionDictionaryDto> UpdateOptionDictionaryAsync(
        Guid id,
        OptionDictionaryUpsertRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Put, $"api/option-dictionaries/{id}");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<OptionDictionaryDto>(message, ct);
    }

    public Task DeleteOptionDictionaryAsync(Guid id, CancellationToken ct = default) =>
        SendNoContentAsync(Request(HttpMethod.Delete, $"api/option-dictionaries/{id}"), ct);

    // ---------- 规格书参数库与模板（管理端） ----------
    public Task<IReadOnlyList<SpecParameterDefinitionDto>> GetSpecParametersAsync(
        bool includeInactive = true,
        string? search = null,
        CancellationToken ct = default)
    {
        var query = $"api/spec-parameters?includeInactive={includeInactive}";
        if (!string.IsNullOrWhiteSpace(search))
        {
            query += "&search=" + Uri.EscapeDataString(search);
        }
        return SendAsync<IReadOnlyList<SpecParameterDefinitionDto>>(
            Request(HttpMethod.Get, query), ct);
    }

    public Task<SpecParameterDefinitionDto> CreateSpecParameterAsync(
        SpecParameterUpsertRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Post, "api/spec-parameters");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<SpecParameterDefinitionDto>(message, ct);
    }

    public Task<SpecParameterDefinitionDto> UpdateSpecParameterAsync(
        Guid id,
        SpecParameterUpsertRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Put, $"api/spec-parameters/{id}");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<SpecParameterDefinitionDto>(message, ct);
    }

    public Task DeleteSpecParameterAsync(Guid id, CancellationToken ct = default) =>
        SendNoContentAsync(Request(HttpMethod.Delete, $"api/spec-parameters/{id}"), ct);

    public Task<IReadOnlyList<SpecTemplateDto>> GetSpecTemplatesAsync(
        bool activeOnly = false,
        CancellationToken ct = default) =>
        SendAsync<IReadOnlyList<SpecTemplateDto>>(
            Request(HttpMethod.Get, $"api/spec-templates?activeOnly={activeOnly}"), ct);

    public Task<SpecTemplateDto> CreateSpecTemplateAsync(
        SpecTemplateUpsertRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Post, "api/spec-templates");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<SpecTemplateDto>(message, ct);
    }

    public Task<SpecTemplateDto> UpdateSpecTemplateAsync(
        Guid id,
        SpecTemplateUpsertRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Put, $"api/spec-templates/{id}");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<SpecTemplateDto>(message, ct);
    }

    public Task DeleteSpecTemplateAsync(Guid id, CancellationToken ct = default) =>
        SendNoContentAsync(Request(HttpMethod.Delete, $"api/spec-templates/{id}"), ct);

    // ---------- materials ----------
    public Task<PagedResult<MaterialItemDto>> GetMaterialsAsync(
        Guid projectId,
        string? search = null,
        Guid? equipmentId = null,
        int pageSize = 500,
        CancellationToken ct = default)
    {
        var query = $"api/projects/{projectId}/materials?pageSize={pageSize}";
        if (!string.IsNullOrWhiteSpace(search))
        {
            query += "&search=" + Uri.EscapeDataString(search);
        }
        if (equipmentId is Guid filterEquipmentId)
        {
            query += "&equipmentId=" + filterEquipmentId;
        }
        return SendAsync<PagedResult<MaterialItemDto>>(Request(HttpMethod.Get, query), ct);
    }

    public Task<MaterialItemDto> CreateMaterialAsync(
        Guid projectId,
        MaterialItemUpsertRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Post, $"api/projects/{projectId}/materials");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<MaterialItemDto>(message, ct);
    }

    public Task<MaterialItemDto> UpdateMaterialAsync(
        Guid id,
        MaterialItemUpsertRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Put, $"api/materials/{id}");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<MaterialItemDto>(message, ct);
    }

    public Task DeleteMaterialAsync(Guid id, CancellationToken ct = default) =>
        SendNoContentAsync(Request(HttpMethod.Delete, $"api/materials/{id}"), ct);

    public Task<IReadOnlyList<SwitchModelDto>> GetSwitchModelsAsync(
        bool activeOnly = false,
        CancellationToken ct = default) =>
        SendAsync<IReadOnlyList<SwitchModelDto>>(
            Request(HttpMethod.Get, $"api/switch-models?activeOnly={activeOnly.ToString().ToLowerInvariant()}"),
            ct);

    public Task<SwitchModelDto> CreateSwitchModelAsync(
        SwitchModelUpsertRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Post, "api/switch-models");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<SwitchModelDto>(message, ct);
    }

    public Task<SwitchModelDto> UpdateSwitchModelAsync(
        Guid id,
        SwitchModelUpsertRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Put, $"api/switch-models/{id}");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<SwitchModelDto>(message, ct);
    }

    public Task<SwitchModelDto> ToggleSwitchModelActiveAsync(
        Guid id,
        CancellationToken ct = default) =>
        SendAsync<SwitchModelDto>(
            Request(HttpMethod.Post, $"api/switch-models/{id}/toggle-active"), ct);

    public Task DeleteSwitchModelAsync(Guid id, CancellationToken ct = default) =>
        SendNoContentAsync(Request(HttpMethod.Delete, $"api/switch-models/{id}"), ct);

    public Task<IReadOnlyList<TelecomRoomDto>> GetTelecomRoomsAsync(
        Guid projectId,
        CancellationToken ct = default) =>
        SendAsync<IReadOnlyList<TelecomRoomDto>>(
            Request(HttpMethod.Get, $"api/projects/{projectId}/telecom-rooms"), ct);

    public Task<TelecomRoomDto> CreateTelecomRoomAsync(
        Guid projectId,
        TelecomRoomUpsertRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Post, $"api/projects/{projectId}/telecom-rooms");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<TelecomRoomDto>(message, ct);
    }

    public Task<TelecomRoomDto> UpdateTelecomRoomAsync(
        Guid id,
        TelecomRoomUpsertRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Put, $"api/telecom-rooms/{id}");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<TelecomRoomDto>(message, ct);
    }

    public Task DeleteTelecomRoomAsync(Guid id, CancellationToken ct = default) =>
        SendNoContentAsync(Request(HttpMethod.Delete, $"api/telecom-rooms/{id}"), ct);

    public Task<NumberingRuleDto> GetNumberingRuleAsync(
        Guid projectId,
        CancellationToken ct = default) =>
        SendAsync<NumberingRuleDto>(
            Request(HttpMethod.Get, $"api/projects/{projectId}/numbering-rule"), ct);

    public Task<NumberingRuleDto> SaveNumberingRuleAsync(
        Guid projectId,
        UpsertNumberingRuleRequest request,
        CancellationToken ct = default)
    {
        var message = Request(HttpMethod.Put, $"api/projects/{projectId}/numbering-rule");
        message.Content = JsonContent.Create(request, options: JsonOptions);
        return SendAsync<NumberingRuleDto>(message, ct);
    }
}
