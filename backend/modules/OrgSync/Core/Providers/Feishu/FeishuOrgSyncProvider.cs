using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using MudAdmin.Modules.OrgSync.Application.Ports;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.OrgSync.Providers.Feishu;

/// <summary>
/// 飞书通讯录 Provider（HTTP 直连开放平台）：租户令牌自动获取，部门按父分页、用户按部门分页。
/// 外部 id 统一采用 open_id 体系；凭据只从连接参数读取，不落日志。
/// </summary>
public sealed class FeishuOrgSyncProvider(
    IHttpClientFactory httpClientFactory,
    ILogger<FeishuOrgSyncProvider> logger) : IOrgSyncProvider
{
    /// <summary>Provider 编码</summary>
    public const string Code = "feishu";

    /// <summary>命名 HttpClient（由模块注册，15s 超时 + 标准弹性）</summary>
    public const string HttpClientName = "org-sync-feishu";

    private const string BaseUrl = "https://open.feishu.cn/open-apis";

    private const int PageSize = 100;

    private const int MaxUsersPerDept = 5000;

    /// <summary>飞书根部门外部 id</summary>
    private const string RootDeptId = "0";

    private readonly HttpClient _httpClient = httpClientFactory.CreateClient(HttpClientName);

    public string ProviderCode => Code;

    /// <summary>连通性探针：仅验证凭据与租户令牌获取。</summary>
    public async Task ProbeAsync(OrgSyncProviderConnection connection, CancellationToken ct = default)
    {
        var token = await GetTenantAccessTokenAsync(connection, ct);
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ServiceException("飞书租户令牌获取失败，请检查 appId/appSecret");
        }
    }

    public async Task<OrgSnapshot> FetchChunkAsync(OrgSyncProviderConnection connection, string? pageToken,
        CancellationToken ct = default)
    {
        var token = await GetTenantAccessTokenAsync(connection, ct);
        var deptPage = await GetDeptsPageAsync(token, pageToken, ct);

        var users = new List<OrgUserNode>();
        foreach (var dept in deptPage.Items.Where(d => d.Enabled))
        {
            users.AddRange(await GetUsersOfDeptAsync(token, dept.ExternalDeptId, ct));
        }

        return new OrgSnapshot(deptPage.Items, users, deptPage.HasMore ? deptPage.PageToken : null);
    }

    private async Task<string> GetTenantAccessTokenAsync(OrgSyncProviderConnection connection,
        CancellationToken ct)
    {
        var payload = JsonContent.Create(new { app_id = connection.AppId, app_secret = connection.AppSecret });
        using var response = await _httpClient.PostAsync($"{BaseUrl}/auth/v3/tenant_access_token/internal",
            payload, ct);
        var json = await ReadJsonAsync(response, "获取租户访问令牌", ct);
        var code = json.GetProperty("code").GetInt32();
        if (code != 0)
        {
            throw new ServiceException($"飞书令牌接口返回失败：{ReadMsg(json)}");
        }

        return json.GetProperty("data").GetProperty("tenant_access_token").GetString() ?? string.Empty;
    }

    private async Task<ApiPage<OrgDeptNode>> GetDeptsPageAsync(string token, string? pageToken,
        CancellationToken ct)
    {
        var url = $"{BaseUrl}/contact/v3/departments?parent_department_id={RootDeptId}&fetch_child=false" +
                  $"&page_size={PageSize}";
        if (!string.IsNullOrEmpty(pageToken))
        {
            url += $"&page_token={Uri.EscapeDataString(pageToken)}";
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _httpClient.SendAsync(request, ct);
        var json = await ReadJsonAsync(response, "拉取部门", ct);
        var data = json.GetProperty("data");

        var items = new List<OrgDeptNode>();
        foreach (var item in data.GetProperty("departments").EnumerateArray())
        {
            var externalId = FirstNonEmpty(item, "open_department_id", "department_id");
            if (externalId.Length == 0)
            {
                continue;
            }

            items.Add(new OrgDeptNode(
                ExternalDeptId: externalId,
                ParentExternalDeptId: FirstNonEmpty(item, "parent_department_id"),
                Name: item.TryGetProperty("name", out var name) ? name.GetString() ?? string.Empty : string.Empty,
                OrderNum: item.TryGetProperty("order", out var order) && int.TryParse(order.GetString(), out var o)
                    ? o
                    : 0,
                LeaderExternalUserId: GetStringOrNull(item, "leader_user_id"),
                Phone: null,
                Email: null,
                Enabled: !item.TryGetProperty("status", out var status) ||
                         !status.TryGetProperty("is_deleted", out var deleted) || deleted.GetBoolean() == false));
        }

        var hasMore = data.TryGetProperty("has_more", out var more) && more.GetBoolean();
        var nextToken = data.TryGetProperty("page_token", out var tokenProp) &&
                        tokenProp.ValueKind == JsonValueKind.String
            ? tokenProp.GetString()
            : null;
        return new ApiPage<OrgDeptNode>(items, hasMore, nextToken);
    }

    private async Task<IReadOnlyList<OrgUserNode>> GetUsersOfDeptAsync(string token, string openDeptId,
        CancellationToken ct)
    {
        var result = new List<OrgUserNode>();
        string? pageToken = null;
        do
        {
            var url = $"{BaseUrl}/contact/v3/users/find_by_department?department_id={Uri.EscapeDataString(openDeptId)}" +
                      $"&page_size={PageSize}";
            if (!string.IsNullOrEmpty(pageToken))
            {
                url += $"&page_token={Uri.EscapeDataString(pageToken)}";
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await _httpClient.SendAsync(request, ct);
            var json = await ReadJsonAsync(response, "拉取部门用户", ct);
            var data = json.GetProperty("data");

            if (data.TryGetProperty("items", out var items))
            {
                foreach (var item in items.EnumerateArray())
                {
                    var node = MapUser(item);
                    if (node is not null)
                    {
                        result.Add(node);
                    }
                }
            }

            var hasMore = data.TryGetProperty("has_more", out var more) && more.GetBoolean();
            pageToken = data.TryGetProperty("page_token", out var tokenProp) &&
                        tokenProp.ValueKind == JsonValueKind.String
                ? tokenProp.GetString()
                : null;
            if (!hasMore)
            {
                break;
            }
        } while (!string.IsNullOrEmpty(pageToken) && result.Count <= MaxUsersPerDept);

        return result;
    }

    private static OrgUserNode? MapUser(JsonElement item)
    {
        var externalId = FirstNonEmpty(item, "user_id", "open_id");
        if (externalId.Length == 0)
        {
            return null;
        }

        var status = item.TryGetProperty("status", out var s) ? s : default;
        var removed = status.ValueKind == JsonValueKind.Object &&
                      (GetBool(status, "is_resigned") || GetBool(status, "is_exited") ||
                       GetBool(status, "is_unjoin"));
        var enabled = !removed && !(status.ValueKind == JsonValueKind.Object &&
                                   GetBool(status, "is_frozen"));

        var deptIds = new List<string>();
        if (item.TryGetProperty("department_ids", out var depts))
        {
            foreach (var dept in depts.EnumerateArray())
            {
                if (dept.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(dept.GetString()))
                {
                    deptIds.Add(dept.GetString()!);
                }
            }
        }

        var userName = DeriveUserName(item, externalId);
        return new OrgUserNode(
            ExternalUserId: externalId,
            UnionId: GetStringOrNull(item, "union_id"),
            UserName: userName,
            NickName: FirstNonEmpty(GetStringOrNull(item, "nickname"), GetStringOrNull(item, "name"), externalId),
            EmployeeNo: GetStringOrNull(item, "employee_no"),
            Email: GetStringOrNull(item, "email"),
            PhoneNumber: GetStringOrNull(item, "mobile"),
            Gender: item.TryGetProperty("gender", out var gender) && gender.TryGetInt32(out var g)
                ? g switch { 1 => "0", 2 => "1", _ => null }
                : null,
            AvatarUrl: null,
            DeptExternalIds: deptIds,
            ManagerExternalUserId: GetStringOrNull(item, "leader_user_id"),
            Enabled: enabled,
            RemovedInSource: removed);
    }

    private static string DeriveUserName(JsonElement item, string externalId)
    {
        var email = GetStringOrNull(item, "email");
        if (!string.IsNullOrWhiteSpace(email) && email!.Contains('@'))
        {
            return email.Split('@')[0];
        }

        return FirstNonEmpty(GetStringOrNull(item, "employee_no"), GetStringOrNull(item, "nickname"),
            GetStringOrNull(item, "name"), externalId);
    }

    private static bool GetBool(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
           value.ValueKind == JsonValueKind.True;

    private static string? GetStringOrNull(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
           value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string FirstNonEmpty(JsonElement element, params string[] names)
        => names.Select(name => GetStringOrNull(element, name)).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))
            ?? string.Empty;

    private static string? FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response, string action,
        CancellationToken ct)
    {
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new ServiceException($"{action}失败：HTTP {(int)response.StatusCode}");
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement.Clone();
            if (root.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.Number &&
                code.GetInt32() != 0)
            {
                throw new ServiceException($"{action}失败：{ReadMsg(root)}");
            }
            return root;
        }
        catch (JsonException)
        {
            throw new ServiceException($"{action}失败：响应不是合法 JSON");
        }
    }

    private static string ReadMsg(JsonElement root)
        => root.TryGetProperty("msg", out var msg) ? msg.GetString() ?? "未知错误" : "未知错误";

    private readonly record struct ApiPage<T>(IReadOnlyList<T> Items, bool HasMore, string? PageToken);
}
