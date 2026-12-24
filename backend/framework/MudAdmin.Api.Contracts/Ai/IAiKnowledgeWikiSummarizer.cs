namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// Wiki 摘要请求：文档级传 <paramref name="SectionTitle"/> = null，章节级传章节标题。
/// 实现内部按字符预算截断正文，调用方不重复截断。
/// </summary>
public sealed record AiKnowledgeWikiRequest(
    long OwnerUserId,
    string Title,
    string Content,
    string? SectionTitle);

/// <summary>单条摘要结果；字段为空表示未产出（模型不可用或内容不足），附注记说明原因。</summary>
public sealed record AiKnowledgeWikiResult(
    string? Summary,
    string? Keywords,
    string? Note);

/// <summary>
/// 知识编译期 Wiki 摘要端口：结构树节点摘要与关键词的唯一产出入口。
/// 实现由 <c>MudAdmin.AI</c> 提供并注册进执行端最小装配，保证 JobWorker 可解析；
/// 无论成功与否都不抛业务异常，失败返回空字段与注记，编译继续。
/// </summary>
public interface IAiKnowledgeWikiSummarizer
{
    Task<AiKnowledgeWikiResult> SummarizeAsync(AiKnowledgeWikiRequest request, CancellationToken ct = default);
}
