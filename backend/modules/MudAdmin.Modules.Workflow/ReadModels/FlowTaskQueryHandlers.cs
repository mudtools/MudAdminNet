using System.Globalization;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 待办任务分页 Handler（对应源 FlwTaskMapper.getListRunTask）：
/// 任务 + 定义 + 实例 + 业务扩展 四表左连（不 join flow_task_user，避免一人多角色导致的重复行）；
/// "我的待办"先按 flow_task_user(1/2/3) 解析任务 id 集合；实例处于运行态（含退回 back）才出待办。
/// </summary>
public sealed class GetFlowTaskWaitPageQueryHandler(IFreeSql fsql, ICurrentUser currentUser)
    : IQueryHandler<GetFlowTaskWaitPageQuery, PageResult<FlowTaskVo>>
{
    public async ValueTask<PageResult<FlowTaskVo>> Handle(GetFlowTaskWaitPageQuery query, CancellationToken cancellationToken)
    {
        var filter = query.Filter;
        var select = fsql.Select<FlowTask, FlowDefinition, FlowInstance, FlowInstanceBizExt>()
            .LeftJoin((t, d, i, biz) => d.Id == t.DefinitionId)
            .LeftJoin((t, d, i, biz) => i.Id == t.InstanceId)
            .LeftJoin((t, d, i, biz) => biz.InstanceId == i.Id)
            .Where((t, d, i, biz) => (t.DelFlag == null || t.DelFlag != "1")
                                     && t.NodeType == WorkflowNodeType.Between);

        if (!query.All)
        {
            var taskIds = await LoadMyTaskIdsAsync(fsql, currentUser.UserId, cancellationToken);
            select = select.Where((t, d, i, biz) => taskIds.Contains(t.Id));
        }

        // 运行态是公共条件（"全部待办"同样只应看到运行中的流程）：
        // 退回(back)实例上重新生成的待办必须可见，否则申请人无法重新提交；
        // 已结束实例（finish/invalid/termination）即便残留任务行也不应出现。
        var running = WorkflowStatus.Running;
        select = select.Where((t, d, i, biz) => running.Contains(i.FlowStatus));

        select = ApplyFilters(select, filter);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);
        var rows = await select
            .OrderByDescending((t, d, i, biz) => t.CreateTime)
            .OrderByDescending((t, d, i, biz) => t.UpdateTime)
            .Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync((t, d, i, biz) => new FlowTaskVo
            {
                Id = t.Id,
                CreateTime = t.CreateTime,
                UpdateTime = t.UpdateTime,
                DefinitionId = t.DefinitionId,
                InstanceId = t.InstanceId,
                FlowName = d.FlowName,
                BusinessId = i.BusinessId,
                NodeCode = t.NodeCode,
                NodeName = t.NodeName,
                NodeType = t.NodeType,
                FormBindingSnapshot = t.FormBinding,
                FlowCode = d.FlowCode,
                Version = d.Version,
                FlowStatus = i.FlowStatus,
                Category = d.Category,
                CreateBy = i.CreateBy,
                BusinessCode = biz.BusinessCode,
                BusinessTitle = biz.BusinessTitle
            }, cancellationToken);

        foreach (var row in rows)
        {
            (row.FormCustom, row.FormPath) = FormBindingView.Of(row.FormBindingSnapshot);
        }

        await FillAssigneeAsync(fsql, rows, cancellationToken);
        return PageResult.Build(rows, total);
    }

    internal static ISelect<FlowTask, FlowDefinition, FlowInstance, FlowInstanceBizExt> ApplyFilters(
        ISelect<FlowTask, FlowDefinition, FlowInstance, FlowInstanceBizExt> select, FlowTaskBo filter)
    {
        if (!string.IsNullOrWhiteSpace(filter.NodeName))
        {
            select = select.Where((t, d, i, biz) => t.NodeName!.Contains(filter.NodeName!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowName))
        {
            select = select.Where((t, d, i, biz) => d.FlowName.Contains(filter.FlowName!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowCode))
        {
            select = select.Where((t, d, i, biz) => d.FlowCode.Contains(filter.FlowCode!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowStatus))
        {
            select = select.Where((t, d, i, biz) => i.FlowStatus.Contains(filter.FlowStatus!));
        }
        if (filter.InstanceId is { } instanceId)
        {
            select = select.Where((t, d, i, biz) => t.InstanceId == instanceId);
        }
        if (filter.CreateByIds is { Length: > 0 } createByIds)
        {
            select = select.Where((t, d, i, biz) => i.CreateBy != null && createByIds.Contains(i.CreateBy.Value));
        }
        if (filter.BeginTime is { } beginTime)
        {
            select = select.Where((t, d, i, biz) => t.CreateTime >= beginTime);
        }
        if (filter.EndTime is { } endTime)
        {
            select = select.Where((t, d, i, biz) => t.CreateTime < endTime);
        }
        return select;
    }

    /// <summary>
    /// 我的待办任务 id（flow_task_user.type ∈ APPROVER/TRANSFER/DELEGATE）。
    /// 已删行由 del_flag 全局过滤器排除（FlowTaskUser 继承 LogicalDeleteEntity），此处不再重复拼条件。
    /// </summary>
    internal static async Task<long[]> LoadMyTaskIdsAsync(IFreeSql fsql, long? userId, CancellationToken ct)
    {
        if (userId is null)
        {
            return [];
        }

        var rows = await fsql.Select<FlowTaskUser>()
            .Where(a => a.UserId == userId.Value
                        && (a.Type == WorkflowUserType.Approver
                            || a.Type == WorkflowUserType.Transfer
                            || a.Type == WorkflowUserType.Delegate))
            .ToListAsync(a => a.TaskId, ct);
        return rows.Distinct().ToArray();
    }

    /// <summary>批量回填办理人 id 串（源 wrapAssigneeInfo）与候选池认领标记</summary>
    internal static async Task FillAssigneeAsync(IFreeSql fsql, List<FlowTaskVo> rows, CancellationToken ct)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var taskIds = rows.Select(row => row.Id).ToArray();
        var users = await fsql.Select<FlowTaskUser>()
            .Where(a => taskIds.Contains(a.TaskId) && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(ct);
        var byTask = users.GroupBy(user => user.TaskId)
            .ToDictionary(group => group.Key, group => string.Join(",",
                group.Select(user => user.UserId.ToString(CultureInfo.InvariantCulture))));

        // 候选池兜底节点：无办理人的待办允许用户认领，列表据此渲染「认领」按钮
        var definitionIds = rows.Select(row => row.DefinitionId).Distinct().ToArray();
        var nodeCodes = rows.Select(row => row.NodeCode).Where(code => !string.IsNullOrWhiteSpace(code))
            .Distinct().ToArray();
        var candidateNodes = (await fsql.Select<FlowNode>()
                .Where(a => definitionIds.Contains(a.DefinitionId) && nodeCodes.Contains(a.NodeCode!))
                .ToListAsync(ct))
            .Where(node => WorkflowApproverFallback.Parse(node).Mode == WorkflowFallbackMode.Candidate)
            .Select(node => (node.DefinitionId, node.NodeCode))
            .ToHashSet();

        foreach (var row in rows)
        {
            row.AssigneeIds = byTask.GetValueOrDefault(row.Id);
            row.Claimable = string.IsNullOrWhiteSpace(row.AssigneeIds)
                            && candidateNodes.Contains((row.DefinitionId, row.NodeCode!));
        }
    }
}

/// <summary>
/// 已办任务分页 Handler（对应源 FlwHisTaskMapper.getListFinishTask）：
/// 历史任务 + 实例 + 定义 + 业务扩展；节点类型 ∈ (1,3,4) 且排除抄送记录；"我的已办"按 approver 过滤。
/// </summary>
public sealed class GetFlowTaskFinishPageQueryHandler(IFreeSql fsql, ICurrentUser currentUser)
    : IQueryHandler<GetFlowTaskFinishPageQuery, PageResult<FlowHisTaskVo>>
{
    public async ValueTask<PageResult<FlowHisTaskVo>> Handle(GetFlowTaskFinishPageQuery query, CancellationToken cancellationToken)
    {
        var filter = query.Filter;
        var select = fsql.Select<FlowHisTask, FlowInstance, FlowDefinition, FlowInstanceBizExt>()
            .LeftJoin((a, i, d, biz) => i.Id == a.InstanceId)
            .LeftJoin((a, i, d, biz) => d.Id == a.DefinitionId)
            .LeftJoin((a, i, d, biz) => biz.InstanceId == i.Id)
            .Where((a, i, d, biz) => (a.DelFlag == null || a.DelFlag != "1")
                                     && a.NodeType != null
                                     && (a.NodeType == WorkflowNodeType.Between
                                         || a.NodeType == WorkflowNodeType.Serial
                                         || a.NodeType == WorkflowNodeType.Parallel)
                                     && a.FlowStatus != WorkflowTaskStatus.Copy);

        if (!query.All)
        {
            var userId = currentUser.UserId?.ToString(CultureInfo.CurrentCulture);
            select = select.Where((a, i, d, biz) => a.NodeType == WorkflowNodeType.Between && a.Approver == userId);
        }

        if (!string.IsNullOrWhiteSpace(filter.NodeName))
        {
            select = select.Where((a, i, d, biz) => a.NodeName!.Contains(filter.NodeName!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowName))
        {
            select = select.Where((a, i, d, biz) => d.FlowName.Contains(filter.FlowName!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowCode))
        {
            select = select.Where((a, i, d, biz) => d.FlowCode.Contains(filter.FlowCode!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowStatus))
        {
            select = select.Where((a, i, d, biz) => i.FlowStatus.Contains(filter.FlowStatus!));
        }
        if (filter.CreateByIds is { Length: > 0 } createByIds)
        {
            select = select.Where((a, i, d, biz) => i.CreateBy != null && createByIds.Contains(i.CreateBy.Value));
        }
        if (filter.BeginTime is { } beginTime)
        {
            select = select.Where((a, i, d, biz) => a.CreateTime >= beginTime);
        }
        if (filter.EndTime is { } endTime)
        {
            select = select.Where((a, i, d, biz) => a.CreateTime < endTime);
        }
        if (!string.IsNullOrWhiteSpace(filter.Category) && long.TryParse(filter.Category, out var categoryId))
        {
            var categoryIds = await FlowDefinitionProjection.ExpandCategoryIdsAsync(fsql, categoryId, cancellationToken);
            select = select.Where((a, i, d, biz) => d.Category != null && categoryIds.Contains(d.Category));
        }

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);
        var rows = await select
            .OrderByDescending((a, i, d, biz) => a.CreateTime)
            .OrderByDescending((a, i, d, biz) => a.UpdateTime)
            .Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync((a, i, d, biz) => new FlowHisTaskVo
            {
                Id = a.Id,
                CreateTime = a.CreateTime,
                UpdateTime = a.UpdateTime,
                DefinitionId = a.DefinitionId,
                FlowName = d.FlowName,
                InstanceId = a.InstanceId,
                TaskId = a.TaskId,
                CooperateType = a.CooperateType,
                BusinessId = i.BusinessId,
                NodeCode = a.NodeCode,
                NodeName = a.NodeName,
                NodeType = a.NodeType,
                TargetNodeCode = a.TargetNodeCode,
                TargetNodeName = a.TargetNodeName,
                Approver = a.Approver,
                Collaborator = a.Collaborator,
                SkipType = a.SkipType,
                FlowStatus = i.FlowStatus,
                FlowTaskStatus = a.FlowStatus,
                Message = a.Message,
                Ext = a.Ext,
                CreateBy = i.CreateBy,
                Category = d.Category,
                FormBindingSnapshot = a.FormBinding,
                FlowCode = d.FlowCode,
                Version = d.Version,
                BusinessCode = biz.BusinessCode,
                BusinessTitle = biz.BusinessTitle
            }, cancellationToken);

        foreach (var row in rows)
        {
            row.RunDuration = WorkflowDuration.Format(row.CreateTime, row.UpdateTime);
            row.CooperateTypeName = CooperateTypeName(row.CooperateType);
            (row.FormCustom, row.FormPath) = FormBindingView.Of(row.FormBindingSnapshot);
        }
        return PageResult.Build(rows, total);
    }

    /// <summary>协作方式展示名（对应源 warm-flow CooperateType.getValueByKey）</summary>
    internal static string? CooperateTypeName(string? cooperateType) => cooperateType switch
    {
        "none" => "无",
        "transfer" => "转办",
        "delegate" => "委派",
        "add_signer" => "加签",
        "remove_signer" => "减签",
        _ => cooperateType
    };
}

/// <summary>
/// 抄送任务分页 Handler（对应源 FlwTaskMapper.getTaskCopyByPage）：
/// flow_cc 接收行关联 flow_his_task，再带出实例/定义/业务扩展；按抄送时间倒序，回填已读状态。
/// </summary>
public sealed class GetFlowTaskCopyPageQueryHandler(IFreeSql fsql, ICurrentUser currentUser)
    : IQueryHandler<GetFlowTaskCopyPageQuery, PageResult<FlowTaskVo>>
{
    public async ValueTask<PageResult<FlowTaskVo>> Handle(GetFlowTaskCopyPageQuery query, CancellationToken cancellationToken)
    {
        var filter = query.Filter;
        if (currentUser.UserId is not { } userId)
        {
            return PageResult.Build<FlowTaskVo>();
        }

        var select = fsql.Select<FlowCc, FlowHisTask, FlowInstance, FlowDefinition, FlowInstanceBizExt>()
            .LeftJoin((a, b, c, d, biz) => b.Id == a.HisTaskId)
            .LeftJoin((a, b, c, d, biz) => c.Id == b.InstanceId)
            .LeftJoin((a, b, c, d, biz) => d.Id == c.DefinitionId)
            .LeftJoin((a, b, c, d, biz) => biz.InstanceId == c.Id)
            .Where((a, b, c, d, biz) => (a.DelFlag == null || a.DelFlag != "1")
                                       && a.UserId == userId);

        if (!string.IsNullOrWhiteSpace(filter.NodeName))
        {
            select = select.Where((a, b, c, d, biz) => b.NodeName!.Contains(filter.NodeName!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowName))
        {
            select = select.Where((a, b, c, d, biz) => d.FlowName.Contains(filter.FlowName!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowCode))
        {
            select = select.Where((a, b, c, d, biz) => d.FlowCode.Contains(filter.FlowCode!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowStatus))
        {
            select = select.Where((a, b, c, d, biz) => c.FlowStatus.Contains(filter.FlowStatus!));
        }
        if (filter.BeginTime is { } beginTime)
        {
            select = select.Where((a, b, c, d, biz) => a.CreateTime >= beginTime);
        }
        if (filter.EndTime is { } endTime)
        {
            select = select.Where((a, b, c, d, biz) => a.CreateTime < endTime);
        }
        if (filter.InstanceId is { } instanceId)
        {
            select = select.Where((a, b, c, d, biz) => b.InstanceId == instanceId);
        }
        if (filter.CreateByIds is { Length: > 0 } createByIds)
        {
            select = select.Where((a, b, c, d, biz) => c.CreateBy != null && createByIds.Contains(c.CreateBy.Value));
        }
        if (!string.IsNullOrWhiteSpace(filter.Category) && long.TryParse(filter.Category, out var categoryId))
        {
            var categoryIds = await FlowDefinitionProjection.ExpandCategoryIdsAsync(fsql, categoryId, cancellationToken);
            select = select.Where((a, b, c, d, biz) => d.Category != null && categoryIds.Contains(d.Category));
        }

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);
        // 接收人 id 是 long 列，FreeSql 不翻译 ToString；先按原生类型投影，再在内存里组装 VO
        var items = await select
            .OrderByDescending((a, b, c, d, biz) => a.CreateTime)
            .OrderByDescending((a, b, c, d, biz) => b.UpdateTime)
            .Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync((a, b, c, d, biz) => new CopyRow
            {
                Id = b.Id,
                CreateTime = a.CreateTime,
                UpdateTime = b.UpdateTime,
                DefinitionId = b.DefinitionId,
                InstanceId = b.InstanceId,
                FlowName = d.FlowName,
                BusinessId = c.BusinessId,
                NodeCode = b.NodeCode,
                NodeName = b.NodeName,
                NodeType = b.NodeType,
                // 历史任务行未落快照时退回实例默认绑定（抄送呈现与待办/已办一致）
                FormBindingSnapshot = b.FormBinding ?? c.FormBinding,
                FlowCode = d.FlowCode,
                Version = d.Version,
                FlowStatus = c.FlowStatus,
                Category = d.Category,
                CcUserId = a.UserId,
                ReadStatus = a.ReadStatus,
                CreateBy = c.CreateBy,
                BusinessCode = biz.BusinessCode,
                BusinessTitle = biz.BusinessTitle
            }, cancellationToken);

        var rows = items.Select(item =>
        {
            var (formCustom, formPath) = FormBindingView.Of(item.FormBindingSnapshot);
            return new FlowTaskVo
            {
                Id = item.Id,
            CreateTime = item.CreateTime,
            UpdateTime = item.UpdateTime,
            DefinitionId = item.DefinitionId,
            InstanceId = item.InstanceId,
            FlowName = item.FlowName,
            BusinessId = item.BusinessId,
            NodeCode = item.NodeCode,
            NodeName = item.NodeName,
            NodeType = item.NodeType ?? 0,
            FormCustom = formCustom,
            FormPath = formPath,
            FlowCode = item.FlowCode,
            Version = item.Version,
            FlowStatus = item.FlowStatus,
            Category = item.Category,
            ProcessedBy = item.CcUserId.ToString(CultureInfo.InvariantCulture),
            CreateBy = item.CreateBy,
            BusinessCode = item.BusinessCode,
            BusinessTitle = item.BusinessTitle,
            CcUnread = item.ReadStatus != WorkflowCcReadStatus.Read
            };
        }).ToList();

        return PageResult.Build(rows, total);
    }

    /// <summary>抄送分页原生投影（避免在 SQL 里转换 long 接收人 id）</summary>
    private sealed class CopyRow
    {
        public long Id { get; set; }
        public DateTime? CreateTime { get; set; }
        public DateTime? UpdateTime { get; set; }
        public long DefinitionId { get; set; }
        public long InstanceId { get; set; }
        public string? FlowName { get; set; }
        public string? BusinessId { get; set; }
        public string? NodeCode { get; set; }
        public string? NodeName { get; set; }
        public int? NodeType { get; set; }
        public string? FormBindingSnapshot { get; set; }
        public string? FlowCode { get; set; }
        public string? Version { get; set; }
        public string? FlowStatus { get; set; }
        public string? Category { get; set; }
        public long CcUserId { get; set; }
        public string? ReadStatus { get; set; }
        public long? CreateBy { get; set; }
        public string? BusinessCode { get; set; }
        public string? BusinessTitle { get; set; }
    }
}

/// <summary>
/// 任务详情 Handler（源 <c>FlwTaskServiceImpl.selectById</c>）：任务 + 定义 + 实例 + 业务扩展，
/// 并补充按钮权限、节点自定义参数、抄送人、申请人节点标记与读权限校验。
/// </summary>
public sealed class GetFlowTaskQueryHandler(IFreeSql fsql, ICurrentUser currentUser)
    : IQueryHandler<GetFlowTaskQuery, FlowTaskVo?>
{
    public async ValueTask<FlowTaskVo?> Handle(GetFlowTaskQuery query, CancellationToken cancellationToken)
    {
        var vo = await LoadAsync(query.TaskId, cancellationToken);
        if (vo is null)
        {
            return null;
        }

        await EnsureReadAccessAsync(vo, cancellationToken);

        var node = await fsql.Select<FlowNode>()
            .Where(a => a.DefinitionId == vo.DefinitionId
                        && a.NodeCode == vo.NodeCode
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync(cancellationToken);
        var ext = WorkflowNodeEventConfig.ReadExt(node?.Ext);
        vo.NodeKind = WorkflowNodeKindConfig.Parse(node?.Ext).Kind;
        // 节点未配置按钮权限（ext 无该键或值为空）时回退设计器默认集：
        // MIMIC 新建节点不会写 ext，若不兜底审批页只剩「通过」，与设计期预期不一致。
        var configured = SplitList(ext.GetValueOrDefault(WorkflowConstants.ExtButtonPermission));
        vo.ButtonList = configured.Count > 0 ? configured : WorkflowConstants.DefaultButtonPermissions;
        vo.VarList = ParseKeyValues(ext.GetValueOrDefault("VariablesEnum"));
        vo.CopyList = [];

        var nodes = await fsql.Select<FlowNode>()
            .Where(a => a.DefinitionId == vo.DefinitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);
        var skips = await fsql.Select<FlowSkip>()
            .Where(a => a.DefinitionId == vo.DefinitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);
        vo.ApplyNode = string.Equals(WorkflowPath.ResolveApplyNode(nodes, skips).NodeCode, vo.NodeCode,
            StringComparison.Ordinal);
        return vo;
    }

    private async Task<FlowTaskVo?> LoadAsync(long taskId, CancellationToken ct)
    {
        var vo = await fsql.Select<FlowTask, FlowDefinition, FlowInstance, FlowInstanceBizExt>()
            .LeftJoin((t, d, i, biz) => d.Id == t.DefinitionId)
            .LeftJoin((t, d, i, biz) => i.Id == t.InstanceId)
            .LeftJoin((t, d, i, biz) => biz.InstanceId == i.Id)
            .Where((t, d, i, biz) => t.Id == taskId && (t.DelFlag == null || t.DelFlag != "1"))
            .FirstAsync((t, d, i, biz) => new FlowTaskVo
            {
                Id = t.Id,
                CreateTime = t.CreateTime,
                UpdateTime = t.UpdateTime,
                DefinitionId = t.DefinitionId,
                InstanceId = t.InstanceId,
                FlowName = d.FlowName,
                BusinessId = i.BusinessId,
                NodeCode = t.NodeCode,
                NodeName = t.NodeName,
                NodeType = t.NodeType,
                FormBindingSnapshot = t.FormBinding,
                FlowCode = d.FlowCode,
                Version = d.Version,
                FlowStatus = i.FlowStatus,
                Category = d.Category,
                CreateBy = i.CreateBy,
                BusinessCode = biz.BusinessCode,
                BusinessTitle = biz.BusinessTitle
            }, ct);
        if (vo is not null)
        {
            (vo.FormCustom, vo.FormPath) = FormBindingView.Of(vo.FormBindingSnapshot);
        }
        return vo;
    }

    /// <summary>读权限（源 checkTaskReadAccess）：管理员 / 发起人 / 当前任务办理人可查看</summary>
    private async Task EnsureReadAccessAsync(FlowTaskVo vo, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        if (currentUser.IsAdmin || userId is null)
        {
            return;
        }

        var instance = await fsql.Select<FlowInstance>()
            .Where(a => a.Id == vo.InstanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync(ct);
        if (instance?.CreateBy == userId)
        {
            return;
        }

        var users = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == vo.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(ct);
        if (userId is { } currentUserId && users.Any(user => user.UserId == currentUserId))
        {
            return;
        }

        throw new ServiceException("无权查看该任务!");
    }

    /// <summary>逗号分隔的多值配置（ButtonPermissionEnum）</summary>
    private static IReadOnlyList<string> SplitList(string? text)
        => string.IsNullOrWhiteSpace(text)
            ? []
            : text.Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>key=value 形式的节点自定义参数（VariablesEnum）</summary>
    private static IReadOnlyDictionary<string, string> ParseKeyValues(string? text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        foreach (var pair in text.Split([',', '，'], StringSplitOptions.RemoveEmptyEntries
                                                         | StringSplitOptions.TrimEntries))
        {
            var index = pair.IndexOf('=');
            if (index <= 0)
            {
                continue;
            }
            result[pair[..index].Trim()] = pair[(index + 1)..].Trim();
        }
        return result;
    }
}

/// <summary>任务办理人 Handler（源 currentTaskAllUser：flow_task_user 关联 id → 用户昵称）</summary>
public sealed class GetCurrentTaskUsersQueryHandler(IFreeSql fsql, ISystemDirectory directory)
    : IQueryHandler<GetCurrentTaskUsersQuery, IReadOnlyList<WorkflowTaskUserVo>>
{
    public async ValueTask<IReadOnlyList<WorkflowTaskUserVo>> Handle(GetCurrentTaskUsersQuery query,
        CancellationToken cancellationToken)
    {
        var users = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == query.TaskId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(cancellationToken);

        var ids = users.Select(user => user.UserId)
            .Where(id => id > 0)
            .Distinct()
            .ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        var names = await directory.GetUserNamesAsync(ids, cancellationToken);
        return ids.Select(id => new WorkflowTaskUserVo
        {
            UserId = id,
            NickName = names.GetValueOrDefault(id)
        }).ToList();
    }
}

/// <summary>
/// 下一节点 Handler（源 FlwTaskServiceImpl.getNextNodeList）：从当前任务节点按 PASS 跳转广度优先遍历，
/// 网关分支按条件求值（变量缺失/条件不满足的分支跳过，而非抛错），只回传中间节点供"选择下一审批人"。
/// </summary>
public sealed class GetNextNodeListQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetNextNodeListQuery, IReadOnlyList<WorkflowNodeVo>>
{
    public async ValueTask<IReadOnlyList<WorkflowNodeVo>> Handle(GetNextNodeListQuery query, CancellationToken cancellationToken)
    {
        var task = await fsql.Select<FlowTask>()
                       .Where(a => a.Id == query.TaskId && (a.DelFlag == null || a.DelFlag != "1"))
                       .FirstAsync(cancellationToken)
                   ?? throw new DomainException("任务不存在！");

        var nodes = await fsql.Select<FlowNode>()
            .Where(a => a.DefinitionId == task.DefinitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);
        var skips = await fsql.Select<FlowSkip>()
            .Where(a => a.DefinitionId == task.DefinitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);

        var instance = await fsql.Select<FlowInstance>()
            .Where(a => a.Id == task.InstanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync(cancellationToken);
        var variables = WorkflowVariables.ToMap(instance?.Variable);
        if (query.Variables is not null)
        {
            foreach (var (key, value) in query.Variables)
            {
                variables[key] = value;
            }
        }

        var result = new List<WorkflowNodeVo>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<FlowNode>();

        foreach (var node in ExpandFrom(nodes, skips, task.NodeCode, variables))
        {
            queue.Enqueue(node);
        }

        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (!visited.Add(node.NodeCode) || node.NodeType == WorkflowNodeType.End)
            {
                continue;
            }

            if (node.NodeType == WorkflowNodeType.Between)
            {
                result.Add(MapNode(node));
            }

            foreach (var next in ExpandFrom(nodes, skips, node.NodeCode, variables))
            {
                queue.Enqueue(next);
            }
        }

        return result;
    }

    private static IReadOnlyList<FlowNode> ExpandFrom(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        string nodeCode, IReadOnlyDictionary<string, object?> variables)
    {
        try
        {
            var next = WorkflowPath.ResolveNextNode(nodes, skips, nodeCode, WorkflowSkipType.Pass, null);
            return WorkflowPath.ExpandGateway(nodes, skips, next, variables);
        }
        catch (DomainException)
        {
            // 源端同样在条件变量缺失时跳过该分支（NULL_CONDITION_VALUE / NULL_SKIP_TYPE）
            return [];
        }
    }

    internal static WorkflowNodeVo MapNode(FlowNode node)
    {
        var (formCustom, formPath) = FormBindingView.Of(node.FormBinding);
        return new WorkflowNodeVo
        {
            NodeCode = node.NodeCode,
            NodeName = node.NodeName,
            NodeType = node.NodeType,
            PermissionFlag = node.PermissionFlag,
            NodeRatio = node.NodeRatio,
            AnyNodeSkip = node.AnyNodeSkip,
            FormCustom = formCustom,
            FormPath = formPath,
            Ext = node.Ext
        };
    }
}

/// <summary>
/// 可退回节点 Handler（源 FlwTaskServiceImpl.getBackTaskNode）：
/// 固定驳回节点（any_node_skip）优先；受托人只能退回当前节点；否则沿 PASS 跳转反向遍历，
/// 取"历史任务办理过的中间节点"作为可退回目标，无历史时回退到直接前驱。
/// </summary>
public sealed class GetBackTaskNodesQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetBackTaskNodesQuery, IReadOnlyList<WorkflowNodeVo>>
{
    public async ValueTask<IReadOnlyList<WorkflowNodeVo>> Handle(GetBackTaskNodesQuery query, CancellationToken cancellationToken)
    {
        var task = await fsql.Select<FlowTask>()
                       .Where(a => a.Id == query.TaskId && (a.DelFlag == null || a.DelFlag != "1"))
                       .FirstAsync(cancellationToken)
                   ?? throw new DomainException("任务不存在！");

        var nodes = await fsql.Select<FlowNode>()
            .Where(a => a.DefinitionId == task.DefinitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);
        var currentNode = nodes.FirstOrDefault(node => node.NodeCode == query.NowNodeCode)
                          ?? throw new DomainException($"节点【{query.NowNodeCode}】不存在！");

        if (!string.IsNullOrWhiteSpace(currentNode.AnyNodeSkip))
        {
            return nodes.Where(node => node.NodeCode == currentNode.AnyNodeSkip)
                .Select(GetNextNodeListQueryHandler.MapNode)
                .ToList();
        }

        var hasDepute = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == task.Id
                        && a.Type == WorkflowUserType.Delegate
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .AnyAsync(cancellationToken);
        if (hasDepute)
        {
            return [GetNextNodeListQueryHandler.MapNode(currentNode)];
        }

        var skips = await fsql.Select<FlowSkip>()
            .Where(a => a.DefinitionId == task.DefinitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);
        // 只取"审批类"留痕：协作留痕（skip_type=NONE）与抄送留痕（flow_status=copy）不代表节点已办理
        var noneSkip = WorkflowSkipType.None;
        var copyStatus = WorkflowTaskStatus.Copy;
        var hisCodes = (await fsql.Select<FlowHisTask>()
                .Where(a => a.InstanceId == task.InstanceId
                            && a.NodeType == WorkflowNodeType.Between
                            && a.SkipType != null
                            && a.SkipType != noneSkip
                            && a.FlowStatus != copyStatus
                            && (a.DelFlag == null || a.DelFlag != "1"))
                .ToListAsync(cancellationToken))
            .Select(his => his.NodeCode ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);

        var result = new List<WorkflowNodeVo>();
        var visited = new HashSet<string>(StringComparer.Ordinal) { query.NowNodeCode };
        var queue = new Queue<string>();
        queue.Enqueue(query.NowNodeCode);

        while (queue.Count > 0)
        {
            var code = queue.Dequeue();
            foreach (var skip in skips.Where(item => item.NextNodeCode == code
                                                    && item.SkipType == WorkflowSkipType.Pass))
            {
                var previous = nodes.FirstOrDefault(node => node.NodeCode == skip.NowNodeCode);
                if (previous is null || !visited.Add(previous.NodeCode))
                {
                    continue;
                }

                if (previous.NodeType == WorkflowNodeType.Between && hisCodes.Contains(previous.NodeCode))
                {
                    result.Add(GetNextNodeListQueryHandler.MapNode(previous));
                }
                queue.Enqueue(previous.NodeCode);
            }
        }

        if (result.Count == 0)
        {
            var previous = WorkflowPath.ResolveBackNode(nodes, skips, query.NowNodeCode, null);
            if (previous is not null)
            {
                result.Add(GetNextNodeListQueryHandler.MapNode(previous));
            }
        }

        return result;
    }
}

/// <summary>强制跳转候选节点 Handler：当前定义的中间节点（排除待办所在节点），供干预弹窗选择落点</summary>
public sealed class GetJumpTargetNodesQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetJumpTargetNodesQuery, IReadOnlyList<WorkflowNodeVo>>
{
    public async ValueTask<IReadOnlyList<WorkflowNodeVo>> Handle(GetJumpTargetNodesQuery query,
        CancellationToken cancellationToken)
    {
        var task = await fsql.Select<FlowTask>()
                       .Where(a => a.Id == query.TaskId && (a.DelFlag == null || a.DelFlag != "1"))
                       .FirstAsync(cancellationToken)
                   ?? throw new DomainException("任务不存在！");

        var nodes = await fsql.Select<FlowNode>()
            .Where(a => a.DefinitionId == task.DefinitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);

        return nodes
            .Where(node => node.NodeType == WorkflowNodeType.Between
                           && !string.Equals(node.NodeCode, task.NodeCode, StringComparison.Ordinal))
            .Select(GetNextNodeListQueryHandler.MapNode)
            .ToList();
    }
}
