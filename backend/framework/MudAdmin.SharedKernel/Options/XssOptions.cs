namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// XSS 过滤配置（对应源 XssFilter 的 enabled / excludes / urlPatterns，docs/需求说明-01-系统基础设施.md 第 7 级）。
/// 清洗语义是剥离标签而非转义（见 HtmlSanitizer），因此默认作用于 query + form + JSON body。
/// </summary>
public sealed class XssOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Xss";

    /// <summary>是否启用</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>跳过的路径前缀（源端 excludes，如 /resource/oss/download）</summary>
    public string[] ExcludePaths { get; set; } = [];

    /// <summary>是否清洗 query string</summary>
    public bool SanitizeQuery { get; set; } = true;

    /// <summary>是否清洗表单字段</summary>
    public bool SanitizeForm { get; set; } = true;

    /// <summary>是否清洗 JSON 请求体（递归字符串值）</summary>
    public bool SanitizeJsonBody { get; set; } = true;

    /// <summary>参与清洗的最大报文长度（字节），超过只跳过不改写</summary>
    public int MaxBodyBytes { get; set; } = 1024 * 1024;
}
