using Microsoft.Extensions.Logging;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Push;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 抄送节点处理器（穿透节点）：解析抄送人 → 写 flow_status=copy 的历史留痕 →
/// 每人一条 flow_cc 接收行 → 推送站内消息。解析失败只记日志，不阻断主流程。
/// </summary>
public sealed partial class CcNodeHandler(
    IFlowEngineRepository runtime,
    WorkflowAssigneeService assignees,
    ICurrentUser currentUser,
    ISystemDirectory directory,
    IMessageService messages,
    TimeProvider timeProvider,
    ILogger<CcNodeHandler> logger) : IWorkflowNodeHandler
{
    public string Kind => WorkflowNodeKind.Cc;

    public async Task<WorkflowNodeResult> TryExecuteAsync(WorkflowNodeContext context, CancellationToken ct)
    {
        var initiatorId = context.Instance.CreateBy ?? currentUser.UserId ?? 0;
        IReadOnlyList<long> users;
        try
        {
            users = await assignees.ResolveAsync(context.Node.PermissionFlag, initiatorId, context.Variables, ct);
        }
        catch (DomainException ex)
        {
            Log.LogWarning3(logger, ex, context.Node.NodeCode);
            return WorkflowNodeResult.Continue;
        }

        var namesMap = await directory.GetUserNamesAsync(users, ct);
        var names = string.Join('、',
            users.Select(id => namesMap.GetValueOrDefault(id, id.ToString(CultureInfo.CurrentCulture))));
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var copyHis = new FlowHisTask
        {
            DefinitionId = context.Definition.Id,
            InstanceId = context.Instance.Id,
            TaskId = 0,
            NodeCode = context.Node.NodeCode,
            NodeName = context.Node.NodeName,
            NodeType = context.Node.NodeType,
            CooperateType = "none",
            SkipType = WorkflowSkipType.None,
            FlowStatus = WorkflowTaskStatus.Copy,
            Message = $"【抄送给】{names}",
            Collaborator = string.Join(',', users),
            CreateTime = now,
            UpdateTime = now
        };
        await runtime.AddHisTasksAsync([copyHis], ct);
        await runtime.AddCcsAsync(users.Select(userId => new FlowCc
        {
            InstanceId = context.Instance.Id,
            HisTaskId = copyHis.Id,
            UserId = userId,
            CreateTime = now
        }).ToList(), ct);

        var payload = PushPayload.Of(PushType.Message, PushSource.Workflow,
            "您收到一条新的流程抄送，请及时查看。", null, WorkflowConstants.TaskCopyPath);
        await messages.PublishMessageAsync(users, payload, ct);
        return WorkflowNodeResult.Continue;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "抄送节点[{Node}]未解析到抄送人，已跳过")]
        public static partial void LogWarning3(ILogger logger, DomainException exception, string node);
    }
}
