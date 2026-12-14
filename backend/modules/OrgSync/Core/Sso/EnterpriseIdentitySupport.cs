using System.Text.Json;

using MudAdmin.Api.Contracts.OrgSync;
using MudAdmin.Modules.OrgSync.Options;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.OrgSync.Sso;

/// <summary>
/// 企业登录公共件：同步源凭据解析、来源拆分、查询串拼接与平台响应读取。
/// 密钥只经 <see cref="OrgSyncSourceConnection"/> 内存传递，禁止写入异常文案与日志。
/// </summary>
internal static class EnterpriseIdentitySupport
{
    /// <summary>带源标识分隔符：provider 或 provider:syncSourceId。</summary>
    public const char SourceSeparator = ':';

    /// <summary>取 provider 前缀（source 按 ':' 拆分的首段）。</summary>
    public static string ProviderOf(string source) => source.Split(SourceSeparator, 2)[0];

    /// <summary>是否显式指定了同步源。</summary>
    public static bool HasSourceSuffix(string source) => source.Contains(SourceSeparator);

    /// <summary>
    /// 解析同步源连接参数；未命中（未配置/已停用）即视为该平台暂不支持。
    /// 兼容回退（justauth.type.{provider}）由 SocialAuthProvider 在未命中时处理。
    /// </summary>
    public static async Task<OrgSyncSourceConnection> RequireConnectionAsync(IOrgSyncSourceConnector connector,
        string source, CancellationToken ct)
    {
        var trimmed = source.Trim();
        if (await connector.ResolveAsync(trimmed, ct) is { } connection)
        {
            return connection;
        }

        throw new ServiceException(HasSourceSuffix(trimmed)
            ? $"{trimmed} 平台账号暂不支持（同步源未配置或已停用）"
            : $"{ProviderOf(trimmed)}平台账号暂不支持（同步源未配置，且无 justauth 兼容配置）");
    }

    /// <summary>回调地址未配置时直接拒绝，避免拼出三方后台未登记的跳转。</summary>
    public static void EnsureRedirectUri(OrgSyncSourceConnection connection)
    {
        if (string.IsNullOrWhiteSpace(connection.RedirectUri))
        {
            throw new ServiceException(
                $"企业登录回调地址未配置（{OrgSyncOptions.SectionName}:{nameof(OrgSyncOptions.SsoCallbackUrl)}），无法发起 {connection.Provider} 授权");
        }
    }

    /// <summary>拼接查询串（逐项 URL 转义；值为空仍保留键，便于三方按参数存在性判定）。</summary>
    public static string BuildQuery(IEnumerable<KeyValuePair<string, string?>> pairs)
        => string.Join("&", pairs.Where(p => p.Key.Length > 0)
            .Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value ?? string.Empty)}"));

    /// <summary>读取响应 JSON；非 2xx 先报 HTTP 状态，解析失败报格式错误。</summary>
    public static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response, string action,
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

    /// <summary>
    /// 读取响应 JSON（不校验 HTTP 状态）：钉钉等平台的错误详情放在响应体，
    /// 先解析业务码再决定是否回退到 HTTP 状态文案。
    /// </summary>
    public static async Task<JsonElement> ReadJsonBodyAsync(HttpResponseMessage response, string action,
        CancellationToken ct)
    {
        var body = await response.Content.ReadAsStringAsync(ct);
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new ServiceException($"{action}失败：HTTP {(int)response.StatusCode}");
        }
    }

    /// <summary>读取字符串字段（对象外/非字符串一律视为缺失）。</summary>
    public static string? GetString(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
           value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    public static string? FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    /// <summary>
    /// 校验平台业务错误码：数字 0 / 字符串 "0" / 缺省均视为成功，其余抛业务异常。
    /// </summary>
    public static void EnsureSuccess(JsonElement root, string action, string codeProperty, string messageProperty)
    {
        if (!root.TryGetProperty(codeProperty, out var code))
        {
            return;
        }

        var succeeded = code.ValueKind switch
        {
            JsonValueKind.Number => code.TryGetInt64(out var numeric) && numeric == 0,
            JsonValueKind.String => string.IsNullOrEmpty(code.GetString()) || code.GetString() == "0",
            _ => true
        };
        if (!succeeded)
        {
            // 平台错误码与描述一并透出，便于运维按码定位
            throw new ServiceException(
                $"{action}失败：{ReadMessage(root, messageProperty)}（{codeProperty}={code.GetRawText()}）");
        }
    }

    private static string ReadMessage(JsonElement root, string messageProperty)
        => root.TryGetProperty(messageProperty, out var msg) && msg.ValueKind == JsonValueKind.String
            ? msg.GetString() ?? "未知错误"
            : "未知错误";
}
