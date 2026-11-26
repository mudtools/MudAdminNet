using System.Globalization;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>移动任务详情：参与人守卫、无副作用表单读取、服务端动作与精简轨迹。</summary>
public sealed class GetMobileTaskQueryHandler(
    IFreeSql fsql,
    IFlowDefinitionRepository definitions,
    IFlowFormRepository forms,
    IFlowFormDataRepository formDataRepository,
    ISystemDirectory directory,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetMobileTaskQuery, MobileTaskDetailVo>
{
    public async ValueTask<MobileTaskDetailVo> Handle(GetMobileTaskQuery query, CancellationToken cancellationToken)
    {
        var task = await fsql.Select<FlowTask>()
            .Where(item => item.Id == query.TaskId && (item.DelFlag == null || item.DelFlag != "1"))
            .FirstAsync(cancellationToken);
        var history = task is null
            ? await fsql.Select<FlowHisTask>()
                .Where(item => (item.Id == query.TaskId || item.TaskId == query.TaskId)
                               && (item.DelFlag == null || item.DelFlag != "1"))
                .OrderByDescending(item => item.UpdateTime)
                .FirstAsync(cancellationToken)
            : null;
        if (task is null && history is null)
        {
            throw new DomainException("任务不存在！");
        }

        var taskId = task?.Id ?? history!.TaskId;
        task ??= await fsql.Select<FlowTask>().Where(item => item.Id == taskId).FirstAsync(cancellationToken);
        var instanceId = task?.InstanceId ?? history!.InstanceId;
        var instance = await fsql.Select<FlowInstance>()
                         .Where(item => item.Id == instanceId
                                        && (item.DelFlag == null || item.DelFlag != "1"))
                         .FirstAsync(cancellationToken)
                     ?? throw new DomainException(WorkflowMessages.InstanceNotFound);
        await WorkflowParticipantGuard.LoadVisibleAsync(fsql, currentUser, dataScope, instance.Id,
            "workflow:task:list", "任务不存在！", cancellationToken);
        var definition = await definitions.GetAsync(instance.DefinitionId, cancellationToken)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        var nodeCode = task?.NodeCode ?? history!.NodeCode;
        var node = (await definitions.GetNodesAsync(definition.Id, cancellationToken))
            .FirstOrDefault(item => item.NodeCode == nodeCode);

        var userId = currentUser.UserId ?? throw new NotLoginException();
        long[] associatedIds = history is null ? [taskId] : [taskId, history.Id];
        var assignees = await fsql.Select<FlowTaskUser>()
            .Where(item => associatedIds.Contains(item.TaskId)
                           && item.UserId > 0
                           && (item.DelFlag == null || item.DelFlag != "1"))
            .ToListAsync(item => item.UserId, cancellationToken);
        var isAssignee = assignees.Contains(userId);
        var pending = task is { DelFlag: null or not "1" } && task.FlowStatus == WorkflowTaskStatus.Pending
                      && history is null;
        var invalidReason = ResolveInvalidReason(task, history, instance, isAssignee);
        var binding = WorkflowFormBinding.FromStorage(task?.FormBinding ?? history?.FormBinding ?? instance.FormBinding);
        var (formContent, formName, formMissing) = await LoadFormMetadataAsync(binding, instance.Id,
            cancellationToken);

        var actions = new List<MobileTaskActionVo>();
        var approvalNode = WorkflowNodeKindConfig.Parse(node?.Ext).IsApproval;
        if (pending && isAssignee && invalidReason is null && !formMissing && approvalNode
            && task!.NodeType == WorkflowNodeType.Between)
        {
            var skips = await definitions.GetSkipsAsync(definition.Id, cancellationToken);
            if (skips.Any(skip => skip.NowNodeCode == nodeCode && skip.SkipType == WorkflowSkipType.Pass))
            {
                actions.Add(new MobileTaskActionVo { Code = "approve", Type = "approve", Label = "同意" });
            }
            if (skips.Any(skip => skip.NowNodeCode == nodeCode && skip.SkipType == WorkflowSkipType.Reject))
            {
                actions.Add(new MobileTaskActionVo { Code = "reject", Type = "reject", Label = "驳回" });
            }
            var targets = await LoadTransferTargetsAsync(userId, cancellationToken);
            actions.Add(new MobileTaskActionVo
            {
                Code = "transfer",
                Type = "transfer",
                Label = "转办",
                Targets = targets
            });
        }
        if (pending && isAssignee && invalidReason is null && actions.Count == 0)
        {
            invalidReason = formMissing ? "表单版本不存在，暂不能办理" : "当前节点没有可办理动作";
        }

        var variable = history?.Variable ?? instance.Variable;
        var projection = await MobileTaskProjection.BuildAsync(fsql, variable, formContent, formName, node,
            cancellationToken);
        var creatorName = instance.CreateBy is { } creatorId
            ? (await directory.GetUserNamesAsync([creatorId], cancellationToken)).GetValueOrDefault(creatorId)
            : null;
        var ccQuery = fsql.Select<FlowCc>()
            .Where(item => item.InstanceId == instance.Id
                           && item.UserId == userId
                           && item.ReadStatus != WorkflowCcReadStatus.Read
                           && (item.DelFlag == null || item.DelFlag != "1"));
        if (history is not null)
        {
            ccQuery = ccQuery.Where(item => item.HisTaskId == history.Id);
        }
        var ccUnread = await ccQuery.AnyAsync(cancellationToken);
        var timeline = await BuildTimelineAsync(instance, cancellationToken);
        var (formCustom, formPath) = FormBindingView.Of(task?.FormBinding ?? history?.FormBinding ?? instance.FormBinding);
        return new MobileTaskDetailVo
        {
            Id = taskId,
            TaskId = taskId,
            DefinitionId = definition.Id,
            InstanceId = instance.Id,
            DefinitionVersion = instance.DefinitionVersion ?? definition.Version,
            FlowName = definition.FlowName,
            FlowCode = definition.FlowCode,
            BusinessId = instance.BusinessId,
            BusinessCode = instance.BusinessCode,
            BusinessTitle = instance.BusinessTitle,
            Title = instance.BusinessTitle ?? definition.FlowName,
            NodeCode = nodeCode,
            NodeName = task?.NodeName ?? history?.NodeName ?? node?.NodeName,
            NodeType = task?.NodeType ?? history?.NodeType,
            FormCustom = formCustom,
            FormPath = binding.IsOnline ? formPath : null,
            FlowStatus = instance.FlowStatus,
            FlowTaskStatus = task?.FlowStatus ?? history?.FlowStatus,
            CreateTime = task?.CreateTime ?? history?.CreateTime,
            UpdateTime = history?.UpdateTime ?? task?.UpdateTime,
            CreateBy = instance.CreateBy,
            CreateByName = creatorName,
            Unread = ccUnread,
            Version = pending ? task?.Version ?? 1 : 0,
            ReadOnly = actions.Count == 0,
            InvalidReason = invalidReason,
            Actions = actions,
            AvailableActions = actions,
            FormSections = projection.Sections,
            FormValues = projection.Values,
            FieldPermissions = projection.Permissions,
            Attachments = projection.Attachments,
            Timeline = timeline
        };
    }

    private async Task<(string? Content, string? Name, bool Missing)> LoadFormMetadataAsync(
        WorkflowFormBinding binding, long instanceId, CancellationToken ct)
    {
        if (!binding.IsOnline || binding.FormId is not { } formId)
        {
            return (null, null, false);
        }
        var form = await forms.GetAsync(formId, ct);
        if (form is null || form.FormType != FlowForm.TypeInternal)
        {
            return (null, form?.FormName, form is null);
        }
        var version = await ExecuteFlowFormCommandHandler.ResolveInstanceVersionAsync(forms, formDataRepository,
            form, instanceId, ct);
        return version is null ? (null, form.FormName, true) : (version.FormContent, form.FormName, false);
    }

    private static string? ResolveInvalidReason(FlowTask? task, FlowHisTask? history, FlowInstance instance,
        bool isAssignee)
    {
        if (history is not null || task is null || task.DelFlag == "1" || task.FlowStatus != WorkflowTaskStatus.Pending)
        {
            return "任务已办理或已失效";
        }
        if (!WorkflowInstanceState.CanRun(instance.FlowStatus))
        {
            return WorkflowMessages.InstanceFinished;
        }
        if (instance.ActivityStatus == WorkflowActivityStatus.Suspended)
        {
            return "流程已挂起，暂不能办理";
        }
        return isAssignee ? null : "当前用户不是该任务的办理人";
    }

    private async Task<IReadOnlyList<MobileTransferTargetVo>> LoadTransferTargetsAsync(long userId, CancellationToken ct)
    {
        if (currentUser.DeptId is not { } deptId)
        {
            return [];
        }
        var page = await directory.ListUsersAsync(null, null, deptId, 1, 100, ct);
        var enabledIds = (await directory.GetEnabledUserIdsAsync(
            page.Items.Select(item => item.Id).ToArray(), ct)).ToHashSet();
        return page.Items
            .Where(item => item.Id > 0 && item.Id != userId && enabledIds.Contains(item.Id))
            .Select(item => new MobileTransferTargetVo
            {
                UserId = item.Id.ToString(CultureInfo.InvariantCulture),
                UserName = item.Name ?? item.Code ?? item.Id.ToString(CultureInfo.InvariantCulture)
            }).ToList();
    }

    private async Task<IReadOnlyList<MobileTimelineItemVo>> BuildTimelineAsync(FlowInstance instance, CancellationToken ct)
    {
        var entries = new List<(DateTime? Time, string Action, long? ActorId, string? Comment)>();
        entries.Add((instance.CreateTime, "发起流程", instance.CreateBy, null));
        var tasks = await fsql.Select<FlowTask>()
            .Where(item => item.InstanceId == instance.Id
                           && item.FlowStatus == WorkflowTaskStatus.Pending
                           && (item.DelFlag == null || item.DelFlag != "1"))
            .ToListAsync(ct);
        foreach (var task in tasks)
        {
            var actors = await fsql.Select<FlowTaskUser>()
                .Where(item => item.TaskId == task.Id && (item.DelFlag == null || item.DelFlag != "1"))
                .ToListAsync(item => item.UserId, ct);
            entries.Add((task.CreateTime, $"{task.NodeName ?? task.NodeCode}：等待办理",
                actors.Count == 1 ? actors[0] : null, null));
        }

        var history = await fsql.Select<FlowHisTask>()
            .Where(item => item.InstanceId == instance.Id
                           && item.NodeType == WorkflowNodeType.Between
                           && (item.DelFlag == null || item.DelFlag != "1"))
            .OrderBy(item => item.UpdateTime)
            .ToListAsync(ct);
        foreach (var item in history)
        {
            entries.Add((item.UpdateTime ?? item.CreateTime,
                $"{item.NodeName ?? item.NodeCode}：{HistoryAction(item)}",
                ParseSingleActor(item.Approver), item.Message));
        }

        var actorIds = entries.Where(item => item.ActorId is { } id && id > 0)
            .Select(item => item.ActorId!.Value).Distinct().ToArray();
        var names = actorIds.Length == 0
            ? new Dictionary<long, string>()
            : await directory.GetUserNamesAsync(actorIds, ct);
        return entries
            .Select(item => new MobileTimelineItemVo
            {
                Time = item.Time,
                Action = item.Action,
                Actor = item.ActorId is { } actorId
                    ? names.GetValueOrDefault(actorId) ?? actorId.ToString(CultureInfo.InvariantCulture)
                    : "多人",
                Comment = item.Comment
            })
            .OrderBy(item => item.Time)
            .ToList();
    }

    private static long? ParseSingleActor(string? value)
    {
        var ids = value?.Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(id => long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)).ToArray();
        return ids is { Length: 1 } && long.TryParse(ids[0], out var id) ? id : null;
    }

    private static string HistoryAction(FlowHisTask task) => task.SkipType switch
    {
        WorkflowSkipType.Pass => "通过",
        WorkflowSkipType.Reject => "退回",
        _ => task.FlowStatus switch
        {
            WorkflowTaskStatus.Transfer => "转办",
            WorkflowTaskStatus.Depute => "委派",
            WorkflowTaskStatus.AddSignature => "加签",
            WorkflowTaskStatus.ReductionSignature => "减签",
            WorkflowTaskStatus.Termination => "终止",
            _ => "已处理"
        }
    };
}