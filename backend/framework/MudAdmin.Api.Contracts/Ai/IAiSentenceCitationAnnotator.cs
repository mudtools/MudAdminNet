namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 句级引用归因请求（FR-E.1）：完整答案 + 本轮实际注入片段（按注入顺序即 1 基序号 n）。
/// <see cref="Injected"/> 必须与交给 <see cref="IAiCitationBinder"/> 的集合同源，
/// 保证自动产出的 <c>[ID:n]</c> 与显式 marker 使用同一编号空间。
/// </summary>
public sealed record AiSentenceCitationRequest(
    long UserId,
    string Answer,
    IReadOnlyList<AiChatCitation> Injected);

/// <summary>
/// 句级引用归因端口（ALG-5）：把答案逐句与注入片段做向量相似度比对，产出候选 <c>[ID:n]</c> marker。
/// <para>
/// 只产出候选 marker，统一交由 <see cref="IAiCitationBinder"/> 回库校验与最终重写，
/// 禁止在本端口内做正则改写或自行裁决可见性（FR-E.1 写入点收敛）。
/// </para>
/// </summary>
public interface IAiSentenceCitationAnnotator
{
    Task<string> AnnotateAsync(AiSentenceCitationRequest request, CancellationToken ct = default);
}
