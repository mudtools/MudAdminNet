using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Ai.Tools;

/// <summary>
/// 轮级提案槽位（FR-6.5「单轮最多 1 个提案」）：文档与工作流写工具共用同一作用域服务，
/// 模型在同一轮内只能产出一个待确认提案（发起与审批互斥），避免刷屏式提案。
/// 每轮开始由对话链路调用 <see cref="BeginTurn"/> 清零；语义与单工具内部计数等价，仅作用域提升。
/// </summary>
public sealed class AiToolProposalState
{
    private bool _claimed;
    private AiPendingAction? _pending;

    /// <summary>本轮是否还能产出提案；占用失败返回可读原因</summary>
    public bool TryClaim(out string? reason)
    {
        if (_claimed)
        {
            reason = "本轮已生成一个提案，请先确认或取消后再试";
            return false;
        }
        _claimed = true;
        reason = null;
        return true;
    }

    /// <summary>提案创建失败时归还槽位，允许模型修正参数后重试</summary>
    public void RollbackClaim() => _claimed = false;

    /// <summary>登记本轮已生成的提案（随流下发一次）</summary>
    public void SetPending(AiPendingAction action) => _pending = action;

    /// <summary>取走本轮待确认提案；没有则返回 null</summary>
    public AiPendingAction? TakePending()
    {
        var pending = _pending;
        _pending = null;
        return pending;
    }

    /// <summary>清空本轮状态（新轮开始时调用）</summary>
    public void BeginTurn()
    {
        _claimed = false;
        _pending = null;
    }
}
