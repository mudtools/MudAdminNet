namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 知识模块查询增强端口（docs/需求说明-06-AI知识库.md §4.4）：把「改写 / 多查询扩展」从智能体私有能力
/// 变成知识模块可直接调用的显式能力，供召回测试（preview）等无会话链路使用。
/// <para>
/// 与 Application 层的 <c>IQueryExpander</c> 分工：本端口只接收模型键字符串与用户标识，
/// 定义在 Contracts 以免知识模块反向依赖 Application；实现（<c>MudAdmin.Ai</c>）必须复用
/// <c>LlmQueryExpander</c> 的指令解析与结果解析，不得复制第二套 prompt。
/// </para>
/// <para><b>失败语义</b>：模型未配置 / 不支持 / 调用失败一律返回空列表（不抛业务异常），
/// 调用方据此退化为单查询。</para>
/// </summary>
public interface IAiKnowledgeQueryExpander
{
    /// <summary>
    /// 产出检索用变体（不含原问题，已去重截断）。
    /// </summary>
    /// <param name="question">检索问题（已完成多轮改写的问题也可）</param>
    /// <param name="modelKey">
    /// 库级扩展模型键；为空表示取全局默认<b>文本</b>模型（预览无会话语义，不使用会话模型）。
    /// </param>
    /// <param name="userId">
    /// 调用用户标识：配额预扣与用量审计按此归属；&lt;=0 视为系统调用（只做全局开关校验）。
    /// </param>
    /// <param name="maxVariants">变体数上限；&lt;=0 时由实现按全局 <c>Ai:Rag:QueryExpandMaxVariants</c> 决定。</param>
    Task<IReadOnlyList<string>> ExpandAsync(string question, string? modelKey, long userId = 0,
        int maxVariants = 0, CancellationToken ct = default);
}
