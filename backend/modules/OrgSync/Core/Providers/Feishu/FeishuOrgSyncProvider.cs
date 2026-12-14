using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using MudAdmin.Modules.OrgSync.Application;
using MudAdmin.Modules.OrgSync.Application.Ports;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.OrgSync.Providers.Feishu;

/// <summary>
/// 飞书通讯录 Provider（HTTP 直连开放平台）：租户令牌自动获取，部门按父 BFS 全量、用户按部门分页。
/// 用户外部 id 取 user_id（缺失回退 open_id），与扫码登录 authen/v1 换出的外部键同源；凭据只从连接参数读取，不落日志。
/// </summary>
public sealed class FeishuOrgSyncProvider(
    IHttpClientFactory httpClientFactory,
    ILogger<FeishuOrgSyncProvider> logger) : IOrgSyncProvider
{
    /// <summary>Provider 编码</summary>
    public const string Code = "feishu";

    /// <summary>命名 HttpClient（由模块注册，仅设置 15s 超时；重试由 Job 重试策略负责）</summary>
    public const string HttpClientName = "org-sync-feishu";

    private const string BaseUrl = "https://open.feishu.cn/open-apis";

    /// <summary>开放平台部门/用户分页上限为 50</summary>
    private const int PageSize = 50;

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
        var depts = await FetchAllDeptsAsync(token, ct);

        var users = new List<OrgUserNode>();
        foreach (var dept in depts.Where(d => d.Enabled))
        {
            users.AddRange(await GetUsersOfDeptAsync(token, dept.ExternalDeptId, ct));
        }

        // 开放平台部门按父分页、用户按部门分页，单页契约装不下整棵树：一次快照返回全量并归并跨部门重复用户
        return new OrgSnapshot(OrgSnapshotMerger.MergeDepts(depts), OrgSnapshotMerger.MergeUsers(users), null);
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

    /// <summary>从根部门按父分页 BFS 全量拉取部门树（开放平台仅提供子部门分页接口）。</summary>
    private async Task<IReadOnlyList<OrgDeptNode>> FetchAllDeptsAsync(string token, CancellationToken ct)
    {
        var result = new List<OrgDeptNode>();
        var queue = new Queue<string>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        queue.Enqueue(RootDeptId);

        while (queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var parentId = queue.Dequeue();
            if (!visited.Add(parentId))
            {
                continue;
            }

            string? pageToken = null;
            var hasMore = false;
            do
            {
                var url = $"{BaseUrl}/contact/v3/departments/{Uri.EscapeDataString(parentId)}/children" +
                          $"?department_id_type=open_department_id&page_size={PageSize}";
                if (!string.IsNullOrEmpty(pageToken))
                {
                    url += $"&page_token={Uri.EscapeDataString(pageToken)}";
                }

                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var response = await _httpClient.SendAsync(request, ct);
                var json = await ReadJsonAsync(response, "拉取子部门", ct);
                var data = json.GetProperty("data");

                foreach (var item in data.GetProperty("departments").EnumerateArray())
                {
                    var externalId = FirstNonEmpty(item, "open_department_id", "department_id");
                    if (externalId.Length == 0)
                    {
                        continue;
                    }

                    var enabled = !item.TryGetProperty("status", out var status) ||
                                  !status.TryGetProperty("is_deleted", out var deleted) ||
                                  deleted.GetBoolean() == false;
                    result.Add(new OrgDeptNode(
                        ExternalDeptId: externalId,
                        ParentExternalDeptId: FirstNonEmpty(item, "parent_department_id"),
                        Name: item.TryGetProperty("name", out var name)
                            ? name.GetString() ?? string.Empty
                            : string.Empty,
                        OrderNum: item.TryGetProperty("order", out var order) &&
                                  int.TryParse(order.GetString(), out var o)
                            ? o
                            : 0,
                        LeaderExternalUserId: GetStringOrNull(item, "leader_user_id"),
                        Phone: null,
                        Email: null,
                        Enabled: enabled));
                    // 已删除部门不再下钻，避免为停用子树发起无谓请求
                    if (enabled)
                    {
                        queue.Enqueue(externalId);
                    }
                }

                hasMore = data.TryGetProperty("has_more", out var more) && more.GetBoolean();
                pageToken = data.TryGetProperty("page_token", out var tokenProp) &&
                            tokenProp.ValueKind == JsonValueKind.String
                    ? tokenProp.GetString()
                    : null;
            } while (hasMore && !string.IsNullOrEmpty(pageToken));
        }

        return result;
    }

    private async Task<IReadOnlyList<OrgUserNode>> GetUsersOfDeptAsync(string token, string openDeptId,
        CancellationToken ct)
    {
        var result = new List<OrgUserNode>();
        string? pageToken = null;
        do
        {
            // 不指定 user_id_type（默认 user_id）：与扫码登录 authen/v1 换出的 user_id 同值，避免登录与同步对不上
            var url = $"{BaseUrl}/contact/v3/users/find_by_department?department_id={Uri.EscapeDataString(openDeptId)}" +
                      $"&department_id_type=open_department_id&page_size={PageSize}";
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
            PrimaryDeptExternalId: deptIds.FirstOrDefault(),
            ManagerExternalUserId: GetStringOrNull(item, "leader_user_id"),
            Enabled: enabled,
            RemovedInSource: removed);
    }

    /// <summary>
    /// 登录名候选：邮箱本地部分 → 工号 → 昵称 → 姓名 → 外部标识，逐个做账号清洗，
    /// 全部不可用时返回空串，交由账号策略按工号/邮箱/外部标识合成。
    /// </summary>
    private static string DeriveUserName(JsonElement item, string externalId)
    {
        var email = GetStringOrNull(item, "email");
        var emailLocal = !string.IsNullOrWhiteSpace(email) && email!.Contains('@')
            ? email.Split('@')[0]
            : null;

        return FirstClean(emailLocal, GetStringOrNull(item, "employee_no"),
            GetStringOrNull(item, "nickname"), GetStringOrNull(item, "name"), externalId);
    }

    private static string FirstClean(params string?[] values)
    {
        foreach (var value in values)
        {
            var cleaned = OrgSyncAccountPolicy.CleanUserName(value);
            if (cleaned.Length > 0)
            {
                return cleaned;
            }
        }

        return string.Empty;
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
}
