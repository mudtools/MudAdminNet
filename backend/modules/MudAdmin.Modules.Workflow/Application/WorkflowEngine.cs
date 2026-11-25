using System.Globalization;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Modules.Workflow.Application.Completion;
using MudAdmin.Modules.Workflow.Application.Engine;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 流程引擎门面：对外暴露工作流的全部用例入口（源 warm-flow <c>TaskServiceImpl</c> / <c>InsServiceImpl</c> 的语义），
/// 自身不再持有流转逻辑，只做"取参 + 委派 + 返回"。推进与状态语义由 <c>Application/Engine/</c> 下的协作者承担：
/// <list type="bullet">
/// <item><see cref="WorkflowInstanceStarter"/>：发起（人工/自动/触发器/定时消息启动）</item>
/// <item><see cref="WorkflowNextTaskPlanner"/>：待办创建、等待行、监听器改写</item>
/// <item><see cref="WorkflowTaskCompletionService"/>：办理、退回、拿回</item>
/// <item><see cref="WorkflowTaskMutationService"/>：改派、转办委派、加减签、认领</item>
/// <item><see cref="WorkflowAdvancementService"/>：网关展开、汇聚、穿透、终点判定</item>
/// <item><see cref="WorkflowEventWaitService"/>：事件触发、边界事件、超时派发</item>
/// <item><see cref="WorkflowInstanceLifecycleService"/>：终止/撤销/作废/挂起/删除</item>
/// <item><see cref="WorkflowInterventionService"/>：跳转/复活/版本迁移</item>
/// <item><see cref="WorkflowSubProcessService"/>：子流程启动/恢复/级联终止</item>
/// <item><see cref="WorkflowTaskWriter"/> / <see cref="WorkflowNotifier"/>：待办写入与状态回写/通知</item>
/// </list>
/// 跨子域入口：表单用例经 <see cref="IWorkflowInstanceFacade"/> 调用，不直接依赖本类型。
/// 并发安全：待办关闭为条件更新（后到者失败），事件等待行由扫描侧抢占后串行处理。
/// </summary>
public sealed class WorkflowEngine(
    IFlowDefinitionRepository definitions,
    IFlowEngineRepository runtime,
    ICurrentUser currentUser,
    WorkflowListenerDispatcher listeners,
    TimeProvider timeProvider,
    IOptions<DisplayOptions> displayOptions,
    WorkflowFormStartService formStarts,
    WorkflowTriggerInitiatorDirectory initiatorDirectory,
    WorkflowTaskWriter taskWriter,
    WorkflowNotifier notifier,
    WorkflowTaskMutationService mutations,
    WorkflowNextTaskPlanner planner,
    WorkflowInterventionService interventions,
    WorkflowAdvancementService advancement,
    WorkflowEventWaitService eventWaits,
    WorkflowInstanceLifecycleService lifecycle,
    WorkflowTaskCompletionService completion,
    WorkflowInstanceStarter starter) : IWorkflowInstanceFacade
{
    /// <summary>业务表单发起入口：逻辑见 <see cref="WorkflowInstanceStarter.StartAsync"/>。</summary>
    public Task<long> StartAsync(FlowStartBo bo, CancellationToken ct)
        => starter.StartAsync(bo, ct);

    /// <summary>在线表单发起（变量已归一化）：逻辑见 <see cref="WorkflowInstanceStarter.StartPreparedAsync"/>。</summary>
    public Task<long> StartPreparedAsync(FlowStartBo bo, WorkflowFormStartPreparation preparation,
        CancellationToken ct)
        => starter.StartPreparedAsync(bo, preparation, ct);

    /// <summary>显式端口实现：表单子域经端口调用，签名不出现在引擎公共面上。</summary>
    Task<long> IWorkflowInstanceFacade.StartPreparedAsync(FlowStartBo bo, WorkflowFormStartPreparation preparation,
        CancellationToken ct)
        => starter.StartPreparedAsync(bo, preparation, ct);

    /// <summary>按业务 id 删除流程实例：逻辑见 <see cref="WorkflowInstanceLifecycleService.DeleteByBusinessIdsAsync(IReadOnlyCollection{string}, CancellationToken)"/>。</summary>
    public Task<bool> DeleteByBusinessIdsAsync(IReadOnlyCollection<string> businessIds, CancellationToken ct)
        => lifecycle.DeleteByBusinessIdsAsync(businessIds, ct);

    /// <summary>业务模块级联删除（限定流程编码）：逻辑见 <see cref="WorkflowInstanceLifecycleService"/> 同名重载。</summary>
    public Task<bool> DeleteByBusinessIdsAsync(IReadOnlyCollection<string> businessIds, string flowCode,
        CancellationToken ct)
        => lifecycle.DeleteByBusinessIdsAsync(businessIds, flowCode, ct);

    /// <summary>按实例 id 删除流程实例：逻辑见 <see cref="WorkflowInstanceLifecycleService.DeleteByInstanceIdsAsync"/>。</summary>
    public Task<bool> DeleteByInstanceIdsAsync(IReadOnlyCollection<long> instanceIds, CancellationToken ct)
        => lifecycle.DeleteByInstanceIdsAsync(instanceIds, ct);

    /// <summary>办理任务：逻辑见 <see cref="WorkflowTaskCompletionService.CompleteAsync"/>。</summary>
    public Task<bool> CompleteAsync(FlowCompleteBo bo, CancellationToken ct)
        => completion.CompleteAsync(bo, ct);

    /// <summary>终止流程：逻辑见 <see cref="WorkflowInstanceLifecycleService.TerminateAsync"/>。</summary>
    public Task<bool> TerminateAsync(FlowTerminateBo bo, CancellationToken ct)
        => lifecycle.TerminateAsync(bo, ct);

    /// <summary>撤销流程：逻辑见 <see cref="WorkflowInstanceLifecycleService.CancelAsync"/>。</summary>
    public Task<bool> CancelAsync(FlowCancelBo bo, CancellationToken ct)
        => lifecycle.CancelAsync(bo, ct);

    /// <summary>作废流程：逻辑见 <see cref="WorkflowInstanceLifecycleService.InvalidAsync"/>。</summary>
    public Task<bool> InvalidAsync(FlowInvalidBo bo, CancellationToken ct)
        => lifecycle.InvalidAsync(bo, ct);

    /// <summary>挂起/激活实例：逻辑见 <see cref="WorkflowInstanceLifecycleService.ActivateAsync"/>。</summary>
    public Task<bool> ActivateAsync(long instanceId, bool active, CancellationToken ct)
        => lifecycle.ActivateAsync(instanceId, active, ct);

    /// <summary>更新流程变量：逻辑见 <see cref="WorkflowInstanceLifecycleService.UpdateVariableAsync"/>。</summary>
    public Task<bool> UpdateVariableAsync(FlowVariableBo bo, CancellationToken ct)
        => lifecycle.UpdateVariableAsync(bo, ct);

    /// <summary>
    /// 触发事件等待（定时到点或收到消息）：关闭等待任务（系统留痕）→ 按 PASS 跳转继续流转。
    /// 重复型定时事件按 FIXED 间隔推进下一次触发时间；其余触发后置 DEAD。
    /// </summary>
    public Task<bool> FireEventAsync(long eventWaitId, string? payload, CancellationToken ct)
        => eventWaits.FireAsync(eventWaitId, payload, ct);

    /// <summary>
    /// 启动事件触发（对应源 <c>InsService.startByTimer</c>，定时启动与消息启动共用）：按等待行定位开始节点 →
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
        => starter.TryStartFromWaitAsync(eventWaitId, businessId, extraVariables, advanceWait, ct);

    /// <summary>
    /// 触发器发起（Webhook / 事件观察 / 定时触发共用）：外部触发没有登录申请人，
    /// 申请节点按 AUTO_PASS 留痕后直接流转到首个审批节点；发起人由触发器配置人（回退定义创建人）承担。
    /// </summary>
    public Task<long> StartFromTriggerAsync(FlowDefinition definition, string businessId,
        IReadOnlyDictionary<string, object?>? variables, long initiatorId, string sourceLabel, CancellationToken ct)
        => starter.StartFromTriggerAsync(definition, businessId, variables, initiatorId, sourceLabel, ct);

    /// <summary>
    /// 复活已死的等待行：逻辑见 <see cref="WorkflowEventWaitService.ReviveEventAsync"/>。
    /// </summary>
    public Task<bool> ReviveEventAsync(long eventWaitId, CancellationToken ct)
        => eventWaits.ReviveEventAsync(eventWaitId, ct);

    /// <summary>删除已结束的流程实例：逻辑见 <see cref="WorkflowInstanceLifecycleService.DeleteFinishedByInstanceIdsAsync"/>。</summary>
    public Task<bool> DeleteFinishedByInstanceIdsAsync(IReadOnlyCollection<long> instanceIds, CancellationToken ct)
        => lifecycle.DeleteFinishedByInstanceIdsAsync(instanceIds, ct);

    /// <summary>
    /// 驳回到申请人（对应源 POST /workflow/task/backProcess）：以 REJECT 跳到申请人节点；
    /// 当前已是申请人节点时拒绝。
    /// </summary>
    /// <summary>
    /// 驳回（源 warm-flow backProcess）：默认退到申请人节点；显式指定 <paramref name="targetNodeCode"/> 时
    /// 由办理链按落点白名单校验（仅允许已办理过或图中的上游节点），避免借驳回向前跳审批。
    /// </summary>
    public Task<bool> BackProcessAsync(long taskId, string? targetNodeCode, string? message, string? fileId,
        CancellationToken ct)
        => completion.BackProcessAsync(taskId, targetNodeCode, message, fileId, ct);

    /// <summary>
    /// 拿回（源 warm-flow <c>TaskServiceImpl.revoke</c> 语义的本端实现）：
    /// 办理人把自己刚办结的任务拿回，流程回到该节点重新待办。
    /// 仅当该次办理之后没有任何人继续办理（无更晚的审批类历史）时允许，避免覆盖他人审批结果；
    /// 仅原办理人或超管可操作，实例须处于运行中且未挂起。
    /// 副作用：当前待办全部失效（flow_status=take_back 留痕）→ 原节点重建待办与办理人权限
    /// → 重建边界/超时等待行 → 派发 create 监听器 → 回写业务状态。
    /// </summary>
    public Task<bool> TakeBackAsync(long hisTaskId, string? message, CancellationToken ct)
        => completion.TakeBackAsync(hisTaskId, message, ct);

    /// <summary>
    /// 强制跳转（管理员干预）：逻辑见 <see cref="WorkflowInterventionService.JumpAsync"/>。
    /// </summary>
    public Task<bool> JumpAsync(long taskId, string targetNodeCode, string? message, CancellationToken ct)
        => interventions.JumpAsync(taskId, targetNodeCode, message, ct);

    /// <summary>
    /// 复活已结束流程：逻辑见 <see cref="WorkflowInterventionService.ReviveAsync"/>。
    /// </summary>
    public Task<bool> ReviveInstanceAsync(long instanceId, string? targetNodeCode, string? message,
        CancellationToken ct)
        => interventions.ReviveAsync(instanceId, targetNodeCode, message, ct);

    /// <summary>
    /// 实例版本迁移（E16）：逻辑见 <see cref="WorkflowInterventionService.MigrateAsync"/>。
    /// </summary>
    public Task<bool> MigrateInstanceAsync(long instanceId, long targetDefinitionId,
        IReadOnlyDictionary<string, string>? nodeMapping, CancellationToken ct)
        => interventions.MigrateAsync(instanceId, targetDefinitionId, nodeMapping, ct);


    /// <summary>
    /// 批量改派（对应源 FlwTaskServiceImpl.updateAssignee）：
    /// 删除任务现有办理人记录，按新用户重建 type=1 待办权限，并写一条协作留痕；
    /// 任务不存在或目标用户非法时抛业务异常，不再静默返回 false。
    /// </summary>
    public Task<bool> UpdateAssigneeAsync(IReadOnlyCollection<long> taskIds, string userId, CancellationToken ct)
        => mutations.ReassignAsync(taskIds, userId, ct);

    /// <summary>转办（源 transfer）：任务转给他人，原办理人失去待办</summary>
    public Task<bool> TransferAsync(long taskId, IReadOnlyList<string> handlers, string? message, CancellationToken ct)
        => mutations.TransferAsync(taskId, handlers, message, ct);

    /// <summary>委派（源 depute）：委托人失去待办，受托人处理后回到委托人</summary>
    public Task<bool> DeputeAsync(long taskId, IReadOnlyList<string> handlers, string? message, CancellationToken ct)
        => mutations.DeputeAsync(taskId, handlers, message, ct);

    /// <summary>加签（源 addSignature）：追加同节点办理人，原办理人保留</summary>
    public Task<bool> AddSignatureAsync(long taskId, IReadOnlyList<string> handlers, string? message,
        CancellationToken ct)
        => mutations.AddSignatureAsync(taskId, handlers, message, ct);

    /// <summary>减签（源 reductionSignature）：移除指定办理人，至少保留一位</summary>
    public Task<bool> ReduceSignatureAsync(long taskId, IReadOnlyList<string> handlers, string? message,
        CancellationToken ct)
        => mutations.ReduceSignatureAsync(taskId, handlers, message, ct);

    /// <summary>
    /// 候选池任务认领：仅 candidate 兜底且尚无办理人的待办可认领；
    /// 认领以条件更新抢占（claimed_by 为空才成功），成功后写入办理人，之后按普通待办办理。
    /// </summary>
    public Task<bool> ClaimTaskAsync(long taskId, CancellationToken ct)
        => mutations.ClaimAsync(taskId, ct);

}
