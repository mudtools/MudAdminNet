using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 实例发起门面：人工发起（业务表单 / 在线表单）、无人工申请人的发起（定时启动 / 消息启动 / 触发器）。
/// <para>
/// 只负责事务边界与用例编排：加载校验交 <see cref="WorkflowStartContextLoader"/>，落库交
/// <see cref="WorkflowStartInstanceWriter"/>，自动发起状态机交 <see cref="WorkflowAutoStartService"/>；
/// 本类不承载业务分支，监听器两段时序由写入器保持。
/// </para>
/// </summary>
public sealed class WorkflowInstanceStarter(
    WorkflowStartContextLoader loader,
    WorkflowStartInstanceWriter writer,
    WorkflowAutoStartService autoStart,
    IUnitOfWork unitOfWork)
{
    /// <summary>业务表单发起入口；在线表单必须先经过共享表单准备管线。</summary>
    public Task<long> StartAsync(FlowStartBo bo, CancellationToken ct)
        => InTransactionAsync(async () =>
            await writer.CreateApplicationInstanceAsync(await loader.LoadHumanStartPlanAsync(bo, null, ct), ct), ct);

    /// <summary>在线表单发起（变量已由准备管线归一化）。</summary>
    public Task<long> StartPreparedAsync(FlowStartBo bo, WorkflowFormStartPreparation preparation,
        CancellationToken ct)
        => InTransactionAsync(async () =>
            await writer.CreateApplicationInstanceAsync(
                await loader.LoadHumanStartPlanAsync(bo, preparation, ct), ct), ct);

    /// <summary>
    /// 启动事件触发：按等待行定位开始节点 →
    /// 生成实例与申请节点待办 → 申请节点自动通过（AUTO_PASS，启动事件没有人工申请人）→ 按跳转线生成后续待办。
    /// <para>
    /// <paramref name="advanceWait"/> 为 true 时由到期扫描/消息投递驱动：定时启动按触发策略推进或终结等待行，
    /// 消息启动订阅常驻（只累加触发次数、状态保持 WAITING）；为 false 时为运维手动补发，不读写等待行，
    /// 定时任务的下次触发时间与消息订阅均不受影响（源端同为「补发不推进」语义）。
    /// </para>
    /// 返回新建实例 id；扫描路径下定义/节点已不可用（等待行被置 DEAD）时返回 null。
    /// </summary>
    public Task<long?> TryStartFromWaitAsync(long eventWaitId, string? businessId,
        IReadOnlyDictionary<string, object?>? extraVariables, bool advanceWait, CancellationToken ct)
        => InTransactionAsync(() => autoStart.TryStartFromWaitAsync(eventWaitId, businessId, extraVariables,
            advanceWait, ct), ct);

    /// <summary>
    /// 触发器发起（Webhook / 事件观察 / 定时触发共用）：外部触发没有登录申请人，
    /// 申请节点按 AUTO_PASS 留痕后直接流转到首个审批节点；发起人由触发器配置人（回退定义创建人）承担。
    /// </summary>
    public Task<long> StartFromTriggerAsync(FlowDefinition definition, string businessId,
        IReadOnlyDictionary<string, object?>? variables, long initiatorId, string sourceLabel, CancellationToken ct)
        => InTransactionAsync(() => autoStart.StartFromTriggerAsync(definition, businessId, variables,
            initiatorId, sourceLabel, ct), ct);

    private async Task<T> InTransactionAsync<T>(Func<Task<T>> operation, CancellationToken ct)
    {
        if (unitOfWork.Depth > 0)
        {
            return await operation();
        }
        await unitOfWork.BeginAsync(ct);
        try
        {
            var result = await operation();
            await unitOfWork.CommitAsync(ct);
            return result;
        }
        catch
        {
            await unitOfWork.RollbackAsync(ct);
            throw;
        }
    }
}
