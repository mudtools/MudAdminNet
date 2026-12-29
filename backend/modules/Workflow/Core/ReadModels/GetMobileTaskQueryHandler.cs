using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 移动任务详情：参与人守卫、无副作用表单读取、服务端动作与精简轨迹。
/// <para>
/// 动作可用性一律由服务端按引擎前置条件判定后下发（<c>actions</c> 只含可用动作，前端不得自行推断）：
/// 同意/驳回看节点跳过连线，认领看节点 candidate 兜底且任务无办理人，
/// 转办/加签看直属部门内是否有可选目标，减签看是否还剩可移除的待办办理人。
/// </para>
/// </summary>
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
        // 认领判定必须与引擎同口径（ClaimAsync 判「任务上没有任何办理人行」），因此这里不能带 UserId > 0 过滤
        var taskUsers = await fsql.Select<FlowTaskUser>()
            .Where(item => associatedIds.Contains(item.TaskId)
                           && (item.DelFlag == null || item.DelFlag != "1"))
            .ToListAsync(cancellationToken);
        var isAssignee = taskUsers.Any(item => item.UserId == userId);
        var pending = task is { DelFlag: null or not "1" } && task.FlowStatus == WorkflowTaskStatus.Pending
                      && history is null;
        var stateReason = ResolveStateReason(task, history, instance);
        var binding = WorkflowFormBinding.FromStorage(task?.FormBinding ?? history?.FormBinding ?? instance.FormBinding);
        var (formContent, formName, formMissing) = await LoadFormMetadataAsync(binding, instance.Id,
            cancellationToken);

        // 候选池认领：节点「无人可审」兜底为 candidate 且任务上还没有任何办理人行（与 ClaimAsync 同口径）。
        // 认领者天然不是办理人，所以必须先算它再定 invalidReason，否则会把可认领任务误标成「不是办理人」。
        var claimable = stateReason is null && !formMissing && taskUsers.Count == 0 && node is not null
                        && WorkflowApproverFallback.Parse(node).Mode == WorkflowFallbackMode.Candidate;
        var invalidReason = stateReason ?? (isAssignee || claimable ? null : "当前用户不是该任务的办理人");

        var actions = new List<MobileTaskActionVo>();
        if (claimable)
        {
            actions.Add(NewAction("claim", "认领"));
        }
        var approvalNode = WorkflowNodeKindConfig.Parse(node?.Ext).IsApproval;
        if (stateReason is null && isAssignee && !formMissing && approvalNode
            && task!.NodeType == WorkflowNodeType.Between)
        {
            var skips = await definitions.GetSkipsAsync(definition.Id, cancellationToken);
            if (skips.Any(skip => skip.NowNodeCode == nodeCode && skip.SkipType == WorkflowSkipType.Pass))
            {
                actions.Add(NewAction("approve", "同意"));
            }
            if (skips.Any(skip => skip.NowNodeCode == nodeCode && skip.SkipType == WorkflowSkipType.Reject))
            {
                actions.Add(NewAction("reject", "驳回"));
            }

            // 转办/加签目标同源：直属部门内启用用户（排除自己）；再按引擎去重规则剔掉必然报错的重复目标
            var deptTargets = await LoadDeptTargetsAsync(userId, cancellationToken);
            var transferTargets = ExcludeExisting(deptTargets, taskUsers, WorkflowUserType.Transfer);
            if (transferTargets.Count > 0)
            {
                actions.Add(NewAction("transfer", "转办", ["userId"], transferTargets));
            }
            var addTargets = ExcludeExisting(deptTargets, taskUsers, WorkflowUserType.Approver);
            if (addTargets.Count > 0)
            {
                actions.Add(NewAction("addSignature", "加签", ["userIds"], addTargets));
            }
            var reduceTargets = await LoadReduceTargetsAsync(taskUsers, userId, cancellationToken);
            if (reduceTargets.Count > 0)
            {
                actions.Add(NewAction("reductionSignature", "减签", ["userIds"], reduceTargets));
            }
        }
        if (stateReason is null && isAssignee && actions.Count == 0)
        {
            invalidReason = formMissing ? "表单版本不存在，暂不能办理" : "当前节点没有可办理动作";
        }

        var variable = history?.Variable ?? instance.Variable;
        var projection = await MobileTaskProjection.BuildAsync(fsql, variable, formContent, formName, node,
            cancellationToken);
        var creatorName = instance.CreateBy is { } creatorId
            ? (await directory.GetUserNamesAsync([creatorId], cancellationToken)).GetValueOrDefault(creatorId)
            : null;
        var ccRows = await fsql.Select<FlowCc>()
            .Where(item => item.InstanceId == instance.Id
                           && item.UserId == userId
                           && (item.DelFlag == null || item.DelFlag != "1"))
            .ToListAsync(cancellationToken);
        // 详情由历史任务解析时只认该历史任务对应的抄送行；待办详情沿用原口径（实例内任意抄送行）
        var scopedCc = history is null ? ccRows : ccRows.Where(item => item.HisTaskId == history.Id).ToList();
        var ccUnread = scopedCc.Any(item => item.ReadStatus != WorkflowCcReadStatus.Read);
        // 抄送已读接口按 flow_cc.his_task_id 定位，优先给未读行，其次取最新一条；已读后仍返回以便幂等重放
        var hisTaskId = scopedCc
            .OrderByDescending(item => item.ReadStatus != WorkflowCcReadStatus.Read)
            .ThenByDescending(item => item.Id)
            .Select(item => (long?)item.HisTaskId)
            .FirstOrDefault();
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
            CcUnread = ccUnread,
            HisTaskId = hisTaskId,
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

    /// <summary>组装一个服务端已判定可用的动作；<c>enabled</c> 恒为 true，动作缺席即不可用。</summary>
    private static MobileTaskActionVo NewAction(string code, string label,
        IReadOnlyList<string>? requiredFields = null, IReadOnlyList<MobileTransferTargetVo>? targets = null) => new()
    {
        Code = code,
        Type = code,
        Label = label,
        Enabled = true,
        RequiredFields = requiredFields ?? [],
        Targets = targets
    };

    /// <summary>剔掉任务上已具备指定身份的目标：引擎对重复目标直接报「该用户已在此任务中/已是办理人」。</summary>
    private static List<MobileTransferTargetVo> ExcludeExisting(
        IReadOnlyList<(long Id, MobileTransferTargetVo Target)> candidates, IReadOnlyList<FlowTaskUser> taskUsers,
        string userType)
    {
        var existing = taskUsers.Where(item => item.Type == userType && item.UserId > 0)
            .Select(item => item.UserId).ToHashSet();
        return candidates.Where(item => !existing.Contains(item.Id)).Select(item => item.Target).ToList();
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
        var version = await WorkflowFormSubmissionService.ResolveInstanceVersionAsync(forms, formDataRepository,
            form, instanceId, ct);
        return version is null ? (null, form.FormName, true) : (version.FormContent, form.FormName, false);
    }

    /// <summary>任务/实例层面的不可办理原因（不含「是不是办理人」，认领动作不受办理人身份限制）。</summary>
    private static string? ResolveStateReason(FlowTask? task, FlowHisTask? history, FlowInstance instance)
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
        return null;
    }

    /// <summary>
    /// 转办/加签候选目标：当前用户直属部门内启用用户（排除自己）。
    /// 与引擎 <c>EnsureAddTargetsAsync</c> 对齐——移动端（deviceType=app）目标必须同部门且未停用，
    /// 否则提交必然被拒；目标为空时对应动作整体不下发。
    /// </summary>
    private async Task<IReadOnlyList<(long Id, MobileTransferTargetVo Target)>> LoadDeptTargetsAsync(long userId,
        CancellationToken ct)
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
            .Select(item => (Id: item.Id, Target: new MobileTransferTargetVo
            {
                UserId = item.Id.ToString(CultureInfo.InvariantCulture),
                UserName = item.Name ?? item.Code ?? item.Id.ToString(CultureInfo.InvariantCulture)
            }))
            .ToList();
    }

    /// <summary>
    /// 减签候选目标：任务上除自己以外的待办办理人（审批人/转办人/委托人）。
    /// 引擎要求「减签后至少保留一位办理人」，候选覆盖全部待办人时不下发，避免前端提交必失败。
    /// </summary>
    private async Task<IReadOnlyList<MobileTransferTargetVo>> LoadReduceTargetsAsync(
        IReadOnlyList<FlowTaskUser> taskUsers, long userId, CancellationToken ct)
    {
        var todoIds = taskUsers
            .Where(item => item.UserId > 0 && item.Type is WorkflowUserType.Approver or WorkflowUserType.Transfer
                or WorkflowUserType.Delegate)
            .Select(item => item.UserId).Distinct().ToArray();
        var reduceIds = todoIds.Where(id => id != userId).ToArray();
        if (reduceIds.Length == 0 || reduceIds.Length >= todoIds.Length)
        {
            return [];
        }
        // 引擎只要求减签目标「存在」（停用用户也允许被清理），目录里查不到的目标直接剔除
        var names = await directory.GetUserNamesAsync(reduceIds, ct);
        return reduceIds.Where(names.ContainsKey)
            .Select(id => new MobileTransferTargetVo
            {
                UserId = id.ToString(CultureInfo.InvariantCulture),
                UserName = names[id]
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