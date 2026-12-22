using MudAdmin.AI.Chat.Turns;

namespace MudAdmin.AI.Tools;

/// <summary>
/// 每次模型尝试的轮级工具绑定：提案槽位与文档读取预算按尝试新建，
/// 工具服务不再持有当前轮字段，由调用方在构建 <c>AIFunction</c> 闭包时捕获并显式传参。
/// </summary>
public sealed class AiTurnToolScope
{
    public required long UserId { get; init; }

    public required string SessionId { get; init; }

    /// <summary>本轮提案槽位（单轮最多一个待确认提案），每 attempt 一个新实例。</summary>
    public required AiToolProposalState Proposals { get; init; }

    /// <summary>
    /// 预览轮标记（管理端调试预览）：事件落库时会话标识置空，
    /// 避免合成会话 ID 计入「涉及会话数」。默认 false。
    /// </summary>
    public bool Preview { get; init; }

    /// <summary>本轮文档读取预算（与通用工具预算互不混算）。</summary>
    public required AiDocumentTurnBudget DocumentBudget { get; init; }

    /// <summary>本轮技能资源读取预算（与通用/文档预算三者互不混算）。</summary>
    public required AiSkillResourceTurnBudget SkillResourceBudget { get; init; }

    /// <summary>
    /// 本轮技能资源缓存（键 <c>skillVersionId|path</c>）：同一轮重复读取命中缓存，不重复读 OSS/解 ZIP。
    /// 值为（字节数, 已中和边界的文本）；随轮级作用域新建，生命周期严格等于本轮（每次模型尝试重建）。
    /// </summary>
    public required Dictionary<string, (long Bytes, string Content)> SkillResourceCache { get; init; }

    /// <summary>本轮技能引导归因器：装配期登记依赖工具，工具成功调用时按轮去重记事件。</summary>
    public AiSkillGuidanceTracker? SkillGuidance { get; init; }

    /// <summary>
    /// 本轮检索账本（Agentic 模式）：工具命中写入、终帧引用绑定读取；
    /// 每次模型尝试新建，与 <see cref="AiRetrievalLedger"/> 的尝试级生命周期一致。
    /// </summary>
    public required AiRetrievalLedger Retrieval { get; init; }
}
