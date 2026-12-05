namespace MudAdmin.Application.Ai.Ports;

/// <summary>远程文件解析请求：<paramref name="FileName"/> 为空时由 URL 路径或响应头推断。</summary>
public sealed record AiRemoteFileParseRequest(string Url, string? FileName = null);

/// <summary>远程文件解析结果（不落库、不缓存原文）。</summary>
public sealed record AiRemoteFileParseResult(
    bool Success,
    string? Text,
    string? FileName = null,
    bool Truncated = false,
    string? Error = null)
{
    public static AiRemoteFileParseResult Ok(string text, string fileName, bool truncated = false)
        => new(true, text, fileName, truncated);

    public static AiRemoteFileParseResult Fail(string error) => new(false, null, null, false, error);
}

/// <summary>
/// 远程文件解析端口（实现见 MudAdmin.Ai）：
/// 仅支持文本类文档，复用 Contracts 的 <c>IDocumentTextExtractor</c>；
/// 受域名白名单、HTTPS、体积/字符/页数与独立超时约束，失败返回友好中文原因。
/// </summary>
public interface IAiRemoteFileParser
{
    /// <summary>部署开关是否启用（工具目录据此决定是否挂载）</summary>
    bool Enabled { get; }

    /// <summary>下载并抽取远程文件文本</summary>
    Task<AiRemoteFileParseResult> ParseAsync(AiRemoteFileParseRequest request, CancellationToken ct = default);

    /// <summary>工具入口：返回 JSON（成功含 fileName/text/truncated，失败含 error）</summary>
    Task<string> ParseJsonAsync(string url, string? fileName, CancellationToken ct = default);
}
