using System.Globalization;

using Microsoft.Extensions.Logging;

using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 子流程协作者：子实例启动、父流程恢复、父流程结束时级联终止。
/// <para>
/// 本类就是 <see cref="IWorkflowSubProcessLauncher"/> 的实现——任务创建协作者只声明"要对子流程做什么"，
/// 真正的实例创建/恢复/终止在这里。装配时以按需解析的方式注入（见 <c>WorkflowModule</c>），
/// 避免"任务创建 → 子流程 → 推进 → 任务创建"的构造函数环。
/// </para>
/// </summary>
public sealed partial class WorkflowSubProcessService(
    IFlowDefinitionRepository definitions,
    IFlowEngineRepository runtime,
    WorkflowTaskWriter taskWriter,
    WorkflowAdvancementService advancement,
    WorkflowNotifier notifier,
    WorkflowListenerDispatcher listeners,
    WorkflowFormStartService formStarts,
    WorkflowTriggerInitiatorDirectory initiatorDirectory,
    ILogger<WorkflowSubProcessService> logger) : IWorkflowSubProcessLauncher
{
    /// <summary>子流程最大嵌套深度（父链路层数，超过即拒绝启动）</summary>
    private const int MaxSubProcessDepth = 5;

    /// <summary>
    /// 子流程节点启动子实例：解析子定义（latest/fixed）→ 按输入映射派生变量 → 落子实例与首节点待办。
    /// 申请人节点只作为发起人语义（子实例 CreateBy 沿用父实例），不生成申请人待办。
    /// </summary>
    public async Task LaunchAsync(FlowInstance parent, FlowNode node, WorkflowSubProcessConfig config,
        FlowToken token, IReadOnlyDictionary<string, object?>? variables, CancellationToken ct)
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
        var startNode = childNodes.First(item => item.NodeType == WorkflowNodeType.Start);
        var operatorId = parent.CreateBy ?? throw new DomainException("父流程发起人缺失，无法启动子流程");
        var childVariables = WorkflowVariables.CopyMap(config.BuildInputVariables(
            variables ?? new Dictionary<string, object?>()));
        WorkflowVariables.SetBuiltIn(childVariables, WorkflowConstants.Initiator, operatorId);
        // 业务上下文沿用父实例的业务 id；子实例自身的 business_id 用派生值保证唯一
        WorkflowVariables.SetBuiltIn(childVariables, WorkflowConstants.BusinessId, parent.BusinessId);
        var initiatorDeptId = await initiatorDirectory.GetDeptIdAsync(operatorId, ct);
        if (initiatorDeptId is { } deptId)
        {
            WorkflowVariables.SetBuiltIn(childVariables, WorkflowConstants.InitiatorDeptId, deptId);
        }
        else
        {
            childVariables.Remove(WorkflowConstants.InitiatorDeptId);
        }

        var preparation = await formStarts.PrepareAsync(childDefinition, applyNode, childVariables,
            operatorId, attachmentUserIsAdmin: false, ct: ct);
        if (preparation is not null)
        {
            childVariables = preparation.Variables;
        }
        await listeners.NotifyAsync(WorkflowListenerTypes.Start, new WorkflowListenerContext
        {
            Definition = childDefinition,
            Node = startNode,
            Variables = childVariables,
            Approvers = new Dictionary<long, List<long>>(),
            ApplyNodeCode = applyNode.NodeCode,
            Handler = operatorId.ToString(CultureInfo.CurrentCulture),
            SkipType = WorkflowSkipType.Pass
        }, ct);

        var child = new FlowInstance
        {
            DefinitionId = childDefinition.Id,
            DefinitionVersion = childDefinition.Version,
            BusinessId = BuildChildBusinessId(parent, node.NodeCode, token.Id),
            BusinessCode = parent.BusinessCode,
            BusinessTitle = parent.BusinessTitle,
            NodeType = applyNode.NodeType,
            NodeCode = applyNode.NodeCode,
            NodeName = applyNode.NodeName,
            Variable = WorkflowVariables.Serialize(childVariables),
            FlowStatus = WorkflowStatus.Waiting,
            ActivityStatus = WorkflowActivityStatus.Active,
            FormBinding = WorkflowFormBinding.ResolveForStart(applyNode).ToStorageJson(),
            CreateBy = operatorId,
            ParentInstanceId = parent.Id,
            ParentTokenId = token.Id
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

    /// <summary>
    /// 子实例结束（finish）后的父流程恢复：按输出映射回写变量、置父令牌 ACTIVE 并继续推进。
    /// 子实例被终止/作废/撤销时不恢复（父流程保持等待，需人工干预）。
    /// </summary>
    public async Task ResumeParentAsync(FlowInstance child, CancellationToken ct)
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
    public async Task TerminateChildrenAsync(long parentInstanceId, string reason, CancellationToken ct)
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
            await TerminateChildrenAsync(child.Id, reason, ct);
        }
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
