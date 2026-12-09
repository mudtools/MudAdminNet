namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 引用绑定请求（PRD F5.1）：模型答案 + 本轮实际注入的片段集合。
/// <para>
/// <see cref="Injected"/> 必须是「真正进入 prompt 的片段」，按注入顺序即 1 基序号 n——
/// 模型被要求以 <c>[ID:n]</c> 标注来源；越界或不存在的序号在重写时直接删除。
/// </para>
/// </summary>
public sealed record AiCitationBindRequest(
string Answer,
long UserId,
IReadOnlyList<AiChatCitation> Injected);

/// <summary>绑定结果：重写后的答案 + 实际被引用的片段（顺序即最终引用编号）。</summary>
public sealed record AiCitationBindResult(string Answer, IReadOnlyList<AiChatCitation> Citations);

/// <summary>
/// 引用规范与 provenance 绑定端口（PRD F5.1，D5）：
/// 抽取答案中的 <c>[ID:n]</c> → 回库校验分段/文档/库状态与用户可见性 →
/// 把合法 marker 重写为正式引用标记、删除越界 marker，输出真实被引用的片段列表。
/// </summary>
public interface IAiCitationBinder
{
Task<AiCitationBindResult> BindAsync(AiCitationBindRequest request, CancellationToken ct = default);
}
