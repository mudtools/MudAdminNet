namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 通用信息工具名（<c>web_search</c> / <c>web_fetch</c> / <c>query_sql</c>）：契约层唯一真相。
/// <para>
/// 授权目录、工具描述符、运行轨迹聚合与前端契约共用本组常量；全部 RequiresGrant=true，
/// 默认不授予任何角色，超管旁路。Web 系出站一律经 <c>OutboundPolicyGuard</c>（目标 AiWebSearch）。
/// </para>
/// </summary>
public static class AiInformationToolNames
{
    /// <summary>联网搜索（返回命中标题/链接/摘要）</summary>
    public const string WebSearch = "web_search";

    /// <summary>抓取指定 URL 正文（受 Outbound:AiWebSearch 策略约束）</summary>
    public const string WebFetch = "web_fetch";

    /// <summary>只读 SQL 查询（SELECT-only，按数据源 ID 路由）</summary>
    public const string QuerySql = "query_sql";

    /// <summary>全部信息工具名（授权页与轨迹聚合用，区分大小写精确匹配）</summary>
    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        WebSearch,
        WebFetch,
        QuerySql
    };
}
