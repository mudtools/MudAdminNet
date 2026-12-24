namespace MudAdmin.AI.Information;

/// <summary>
/// Web 搜索部署级配置（<c>Ai:WebSearch</c>）。与出站目标 <c>Outbound:AiWebSearch</c> 取 AND：
/// 任一处关闭即等价于「不可用」，避免只开一处仍出站。
/// </summary>
public sealed class AiWebSearchOptions
{
    /// <summary>配置节名。</summary>
    public const string SectionName = "Ai:WebSearch";

    /// <summary>能力总开关；false 时工具源不登记真实函数（授权页仍可授权）。</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// 搜索引擎 HTTP 端点（绝对 http/https URL）。留空表示未配置：工具返回可读错误而不出站。
    /// </summary>
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>单次搜索默认/最大命中条数。</summary>
    public int MaxResults { get; set; } = 5;

    /// <summary>单次上游调用超时（秒）。</summary>
    public int TimeoutSeconds { get; set; } = 15;

    /// <summary>校验区间；由 <c>IValidateOptions</c> 在启动期调用。</summary>
    public string? GetValidationError()
    {
        if (MaxResults is <= 0 or > 20)
        {
            return $"{SectionName}:MaxResults 必须在 1~20 之间";
        }
        if (TimeoutSeconds is <= 0 or > 120)
        {
            return $"{SectionName}:TimeoutSeconds 必须在 1~120 之间";
        }
        if (!string.IsNullOrWhiteSpace(Endpoint)
            && (!Uri.TryCreate(Endpoint, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("http" or "https")
                || !string.IsNullOrEmpty(uri.UserInfo)))
        {
            return $"{SectionName}:Endpoint 必须是不带凭据的绝对 http/https URL";
        }

        return null;
    }
}
