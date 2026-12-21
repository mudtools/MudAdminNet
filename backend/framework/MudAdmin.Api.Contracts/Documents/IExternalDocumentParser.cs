namespace MudAdmin.Api.Contracts.Documents;

/// <summary>
/// 外部解析器调用请求：目标档位 + 原始字节流 + 归属用户（用量计入 <c>sys_ai_usage</c>，scene=<c>index</c>）。
/// <para><see cref="Content"/> 为只读一次性流，由调用方在调用结束后释放；实现不得缓存或二次定位。</para>
/// </summary>
public sealed record ExternalDocumentParseRequest(
    string Profile,
    long UserId,
    string FileName,
    string? ContentType,
    long Length,
    Stream Content);

/// <summary>
/// 外部文档解析端口（docs/PRD-RAG-01-RAG能力完善方案.md FR-A.3）：MinerU / Docling 两个 HTTP 适配，
/// URL 与令牌由部署注入（<c>Ai:Rag:ExternalParser:*</c>），调用过 <c>OutboundPolicyGuard</c>。
/// <para>
/// 模块只依赖本契约：执行端未装配实现时按本地档降级；档位未配置服务地址时不发请求。
/// 结果与 <see cref="IDocumentTextExtractor"/> 同形态，分段坐标供切块与引用定位复用。
/// </para>
/// <para>实现约定：调用失败返回 <c>Success=false</c> 的结果而不抛业务异常；仅用户取消上抛 <see cref="OperationCanceledException"/>。</para>
/// </summary>
public interface IExternalDocumentParser
{
    /// <summary>该档位是否配置了可用的服务地址（未配置时调用方按本地档降级，不发请求）。</summary>
    bool IsConfigured(string profile);

    /// <summary>调用外部解析器解析文档；失败结果携带面向用户的中文原因。</summary>
    Task<DocumentTextResult> ParseAsync(ExternalDocumentParseRequest request, CancellationToken ct = default);
}

/// <summary>
/// 单次外部解析调用的成本归因事件：适配器只负责发出事件，落库实现由组合根转发到
/// <c>sys_ai_usage</c>（scene=<c>index</c>），避免适配器与模块直接依赖用量端口。
/// </summary>
public readonly record struct ExternalDocumentParseUsage(
    long UserId,
    string Profile,
    long StartedAtTimestamp,
    bool Success);

/// <summary>成本归因回调：<c>CancellationToken</c> 固定为 <see cref="CancellationToken.None"/>（不随请求取消）。</summary>
public delegate Task ExternalDocumentParseUsageHandler(ExternalDocumentParseUsage usage, CancellationToken ct);
