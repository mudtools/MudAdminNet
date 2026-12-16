namespace MudAdmin.Ai.Tools;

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

    /// <summary>本轮文档读取预算（与通用工具预算互不混算）。</summary>
    public required AiDocumentTurnBudget DocumentBudget { get; init; }
}
