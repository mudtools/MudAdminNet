using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.AI.Tools;

/// <summary>
/// 轮级提案槽位（FR-6.5「单轮最多 1 个提案」）：文档、工作流与调度写工具共享同一实例，
/// 模型在同一轮内只能产出一个待确认提案（发起与审批互斥），避免刷屏式提案。
/// 该对象随每次模型尝试新建并作为 <see cref="AiTurnToolScope"/> 的一部分传给工具方法，不再由对话链路重置；
/// 槽位占用用原子交换实现，避免同一轮内并发工具调用重复产出提案。
/// </summary>
public sealed class AiToolProposalState
{
    private int _claimed;
    private AiPendingAction? _pending;

    /// <summary>本轮是否还能产出提案；占用失败返回可读原因</summary>
    public bool TryClaim(out string? reason)
    {
        if (Interlocked.CompareExchange(ref _claimed, 1, 0) != 0)
        {
            reason = "本轮已生成一个提案，请先确认或取消后再试";
            return false;
        }

        reason = null;
        return true;
    }

    /// <summary>提案创建失败时归还槽位，允许模型修正参数后重试</summary>
    public void RollbackClaim() => Interlocked.Exchange(ref _claimed, 0);

    /// <summary>登记本轮已生成的提案（随流下发一次）</summary>
    public void SetPending(AiPendingAction action) => _pending = action;

    /// <summary>当前是否有待确认提案（只读观测，不改变槽位）。</summary>
    public bool HasPending => _pending is not null;

    /// <summary>取走本轮待确认提案；没有则返回 null</summary>
    public AiPendingAction? TakePending()
    {
        var pending = _pending;
        _pending = null;
        return pending;
    }
}
