using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.Extensions.Logging;

using MudAdmin.Modules.OrgSync.Application;
using MudAdmin.Modules.OrgSync.Application.Ports;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.OrgSync.Providers.WeCom;

/// <summary>
/// 企业微信通讯录 Provider（HTTP 直连）：应用凭据即 corpid + corpsecret，
/// access_token 走查询串（官方强制），部门一次全量，用户用 user/list?fetch_child=1 整企业一次全量。
/// 外部键采用 userid（R-10）；手机/邮箱在新版应用可能为空，交由账号策略回退。
/// </summary>
public sealed class WeComOrgSyncProvider(
    IHttpClientFactory httpClientFactory,
    ILogger<WeComOrgSyncProvider> logger) : IOrgSyncProvider
{
    /// <summary>Provider 编码</summary>
    public const string Code = "wecom";

    /// <summary>命名 HttpClient（由模块注册，仅设置 15s 超时；重试由 Job 重试策略负责）</summary>
    public const string HttpClientName = "org-sync-wecom";

    private const string BaseUrl = "https://qyapi.weixin.qq.com/cgi-bin";

    /// <summary>企业微信通讯录根部门</summary>
    private const string RootDeptId = "1";

    private readonly HttpClient _httpClient = httpClientFactory.CreateClient(HttpClientName);

    public string ProviderCode => Code;

    /// <summary>连通性探针：仅验证凭据与应用令牌获取。</summary>
    public async Task ProbeAsync(OrgSyncProviderConnection connection, CancellationToken ct = default)
    {
        var token = await GetAccessTokenAsync(connection, ct);
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ServiceException("企业微信 access_token 获取失败，请检查 corpid（appId）/ corpsecret（appSecret）");
        }
    }

    public async Task<OrgSnapshot> FetchChunkAsync(OrgSyncProviderConnection connection, string? pageToken,
        CancellationToken ct = default)
    {
        var token = await GetAccessTokenAsync(connection, ct);
        var depts = await GetDeptsAsync(token, ct);
        var users = await GetUsersAsync(token, ct);

        // 两个接口均为全量返回，不支持分页；页标记恒为空
        return new OrgSnapshot(OrgSnapshotMerger.MergeDepts(depts), OrgSnapshotMerger.MergeUsers(users), null);
    }

    private async Task<string> GetAccessTokenAsync(OrgSyncProviderConnection connection, CancellationToken ct)
    {
        var url = $"{BaseUrl}/gettoken?corpid={Uri.EscapeDataString(connection.AppId)}" +
                  $"&corpsecret={Uri.EscapeDataString(connection.AppSecret)}";
        using var response = await _httpClient.GetAsync(url, ct);
        var json = await ReadJsonAsync(response, "获取应用访问令牌", ct);
        EnsureSuccess(json, "获取应用访问令牌");

        return json.GetProperty("access_token").GetString() ?? string.Empty;
    }

    private async Task<IReadOnlyList<OrgDeptNode>> GetDeptsAsync(string token, CancellationToken ct)
    {
        var url = $"{BaseUrl}/department/list?id=&access_token={Uri.EscapeDataString(token)}";
        using var response = await _httpClient.GetAsync(url, ct);
        var json = await ReadJsonAsync(response, "拉取部门", ct);
        EnsureSuccess(json, "拉取部门");

        var items = new List<OrgDeptNode>();
        foreach (var item in json.GetProperty("department").EnumerateArray())
        {
            var externalId = item.TryGetProperty("id", out var id) && id.TryGetInt64(out var numeric)
                ? numeric.ToString()
                : string.Empty;
            if (externalId.Length == 0)
            {
                continue;
            }

            items.Add(new OrgDeptNode(
                ExternalDeptId: externalId,
                ParentExternalDeptId: item.TryGetProperty("parentid", out var parent) &&
                                      parent.TryGetInt64(out var p)
                    ? p.ToString()
                    : null,
                Name: GetString(item, "name") ?? string.Empty,
                OrderNum: item.TryGetProperty("order", out var order) && order.TryGetInt32(out var o) ? o : 0,
                LeaderExternalUserId: GetString(item, "leader"),
                Phone: null,
                Email: null,
                Enabled: true));
        }

        return items;
    }

    /// <summary>从根部门一次拉取整企业用户详情（fetch_child=1），避免按部门重复拉取同一用户。</summary>
    private async Task<IReadOnlyList<OrgUserNode>> GetUsersAsync(string token, CancellationToken ct)
    {
        var url = $"{BaseUrl}/user/list?department_id={RootDeptId}&fetch_child=1" +
                  $"&access_token={Uri.EscapeDataString(token)}";
        using var response = await _httpClient.GetAsync(url, ct);
        var json = await ReadJsonAsync(response, "拉取部门用户", ct);
        EnsureSuccess(json, "拉取部门用户");

        var result = new List<OrgUserNode>();
        if (!json.TryGetProperty("userlist", out var items))
        {
            return result;
        }

        foreach (var item in items.EnumerateArray())
        {
            var node = MapUser(item);
            if (node is not null)
            {
                result.Add(node);
            }
        }

        return result;
    }

    private static OrgUserNode? MapUser(JsonElement item)
    {
        var externalId = GetString(item, "userid");
        if (string.IsNullOrWhiteSpace(externalId))
        {
            return null;
        }

        var status = GetString(item, "status");
        var removed = status is "5";
        var enabled = status is not ("2" or "5");

        var deptIds = new List<string>();
        if (item.TryGetProperty("department", out var depts))
        {
            foreach (var dept in depts.EnumerateArray())
            {
                var text = GetIdString(dept);
                if (text.Length > 0 && !deptIds.Contains(text))
                {
                    deptIds.Add(text);
                }
            }
        }

        var manager = item.TryGetProperty("direct_leader", out var leaders) &&
                     leaders.ValueKind == JsonValueKind.Array && leaders.GetArrayLength() > 0 &&
                     leaders[0].ValueKind == JsonValueKind.String
            ? leaders[0].GetString()
            : null;

        return new OrgUserNode(
            ExternalUserId: externalId,
            UnionId: null,
            UserName: DeriveUserName(item, externalId),
            NickName: FirstNonEmpty(GetString(item, "name"), GetString(item, "alias")) ?? externalId,
            EmployeeNo: null,
            Email: GetString(item, "email"),
            PhoneNumber: GetString(item, "mobile"),
            Gender: GetString(item, "gender") switch { "1" => "0", "2" => "1", _ => null },
            AvatarUrl: GetString(item, "avatar"),
            DeptExternalIds: deptIds,
            PrimaryDeptExternalId: GetIdString(item, "main_department") is { Length: > 0 } main
                ? main
                : deptIds.FirstOrDefault(),
            ManagerExternalUserId: manager,
            Enabled: enabled,
            RemovedInSource: removed);
    }

    /// <summary>
    /// 登录名候选：邮箱本地部分 → 别名 → 姓名 → 外部标识，逐个做账号清洗，
    /// 全部不可用时返回空串，交由账号策略按工号/邮箱/外部标识合成。
    /// </summary>
    private static string DeriveUserName(JsonElement item, string externalId)
    {
        var email = GetString(item, "email");
        var emailLocal = !string.IsNullOrWhiteSpace(email) && email!.Contains('@')
            ? email.Split('@')[0]
            : null;

        return FirstClean(emailLocal, GetString(item, "alias"), GetString(item, "name"), externalId);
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

    /// <summary>读取数字或字符串形态的 id 字段（企微 main_department 两种形态都可能出现）。</summary>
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
