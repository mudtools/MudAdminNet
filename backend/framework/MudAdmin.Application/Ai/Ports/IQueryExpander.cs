namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// Multi-Query 查询扩展（F-29）：一次 LLM 调用产出若干同义/不同视角的检索查询，
/// 由检索器对每个变体各跑一次向量召回后一并进入既有 RRF 融合。
/// <para>
/// 位置说明同 <see cref="IQueryCondenser"/>：请求必须携带智能体当前对话模型，
/// 而 <see cref="AiModelDescriptor"/> 定义在 Application 层。
/// </para>
/// </summary>
public sealed record QueryExpandRequest(
    AiModelDescriptor Model,
    string Query,
    int MaxVariants);

/// <summary>
/// 扩展结果。<paramref name="Queries"/> 已去重且不含原查询；
/// <paramref name="Expanded"/>=false 表示未扩展（开关关闭/降级），此时 <paramref name="Queries"/> 为空。
/// </summary>
public sealed record QueryExpandResult(
    IReadOnlyList<string> Queries,
    bool Expanded,
    string? Reason = null);

/// <summary>
/// 查询扩展端口。实现必须<b>绝不抛出</b>：超时、异常、空输出一律降级为"不扩展"。
/// </summary>
public interface IQueryExpander
{
    Task<QueryExpandResult> ExpandAsync(QueryExpandRequest request, CancellationToken ct = default);
}
