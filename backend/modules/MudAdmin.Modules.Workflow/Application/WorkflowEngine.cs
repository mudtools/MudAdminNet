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
/// 流程引擎（对应源 warm-flow TaskServiceImpl / InsServiceImpl 的核心流转语义，去掉 LiteFlow 编排）。
/// 已实现：发起、通过、退回、任意跳转、终止、撤销、作废、挂起/激活、变量合并、
/// 会签/票签/或签、委派/转办/加减签、跳转条件求值、事件等待、定时启动、节点/定义/全局监听器。
/// 并发安全：待办关闭为条件更新（后到者失败），事件等待行由扫描侧抢占后串行处理。
/// 跨子域入口：表单用例经 <see cref="IWorkflowInstanceFacade"/> 调用，不直接依赖本类型。
/// 协作者：待办/令牌写入见 <see cref="WorkflowTaskWriter"/>，状态回写与通知见 <see cref="WorkflowNotifier"/>。
/// <para>
/// <c>partial</c> 不是历史遗留：嵌套的 <c>Log</c> 使用 <c>[LoggerMessage]</c> 源生成，
/// 生成器会为本类补一份分部声明（去掉 partial 会 CS0260），因此必须保留。
/// </para>
/// </summary>
public sealed partial class WorkflowEngine(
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
    WorkflowInstanceStarter starter,
    ILogger<WorkflowEngine> logger) : IWorkflowInstanceFacade, IWorkflowSubProcessLauncher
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

    /// <summary>按业务 id 删除流程实例（对应源 workflowService.deleteInstance：业务单据删除时联动清理）</summary>
    public Task<bool> DeleteByBusinessIdsAsync(IReadOnlyCollection<string> businessIds, CancellationToken ct)
        => DeleteByBusinessIdsCoreAsync(businessIds, null, ct);

    /// <summary>业务模块级联删除时限定流程编码，避免相同业务号误删其它模块实例。</summary>
    public async Task<bool> DeleteByBusinessIdsAsync(IReadOnlyCollection<string> businessIds, string flowCode,
        CancellationToken ct)
        => await DeleteByBusinessIdsCoreAsync(businessIds, flowCode, ct);

    private async Task<bool> DeleteByBusinessIdsCoreAsync(IReadOnlyCollection<string> businessIds,
        string? flowCode, CancellationToken ct)
    {
        var instances = await runtime.GetInstancesByBusinessIdsAsync(businessIds, ct);
        if (flowCode is not null)
        {
            var definitionIds = (await definitions.GetByFlowCodeAsync(flowCode, ct))
                .Select(definition => definition.Id).ToHashSet();
            instances = instances.Where(instance => definitionIds.Contains(instance.DefinitionId)).ToArray();
        }
        if (instances.Count == 0)
        {
            return false;
        }

        await runtime.DeleteInstancesCascadeAsync(instances.Select(instance => instance.Id).ToArray(), ct);
        return true;
    }

    /// <summary>按实例 id 删除流程实例（源 deleteByInstanceIds：级联逻辑删除待办/办理人/历史任务）</summary>
    public async Task<bool> DeleteByInstanceIdsAsync(IReadOnlyCollection<long> instanceIds, CancellationToken ct)
    {
        var ids = instanceIds as long[] ?? [.. instanceIds];
        if (ids.Length == 0)
        {
            return false;
        }
        return await runtime.DeleteInstancesCascadeAsync(ids, ct) > 0;
    }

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
    /// 复活已死的等待行（对应源 ReviveEventCommand）：只处理 DEAD 行，重算排期并回到 WAITING。
    /// 定时类按触发策略从当前时间重算；消息类只恢复订阅（无触发时间）。
    /// </summary>
    public async Task<bool> ReviveEventAsync(long eventWaitId, CancellationToken ct)
    {
        var wait = await runtime.GetEventWaitAsync(eventWaitId, ct)
                   ?? throw new DomainException("事件等待记录不存在!");
        if (wait.Status != WorkflowEventWaitStatus.Dead)
        {
            throw new DomainException(
                $"只有已死(DEAD)的等待记录可以复活，当前状态为[{WorkflowEventNames.StatusName(wait.Status)}]");
        }

        if (wait.EventType is WorkflowEventType.TimerCatch or WorkflowEventType.TimerBoundary)
        {
            if (wait.AttachedTaskId is { } attachedTaskId && await runtime.GetTaskAsync(attachedTaskId, ct) is null)
            {
                throw new DomainException("等待任务已不存在，无法复活；请重新发起流程");
            }
            wait.NextTriggerAt = WorkflowEventTriggers.ComputeNextTrigger(wait.TriggerType, wait.TriggerInterval,
                timeProvider.GetUtcNow().UtcDateTime, wait.MaxRepeatCount, ResolveWaitZone(wait));
        }
        else if (wait.EventType is WorkflowEventType.TimerStart)
        {
            wait.NextTriggerAt = WorkflowEventTriggers.ComputeNextTrigger(wait.TriggerType, wait.TriggerInterval,
                timeProvider.GetUtcNow().UtcDateTime, wait.MaxRepeatCount, ResolveWaitZone(wait));
        }
        else
        {
            wait.NextTriggerAt = null;
        }

        wait.Status = WorkflowEventWaitStatus.Waiting;
        wait.RetryAt = null;
        wait.LastError = null;
        return await runtime.UpdateEventWaitAsync(wait, ct);
    }

    /// <summary>等待行时区：节点时区优先，未配置回退 Display:TimeZone（与创建时一致）</summary>
    private TimeZoneInfo? ResolveWaitZone(FlowEventWait wait)
        => WorkflowNodeEventConfig.ResolveZone(wait.Timezone, displayOptions.Value.Resolve());

    /// <summary>删除已结束的流程实例（对应源 DELETE /workflow/instance/deleteHisByInstanceIds：仅清理已结束实例）</summary>
    public async Task<bool> DeleteFinishedByInstanceIdsAsync(IReadOnlyCollection<long> instanceIds, CancellationToken ct)
    {
        var ids = instanceIds as long[] ?? [.. instanceIds];
        if (ids.Length == 0)
        {
            return false;
        }

        var finished = new List<long>(ids.Length);
        foreach (var id in ids.Distinct())
        {
            var instance = await runtime.GetInstanceAsync(id, ct);
            if (instance is not null && WorkflowStatus.Finished.Contains(instance.FlowStatus))
            {
                finished.Add(id);
            }
        }
        if (finished.Count == 0)
        {
            return false;
        }

        return await runtime.DeleteInstancesCascadeAsync(finished, ct) > 0;
    }

    /// <summary>子流程最大嵌套深度（父链路层数，超过即拒绝启动）</summary>
    private const int MaxSubProcessDepth = 5;

    /// <summary>显式端口实现：任务创建协作者经端口启动子流程，签名不出现在引擎公共面上。</summary>
    Task IWorkflowSubProcessLauncher.LaunchAsync(FlowInstance parent, FlowNode node,
        WorkflowSubProcessConfig config, FlowToken token, IReadOnlyDictionary<string, object?>? variables,
        CancellationToken ct)
        => StartSubProcessAsync(parent, node, config, token, variables, ct);

    /// <summary>显式端口实现：干预操作经端口级联终止子实例。</summary>
    Task IWorkflowSubProcessLauncher.TerminateChildrenAsync(long parentInstanceId, string reason,
        CancellationToken ct)
        => TerminateChildInstancesAsync(parentInstanceId, reason, ct);

    /// <summary>显式端口实现：推进协作者在终点/汇聚处经端口恢复父流程。</summary>
    Task IWorkflowSubProcessLauncher.ResumeParentAsync(FlowInstance child, CancellationToken ct)
        => ResumeParentSubProcessAsync(child, ct);

    /// <summary>
    /// 子流程节点启动子实例：解析子定义（latest/fixed）→ 按输入映射派生变量 → 落子实例与首节点待办。
    /// 申请人节点只作为发起人语义（子实例 CreateBy 沿用父实例），不生成申请人待办。
    /// </summary>
    private async Task StartSubProcessAsync(FlowInstance parent, FlowNode node,
        WorkflowSubProcessConfig config, FlowToken parentToken, IReadOnlyDictionary<string, object?>? parentVariables,
        CancellationToken ct)
    {
        var label = string.IsNullOrWhiteSpace(node.NodeName) ? node.NodeCode : node.NodeName!;
        config.Validate(label);

        // 深度防环：沿父实例链计数，达到上限直接拒绝（保存期还有引用图环检测）
        var depth = 0;
        var cursor = parent;
        while (cursor.ParentInstanceId is { } parentId)
        {
            if (++depth >= MaxSubProcessDepth)
            {
                throw new DomainException($"子流程层级超过 {MaxSubProcessDepth} 层，已拒绝启动【{label}】");
            }
            var ancestor = await runtime.GetInstanceAsync(parentId, ct);
            if (ancestor is null)
            {
                break;
            }
            cursor = ancestor;
        }

        var candidates = await definitions.GetByFlowCodeAsync(config.DefinitionCode, ct);
        var childDefinition = config.VersionPolicy == WorkflowSubProcessConfig.VersionPolicyFixed
            ? candidates.FirstOrDefault(item => item.IsPublish == WorkflowPublishStatus.Published
                                               && string.Equals(item.Version, config.Version,
                                                   StringComparison.Ordinal))
            : candidates.Where(item => item.IsPublish == WorkflowPublishStatus.Published)
                .OrderByDescending(item => item.Id)
                .FirstOrDefault();
        if (childDefinition is null)
        {
            throw new DomainException(config.VersionPolicy == WorkflowSubProcessConfig.VersionPolicyFixed
                ? $"子流程【{label}】引用的流程【{config.DefinitionCode}】版本[{config.Version}]未发布"
                : $"子流程【{label}】引用的流程【{config.DefinitionCode}】未发布");
        }
        if (childDefinition.ActivityStatus != WorkflowActivityStatus.Active)
        {
            throw new DomainException($"子流程【{label}】引用的流程【{config.DefinitionCode}】已挂起，无法启动");
        }

        var childNodes = await definitions.GetNodesAsync(childDefinition.Id, ct);
        var childSkips = await definitions.GetSkipsAsync(childDefinition.Id, ct);
        WorkflowFormBinding.EnsureDefinitionOnlineForm(childNodes, childSkips);
        var applyNode = WorkflowPath.ResolveApplyNode(childNodes, childSkips);
        var startNode = childNodes.First(node => node.NodeType == WorkflowNodeType.Start);
        var operatorId = parent.CreateBy ?? throw new DomainException("父流程发起人缺失，无法启动子流程");
        var variables = WorkflowVariables.CopyMap(config.BuildInputVariables(
            parentVariables ?? new Dictionary<string, object?>()));
        WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.Initiator, operatorId);
        // 业务上下文沿用父实例的业务 id；子实例自身的 business_id 用派生值保证唯一
        WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.BusinessId, parent.BusinessId);
        var initiatorDeptId = await initiatorDirectory.GetDeptIdAsync(operatorId, ct);
        if (initiatorDeptId is { } deptId)
        {
            WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.InitiatorDeptId, deptId);
        }
        else
        {
            variables.Remove(WorkflowConstants.InitiatorDeptId);
        }

        var preparation = await formStarts.PrepareAsync(childDefinition, applyNode, variables,
            operatorId, attachmentUserIsAdmin: false, ct: ct);
        if (preparation is not null)
        {
            variables = preparation.Variables;
        }
        await listeners.NotifyAsync(WorkflowListenerTypes.Start, new WorkflowListenerContext
        {
            Definition = childDefinition,
            Node = startNode,
            Variables = variables,
            Approvers = new Dictionary<long, List<long>>(),
            ApplyNodeCode = applyNode.NodeCode,
            Handler = operatorId.ToString(CultureInfo.CurrentCulture),
            SkipType = WorkflowSkipType.Pass
        }, ct);

        var child = new FlowInstance
        {
            DefinitionId = childDefinition.Id,
            DefinitionVersion = childDefinition.Version,
            BusinessId = BuildChildBusinessId(parent, node.NodeCode, parentToken.Id),
            BusinessCode = parent.BusinessCode,
            BusinessTitle = parent.BusinessTitle,
            NodeType = applyNode.NodeType,
            NodeCode = applyNode.NodeCode,
            NodeName = applyNode.NodeName,
            Variable = WorkflowVariables.Serialize(variables),
            FlowStatus = WorkflowStatus.Waiting,
            ActivityStatus = WorkflowActivityStatus.Active,
            FormBinding = WorkflowFormBinding.ResolveForStart(applyNode).ToStorageJson(),
            CreateBy = operatorId,
            ParentInstanceId = parent.Id,
            ParentTokenId = parentToken.Id
        };
        await runtime.AddInstanceAsync(child, ct);

        var applyToken = taskWriter.NewToken(child, applyNode, null, null);
        await runtime.AddTokensAsync([applyToken], ct);
        var applyTask = WorkflowTaskWriter.NewTask(child, applyNode);
        applyTask.TokenId = applyToken.Id;
        await runtime.AddTasksAsync([applyTask], ct);
        await runtime.AddTaskUsersAsync([WorkflowTaskWriter.NewUser(applyTask.Id, operatorId)], ct);
        await taskWriter.CloseAsync([applyTask], WorkflowSkipType.Pass, WorkflowTaskStatus.AutoPass, null, "system",
            $"子流程【{label}】自动通过申请节点", child.Variable, ct, requireAllClosed: true);
        await advancement.AdvanceAfterCloseAsync(child, childDefinition, childNodes, childSkips, applyNode.NodeCode,
            applyToken, applyTask, ct);
        await notifier.NotifyBusinessStatusAsync(child, ct);
        if (preparation is not null)
        {
            await formStarts.ProjectAsync(childDefinition, child.Id, child.BusinessId, preparation, ct);
        }
        Log.LogSubProcessStarted(logger, parent.Id, child.Id, node.NodeCode, config.DefinitionCode);
    }

    /// <summary>子实例 business_id 派生值（列长 64；带父令牌保证同一父实例多次进入该节点也不撞号）</summary>
    private static string BuildChildBusinessId(FlowInstance parent, string nodeCode, long parentTokenId)
    {
        var text = $"{parent.BusinessId}:{parent.Id}:{nodeCode}:{parentTokenId}";
        if (text.Length <= 64)
        {
            return text;
        }
        // 超长时保留尾部（父实例/令牌/节点编码唯一性所在），去掉业务号前缀
        var tail = $":{parent.Id}:{nodeCode}:{parentTokenId}";
        return tail.Length <= 64 ? tail : tail[^64..];
    }

    /// <summary>
    /// 子实例结束（finish）后的父流程恢复：按输出映射回写变量、置父令牌 ACTIVE 并继续推进。
    /// 子实例被终止/作废/撤销时不恢复（父流程保持等待，需人工干预）。
    /// </summary>
    private async Task ResumeParentSubProcessAsync(FlowInstance child, CancellationToken ct)
    {
        if (child.ParentInstanceId is not { } parentInstanceId
            || child.ParentTokenId is not { } parentTokenId)
        {
            return;
        }

        if (child.FlowStatus != WorkflowStatus.Finish)
        {
            // 子实例被终止/作废：父流程保持等待在当前节点，仅留日志提示人工干预
            if (WorkflowStatus.Finished.Contains(child.FlowStatus))
            {
                Log.LogSubProcessNotResumed(logger, child.Id, parentInstanceId, child.FlowStatus);
            }
            return;
        }

        var parent = await runtime.GetInstanceAsync(parentInstanceId, ct);
        var token = await runtime.GetTokenAsync(parentTokenId, ct);
        if (parent is null || token is null || token.Status != WorkflowTokenStatus.WaitingSub
            || !WorkflowInstanceState.CanRun(parent.FlowStatus))
        {
            return;
        }

        var parentDefinition = await definitions.GetAsync(parent.DefinitionId, ct);
        IReadOnlyList<FlowNode> nodes = parentDefinition is null
            ? []
            : await definitions.GetNodesAsync(parentDefinition.Id, ct);
        var node = nodes.FirstOrDefault(item => item.NodeCode == token.NodeCode);
        var config = node is null ? null : WorkflowSubProcessConfig.Parse(node);
        if (parentDefinition is null || node is null || config is null)
        {
            Log.LogSubProcessResumeAborted(logger, child.Id, parent.Id, token.NodeCode);
            return;
        }

        var parentVariables = WorkflowVariables.ToMap(parent.Variable);
        config.ApplyOutput(parentVariables, WorkflowVariables.ToMap(child.Variable));
        parent.Variable = WorkflowVariables.Serialize(parentVariables);

        token.Status = WorkflowTokenStatus.Active;
        token.JoinGroup = null;
        if (!await runtime.UpdateTokenAsync(token, ct))
        {
            // 并发完成时只有一方拿到令牌版本推进，其余分支直接结束
            return;
        }

        var skips = await definitions.GetSkipsAsync(parentDefinition.Id, ct);
        Log.LogSubProcessResumed(logger, parent.Id, child.Id, token.NodeCode);
        await advancement.AdvanceAfterCloseAsync(parent, parentDefinition, nodes, skips, node.NodeCode, token,
            closedTask: null, ct);
        await notifier.NotifyBusinessStatusAsync(parent, ct);
    }

    /// <summary>父流程退回/终止/撤销/作废/跳转时递归终止仍在运行的子实例（防止孤儿实例继续派办）</summary>
    private async Task TerminateChildInstancesAsync(long parentInstanceId, string reason, CancellationToken ct)
    {
        foreach (var child in await runtime.GetChildInstancesAsync(parentInstanceId, ct))
        {
            if (WorkflowStatus.Finished.Contains(child.FlowStatus))
            {
                continue;
            }
            var tasks = await runtime.GetTasksAsync(child.Id, ct);
            await taskWriter.CloseAsync(tasks, WorkflowSkipType.None, WorkflowTaskStatus.Invalid, null, "system",
                reason, child.Variable, ct, tokenStatus: WorkflowTokenStatus.Cancelled);
            await runtime.CancelInstanceTokensAsync(child.Id, ct);
            child.TransitionTo(WorkflowStatus.Termination);
            await runtime.UpdateInstanceAsync(child, ct);
            await notifier.NotifyBusinessStatusAsync(child, ct);
            Log.LogSubProcessTerminated(logger, child.Id, parentInstanceId, reason);
            await TerminateChildInstancesAsync(child.Id, reason, ct);
        }
    }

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

    /// <summary>
    /// 抄送落库（源 FlwTaskServiceImpl.setCopy / WorkflowGlobalListener）：
    /// 一条抄送历史（flow_status=copy、collaborator 汇总）+ 每个抄送人一条 flow_cc 接收行，
    /// 并向抄送人推送站内消息（落 sys_message + 跨节点推送）。
    /// </summary>
    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "子流程启动：parentInstanceId={ParentInstanceId} childInstanceId={ChildInstanceId} nodeCode={NodeCode} flowCode={FlowCode}")]
        public static partial void LogSubProcessStarted(ILogger logger, long parentInstanceId, long childInstanceId,
            string nodeCode, string flowCode);

        [LoggerMessage(Level = LogLevel.Information, Message = "子流程完成恢复父流程：parentInstanceId={ParentInstanceId} childInstanceId={ChildInstanceId} nodeCode={NodeCode}")]
        public static partial void LogSubProcessResumed(ILogger logger, long parentInstanceId, long childInstanceId,
            string nodeCode);

        [LoggerMessage(Level = LogLevel.Warning, Message = "子流程恢复被跳过（父定义/节点配置缺失）：childInstanceId={ChildInstanceId} parentInstanceId={ParentInstanceId} nodeCode={NodeCode}")]
        public static partial void LogSubProcessResumeAborted(ILogger logger, long childInstanceId,
            long parentInstanceId, string nodeCode);

        [LoggerMessage(Level = LogLevel.Warning, Message = "子流程随父流程终止：childInstanceId={ChildInstanceId} parentInstanceId={ParentInstanceId} reason={Reason}")]
        public static partial void LogSubProcessTerminated(ILogger logger, long childInstanceId,
            long parentInstanceId, string reason);

        [LoggerMessage(Level = LogLevel.Warning, Message = "子流程非正常结束，父流程保持等待：childInstanceId={ChildInstanceId} parentInstanceId={ParentInstanceId} status={Status}")]
        public static partial void LogSubProcessNotResumed(ILogger logger, long childInstanceId,
            long parentInstanceId, string status);

    }
}
