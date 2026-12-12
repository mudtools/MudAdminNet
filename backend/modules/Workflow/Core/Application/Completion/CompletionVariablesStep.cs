using System.Globalization;

using Microsoft.Extensions.Logging;

using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Completion;

/// <summary>
/// 办理链第 2 步：办理入参归一（弹窗指定办理人/抄送/通知）、变量合并、
/// 派发节点/定义/全局 START 监听器并生成变量快照。
/// 对应源 <c>CompletePrepareComponent</c> + <c>ListenerUtil.startListener</c>。
/// </summary>
public sealed partial class CompletionVariablesStep(
    WorkflowListenerDispatcher listeners,
    TimeProvider timeProvider,
    ILogger<CompletionVariablesStep> logger) : IWorkflowCompletionStep
{
    public int Order => 200;

    public async Task ExecuteAsync(WorkflowCompletionContext context, CancellationToken ct)
    {
        var bo = context.Request;
        var instance = context.Instance;

        // 字典统一大小写不敏感，避免办理入参与实例变量拼出同义双键
        var variables = WorkflowVariables.CopyMap(bo.Variables);
        if (bo.AssigneeMap is { Count: > 0 })
        {
            foreach (var (nodeCode, raw) in bo.AssigneeMap)
            {
                var merged = MergeAssigneeUsers(instance.Variable, nodeCode, raw);
                if (merged.Length == 0)
                {
                    continue;
                }
                variables[$"pass:{nodeCode}"] = string.Join(',', merged);
                variables[$"back:{nodeCode}"] = string.Join(',', merged);
            }
        }
        if (bo.FlowCopyList is { Count: > 0 })
        {
            variables[WorkflowVariables.FlowCopyList] = bo.FlowCopyList;
        }
        if (bo.MessageType is { Count: > 0 })
        {
            variables[WorkflowVariables.MessageType] = bo.MessageType;
        }
        if (!string.IsNullOrWhiteSpace(bo.Notice))
        {
            variables[WorkflowVariables.MessageNotice] = bo.Notice;
        }

        var variableMap = WorkflowVariables.ToMap(WorkflowVariables.Merge(instance.Variable, variables));
        var currentNode = context.Nodes.FirstOrDefault(node => node.NodeCode == context.Task.NodeCode)
                          ?? throw new DomainException($"节点【{context.Task.NodeCode}】不存在，流程定义可能已被修改");
        var applyNodeCode = WorkflowPath.ResolveApplyNode(context.Nodes, context.Skips).NodeCode;

        // 退回中的待办被重新办理：用实例更新时间估算停留时长，供卡单观测
        if (string.Equals(instance.FlowStatus, WorkflowStatus.Back, StringComparison.Ordinal)
            && instance.UpdateTime is { } backSince)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                var backPendingMinutes = (int)(timeProvider.GetUtcNow().UtcDateTime - backSince).TotalMinutes;
                Log.LogInformation1(logger, instance.Id, context.Task.NodeCode, backPendingMinutes);
            }
        }

        // 开始监听器（源 TaskServiceImpl.skip：办理前执行，可注入节点参数、改写变量）
        await listeners.NotifyAsync(WorkflowListenerTypes.Start, new WorkflowListenerContext
        {
            Definition = context.Definition,
            Instance = instance,
            Node = currentNode,
            Task = context.Task,
            Variables = variableMap,
            Approvers = new Dictionary<long, List<long>>(),
            ApplyNodeCode = applyNodeCode,
            Handler = context.UserId.ToString(CultureInfo.CurrentCulture),
            Message = bo.Message,
            SkipType = context.SkipType
        }, ct);

        context.CurrentNode = currentNode;
        context.ApplyNodeCode = applyNodeCode;
        context.VariableMap = variableMap;
        context.VariableJson = WorkflowVariables.Serialize(variableMap);
    }

    /// <summary>弹窗指定办理人与实例既有变量合并（源 setPopAssigneeMap：正向与退回写同一批候选人）</summary>
    private static string[] MergeAssigneeUsers(string? instanceVariable, string nodeCode, string? raw)
    {
        var result = new List<string>();
        foreach (var text in new[] { raw, WorkflowVariables.ReadString(instanceVariable, nodeCode) })
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }
            foreach (var userId in text.Split(',', StringSplitOptions.RemoveEmptyEntries
                                               | StringSplitOptions.TrimEntries))
            {
                if (!result.Contains(userId))
                {
                    result.Add(userId);
                }
            }
        }
        return result.ToArray();
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "流程退回后重新办理：instanceId={InstanceId} nodeCode={NodeCode} backPendingMinutes={BackPendingMinutes}")]
        public static partial void LogInformation1(ILogger logger, long instanceId, string nodeCode, int backPendingMinutes);

    }
}
