namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// 操作日志采集策略（配置节 <c>Logs:OperLog</c>）。
/// 除 <see cref="RecordQueries"/> 外只影响「采集什么、留多少」，不决定「是否记录」；
/// 是否记录由 [OperLog] 标记、请求方法与 <see cref="RecordQueries"/> 共同决定。
/// </summary>
public sealed class OperLogOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Logs:OperLog";

    /// <summary>
    /// 是否记录只读查询（GET/HEAD/OPTIONS 与 <c>BusinessType.Query</c>）。
    /// 默认 false：审计只保留写操作，避免页面每次刷新产生多条查询日志、把 180 天表撑大；
    /// 需要「谁查了什么」的合规场景再置 true（查询日志量随访问量线性增长）。
    /// </summary>
    public bool RecordQueries { get; set; }

    /// <summary>响应体采集总开关；false 时任何端点都不记录 json_result</summary>
    public bool CaptureResponse { get; set; } = true;

    /// <summary>请求体采集上限（字符）；受 sys_oper_log.oper_param 列宽 2000 约束</summary>
    public int MaxParamChars { get; set; } = 2000;

    /// <summary>成功响应体采集上限（字符）；成功响应排障价值低，默认只留摘要</summary>
    public int MaxResultChars { get; set; } = 512;

    /// <summary>失败响应体采集上限（字符）；失败路径是排障主战场</summary>
    public int MaxFailureResultChars { get; set; } = 2000;

    /// <summary>追加的敏感字段名（默认清单见 SensitiveFieldMasker.DefaultFields，两者取并集）</summary>
    public string[] SensitiveFields { get; set; } = [];
}
