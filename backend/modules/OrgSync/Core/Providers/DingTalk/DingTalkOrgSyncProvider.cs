using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using MudAdmin.Modules.OrgSync.Application;
using MudAdmin.Modules.OrgSync.Application.Ports;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.OrgSync.Providers.DingTalk;

/// <summary>
/// 钉钉通讯录 Provider（HTTP 直连）：access_token 走查询串，部门从根 dept_id=1 逐层 listsub，
/// 用户按部门 cursor 分页拉取，跨部门重复的 unionid 归并部门集合。外部键采用 unionid（R-10），缺失视为数据错误跳过。
/// </summary>
public sealed class DingTalkOrgSyncProvider(
    IHttpClientFactory httpClientFactory,
    ILogger<DingTalkOrgSyncProvider> logger) : IOrgSyncProvider
{
    /// <summary>Provider 编码</summary>
    public const string Code = "dingtalk";

    /// <summary>命名 HttpClient（由模块注册，仅设置 15s 超时；重试由 Job 重试策略负责）</summary>
    public const string HttpClientName = "org-sync-dingtalk";

    private const string BaseUrl = "https://oapi.dingtalk.com";

    /// <summary>钉钉通讯录根部门</summary>
    private const long RootDeptId = 1;

    private const int PageSize = 100;

    private readonly HttpClient _httpClient = httpClientFactory.CreateClient(HttpClientName);

    public string ProviderCode => Code;

    /// <summary>连通性探针：仅验证凭据与应用令牌获取。</summary>
    public async Task ProbeAsync(OrgSyncProviderConnection connection, CancellationToken ct = default)
    {
        var token = await GetAccessTokenAsync(connection, ct);
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ServiceException("钉钉 access_token 获取失败，请检查 appKey（appId）/ appSecret");
        }
    }

    public async Task<OrgSnapshot> FetchChunkAsync(OrgSyncProviderConnection connection, string? pageToken,
        CancellationToken ct = default)
    {
        var token = await GetAccessTokenAsync(connection, ct);
        var depts = await FetchAllDeptsAsync(token, ct);

        var users = new List<OrgUserNode>();
        foreach (var dept in depts.Where(d => d.Enabled))
        {
            users.AddRange(await GetUsersOfDeptAsync(token, dept.ExternalDeptId, ct));
        }

        // 部门树与用户列表内部已全量拉取；同一 unionid 跨部门出现时合并部门集合，Provider 分页契约对上层恒为单页
        return new OrgSnapshot(OrgSnapshotMerger.MergeDepts(depts), OrgSnapshotMerger.MergeUsers(users), null);
    }

    private async Task<string> GetAccessTokenAsync(OrgSyncProviderConnection connection, CancellationToken ct)
    {
        var url = $"{BaseUrl}/gettoken?appkey={Uri.EscapeDataString(connection.AppId)}" +
                  $"&appsecret={Uri.EscapeDataString(connection.AppSecret)}";
        using var response = await _httpClient.GetAsync(url, ct);
        var json = await ReadJsonAsync(response, "获取应用访问令牌", ct);
        EnsureSuccess(json, "获取应用访问令牌");

        return json.GetProperty("access_token").GetString() ?? string.Empty;
    }

    private async Task<IReadOnlyList<OrgDeptNode>> FetchAllDeptsAsync(string token, CancellationToken ct)
    {
        var result = new List<OrgDeptNode>();
        var queue = new Queue<long>();
        var visited = new HashSet<long>();
        queue.Enqueue(RootDeptId);

        while (queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var parentId = queue.Dequeue();
            if (!visited.Add(parentId))
            {
                continue;
            }

            var children = await GetDeptChildrenAsync(token, parentId, ct);
            foreach (var child in children)
            {
                result.Add(child);
                queue.Enqueue(long.Parse(child.ExternalDeptId));
            }
        }

        return result;
    }

    private async Task<IReadOnlyList<OrgDeptNode>> GetDeptChildrenAsync(string token, long parentId,
        CancellationToken ct)
    {
        var url = $"{BaseUrl}/topapi/v2/department/listsub?access_token={Uri.EscapeDataString(token)}";
        using var response = await _httpClient.PostAsJsonAsync(url, new { dept_id = parentId }, ct);
        var json = await ReadJsonAsync(response, "拉取子部门", ct);
        EnsureSuccess(json, "拉取子部门");

        var items = new List<OrgDeptNode>();
        if (!json.TryGetProperty("result", out var result) ||
            !result.TryGetProperty("dept_list", out var list))
        {
            return items;
        }

        foreach (var item in list.EnumerateArray())
        {
            if (!item.TryGetProperty("dept_id", out var idElement) || !idElement.TryGetInt64(out var id))
            {
                continue;
            }

            items.Add(new OrgDeptNode(
                ExternalDeptId: id.ToString(),
                ParentExternalDeptId: item.TryGetProperty("parent_id", out var parent) && parent.TryGetInt64(out var p)
                    ? p.ToString()
                    : null,
                Name: GetString(item, "name") ?? string.Empty,
                OrderNum: item.TryGetProperty("order", out var order) && order.TryGetInt32(out var o) ? o : 0,
                LeaderExternalUserId: null,
                Phone: null,
                Email: null,
                Enabled: true));
        }

        return items;
    }

    private async Task<IReadOnlyList<OrgUserNode>> GetUsersOfDeptAsync(string token, string deptId,
        CancellationToken ct)
    {
        var result = new List<OrgUserNode>();
        var cursor = 0L;
        do
        {
            ct.ThrowIfCancellationRequested();
            var url = $"{BaseUrl}/topapi/v2/user/list?access_token={Uri.EscapeDataString(token)}";
            using var response = await _httpClient.PostAsJsonAsync(url,
                new { dept_id = long.Parse(deptId), cursor, size = PageSize }, ct);
            var json = await ReadJsonAsync(response, "拉取部门用户", ct);
            EnsureSuccess(json, "拉取部门用户");

            if (!json.TryGetProperty("result", out var page))
            {
                break;
            }

            if (page.TryGetProperty("list", out var list))
            {
                foreach (var item in list.EnumerateArray())
                {
                    var node = MapUser(item, deptId);
                    if (node is not null)
                    {
                        result.Add(node);
                    }
                }
            }

            cursor = page.TryGetProperty("next_cursor", out var next) && next.TryGetInt64(out var c) ? c : 0;
        } while (cursor > 0);

        return result;
    }

    private static OrgUserNode? MapUser(JsonElement item, string deptId)
    {
        var externalId = GetString(item, "unionid");
        if (string.IsNullOrWhiteSpace(externalId))
        {
            return null;
        }

        var active = !item.TryGetProperty("active", out var activeElement) ||
                     activeElement.ValueKind != JsonValueKind.False;

        var deptIds = new List<string>();
        foreach (var name in new[] { "dept_id_list", "department_ids" })
        {
            if (!item.TryGetProperty(name, out var depts) || depts.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var dept in depts.EnumerateArray())
            {
                var text = dept.ValueKind == JsonValueKind.Number
                    ? dept.TryGetInt64(out var numeric) ? numeric.ToString() : null
                    : dept.ValueKind == JsonValueKind.String ? dept.GetString() : null;
                if (!string.IsNullOrWhiteSpace(text) && !deptIds.Contains(text))
                {
                    deptIds.Add(text!);
                }
            }
        }

        if (deptIds.Count == 0)
        {
            deptIds.Add(deptId);
        }

        var primaryDeptExternalId = GetIdString(item, "main_dept_id") is { Length: > 0 } main
            ? main
            : deptIds.FirstOrDefault();

        return new OrgUserNode(
            ExternalUserId: externalId,
            UnionId: externalId,
            UserName: DeriveUserName(item, externalId),
            NickName: FirstNonEmpty(GetString(item, "nick"), GetString(item, "name")) ?? externalId,
            EmployeeNo: GetString(item, "job_number"),
            Email: GetString(item, "email"),
            PhoneNumber: GetString(item, "mobile"),
            Gender: GetString(item, "gender") switch { "male" => "0", "female" => "1", _ => null },
            AvatarUrl: GetString(item, "avatarurl"),
            DeptExternalIds: deptIds,
            PrimaryDeptExternalId: primaryDeptExternalId,
            ManagerExternalUserId: ResolveManager(item),
            Enabled: active,
            RemovedInSource: !active);
    }

    /// <summary>
    /// 登录名候选：邮箱本地部分 → userid → 昵称 → 外部标识，逐个做账号清洗，
    /// 全部不可用时返回空串，交由账号策略按工号/邮箱/外部标识合成。
    /// </summary>
    private static string DeriveUserName(JsonElement item, string externalId)
    {
        var email = GetString(item, "email");
        var emailLocal = !string.IsNullOrWhiteSpace(email) && email!.Contains('@')
            ? email.Split('@')[0]
            : null;

        return FirstClean(emailLocal, GetString(item, "userid"), GetString(item, "nick"), externalId);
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

    /// <summary>读取数字或字符串形态的 id 字段（钉钉 main_dept_id 两种形态都可能出现）。</summary>
    private static string GetIdString(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
            ? GetIdString(value)
            : string.Empty;

    private static string GetIdString(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var numeric))
        {
            return numeric.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return element.ValueKind == JsonValueKind.String ? element.GetString() ?? string.Empty : string.Empty;
    }

    /// <summary>
    /// leader_in_dept 在不同接口版本下可能是用户 id 数组，也可能是带 leader 标记的对象数组，
    /// 只取明确出现的用户 id，避免把部门 id 误当汇报线上级。
    /// </summary>
    private static string? ResolveManager(JsonElement item)
    {
        if (!item.TryGetProperty("leader_in_dept", out var leaders) ||
            leaders.ValueKind != JsonValueKind.Array || leaders.GetArrayLength() == 0)
        {
            return null;
        }

        foreach (var leader in leaders.EnumerateArray())
        {
            if (leader.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(leader.GetString()))
            {
                return leader.GetString();
            }

            if (leader.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (var name in new[] { "userid", "leader_userid", "leader" })
            {
                if (leader.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(value.GetString()))
                {
                    return value.GetString();
                }
            }
        }

        return null;
    }

    private static string? GetString(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
           value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string? FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static void EnsureSuccess(JsonElement root, string action)
    {
        if (root.TryGetProperty("errcode", out var code) && code.ValueKind == JsonValueKind.Number &&
            code.GetInt32() != 0)
        {
            throw new ServiceException($"{action}失败：{ReadErrMsg(root)}");
        }
    }

    private static string ReadErrMsg(JsonElement root)
        => root.TryGetProperty("errmsg", out var msg) && msg.ValueKind == JsonValueKind.String
            ? msg.GetString() ?? "未知错误"
            : "未知错误";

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
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new ServiceException($"{action}失败：响应不是合法 JSON");
        }
    }
}
