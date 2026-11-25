using System.Globalization;

using Microsoft.Extensions.Configuration;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 设计器读侧（对应源 warm-flow-plugin-ui 的 WarmFlowService 只读部分）：
/// 配置、流程定义回显、流程图、办理人选择与回显、节点扩展属性、表单回显与任务表单加载。
/// </summary>
internal static class DesignerDefaults
{
    /// <summary>流程图三原色（源 warm-flow.chart-status-color：未办理/待办理/已办理）</summary>
    public static readonly string[] ChartStatusColor = ["107,114,128", "245,158,11", "64,158,255"];

    /// <summary>token 头名（源 warm-flow.token-name：Authorization + clientid）</summary>
    public static readonly string[] TokenNames = ["Authorization", "clientid"];

    public static string? FormatTime(DateTime? time)
        => time?.ToString(DateUtils.DateTimePattern, CultureInfo.InvariantCulture);

    /// <summary>表单表头 + 版本行 → 设计器视图（Version/FormContent 取传入版本；IsPublish 始终为表头状态，HasDraft 标识传入版本是否为草稿）</summary>
    public static FlowFormVo MapForm(FlowForm form, FlowFormVersionRecord? version) => new()
    {
        Id = form.Id,
        FormCode = form.FormCode,
        FormName = form.FormName,
        Version = version is null ? null : FlowFormVersion.Format(version.Version),
        IsPublish = form.IsPublish,
        HasDraft = version?.IsDraft() ?? false,
        FormType = form.FormType,
        CategoryId = form.CategoryId,
        FormPath = form.FormPath,
        FormContent = version?.FormContent,
        Ext = form.Ext,
        CreateTime = form.CreateTime,
        UpdateTime = form.UpdateTime ?? version?.UpdateTime
    };

    /// <summary>扁平节点 → 多根树（父节点不在集合中的作为根）</summary>
    public static List<TreeVo> BuildTree(IReadOnlyList<(string Id, string? Name, string? ParentId)> rows)
    {
        var nodes = rows.Select(row => new TreeVo { Id = row.Id, Name = row.Name, ParentId = row.ParentId }).ToList();
        var byId = nodes.ToDictionary(node => node.Id!, node => node);
        var roots = new List<TreeVo>();
        foreach (var node in nodes)
        {
            if (node.ParentId is not null && byId.TryGetValue(node.ParentId, out var parent)
                && !ReferenceEquals(parent, node))
            {
                parent.Children.Add(node);
            }
            else
            {
                roots.Add(node);
            }
        }
        return roots;
    }
}

/// <summary>设计器配置 Handler（源 WarmFlowService.config）</summary>
public sealed class GetWarmFlowConfigQueryHandler(IConfiguration configuration)
    : IQueryHandler<GetWarmFlowConfigQuery, WarmFlowConfigVo>
{
    public ValueTask<WarmFlowConfigVo> Handle(GetWarmFlowConfigQuery query, CancellationToken cancellationToken)
    {
        var configured = configuration.GetSection("WarmFlow:TokenName").Get<string[]>();
        return new ValueTask<WarmFlowConfigVo>(new WarmFlowConfigVo
        {
            Framework = "SPRING_BOOT",
            TokenNameList = configured is { Length: > 0 } ? configured : DesignerDefaults.TokenNames
        });
    }
}

/// <summary>
/// 设计器读取定义 Handler（源 queryDef）：id 为空返回草稿（MIMIC + 非自定义表单），
/// 存在时返回定义 + 节点 + skipList，并附流程分类树供分类选择。
/// </summary>
public sealed class GetWarmFlowDesignQueryHandler(
    IFreeSql fsql,
    IFlowFormRepository forms,
    IFlowFormCategoryRepository formCategories)
    : IQueryHandler<GetWarmFlowDesignQuery, DefJson>
{
    public async ValueTask<DefJson> Handle(GetWarmFlowDesignQuery query, CancellationToken cancellationToken)
    {
        DefJson defJson;
        if (query.Id is not { } id)
        {
            defJson = new DefJson
            {
                ModelValue = WorkflowConstants.DesignerModelMimic,
                FormCustom = "N",
                IsPublish = null
            };
        }
        else
        {
            var definition = await fsql.Select<FlowDefinition>()
                                 .Where(a => a.Id == id && (a.DelFlag == null || a.DelFlag != "1"))
                                 .FirstAsync(cancellationToken)
                             ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);

            var nodes = await fsql.Select<FlowNode>()
                .Where(a => a.DefinitionId == id && (a.DelFlag == null || a.DelFlag != "1"))
                .OrderBy(a => a.Id)
                .ToListAsync(cancellationToken);
            var skips = await fsql.Select<FlowSkip>()
                .Where(a => a.DefinitionId == id && (a.DelFlag == null || a.DelFlag != "1"))
                .OrderBy(a => a.Id)
                .ToListAsync(cancellationToken);

            defJson = FlowDefinitionJson.FromEntities(definition, nodes, skips);
            defJson.IsPublish = null;
        }

        var categories = await fsql.Select<FlowCategory>()
            .OrderBy(a => a.ParentId)
            .OrderBy(a => a.OrderNum)
            .ToListAsync(a => new { a.CategoryId, a.CategoryName, a.ParentId }, cancellationToken);
        defJson.CategoryList = DesignerDefaults.BuildTree(categories
            .Select(item => (item.CategoryId.ToString(), (string?)item.CategoryName, item.ParentId.ToString(CultureInfo.InvariantCulture)))
            .ToList());
        // 已发布内置表单供设计器"在线表单"下拉；按表单分类分组（未分类表单挂根）
        var publishedForms = await forms.GetPublishedAsync(cancellationToken);
        var formCategoryRows = await formCategories.GetAllAsync(cancellationToken);
        var categoryIds = formCategoryRows.Select(category => category.CategoryId.ToString(CultureInfo.InvariantCulture))
            .ToHashSet(StringComparer.Ordinal);
        var formNodes = publishedForms.Select(form =>
        {
            var categoryId = form.CategoryId?.ToString(CultureInfo.InvariantCulture);
            return new TreeVo
            {
                Id = form.Id.ToString(CultureInfo.InvariantCulture),
                Name = form.FormName ?? form.FormCode,
                ParentId = categoryId is not null && categoryIds.Contains(categoryId) ? categoryId : "0"
            };
        }).ToList();
        defJson.FormPathList = DesignerDefaults.BuildTree(
            formCategoryRows
                .Select(category => (
                    category.CategoryId.ToString(CultureInfo.InvariantCulture),
                    (string?)category.CategoryName,
                    category.ParentId.ToString(CultureInfo.InvariantCulture)))
                .Concat(formNodes.Select(node => (node.Id!, node.Name, node.ParentId ?? "0")))
                .ToList());

        return defJson;
    }
}

/// <summary>
/// 流程图 Handler（源 queryFlowChart）：按实例固定的定义版本读取定义/节点/跳转渲染 + 三原色 + 顶部文字开关。
/// 节点着色/悬浮提示（ChartExtService）随后续办理引擎切片补齐。
/// </summary>
public sealed class GetWarmFlowChartQueryHandler(
    IFreeSql fsql, IConfiguration configuration, ISystemDirectory directory,
    ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetWarmFlowChartQuery, DefJson>
{
    public async ValueTask<DefJson> Handle(GetWarmFlowChartQuery query, CancellationToken cancellationToken)
    {
        var instance = await WorkflowParticipantGuard.LoadVisibleAsync(fsql, currentUser, dataScope,
            query.InstanceId, "workflow:instance:list", WorkflowMessages.InstanceNotFound, cancellationToken);

        // 实例固定 definition_id（一版本一行），直接读取定义三表；定义已删时退回空图
        var defJson = await LoadSnapshotAsync(instance.DefinitionId, cancellationToken);

        defJson.Instance = new
        {
            id = instance.Id,
            definitionId = instance.DefinitionId,
            businessId = instance.BusinessId,
            nodeType = instance.NodeType,
            nodeCode = instance.NodeCode,
            nodeName = instance.NodeName,
            variable = instance.Variable,
            flowStatus = instance.FlowStatus,
            activityStatus = instance.ActivityStatus,
            ext = instance.Ext,
            createBy = instance.CreateBy,
            createTime = DesignerDefaults.FormatTime(instance.CreateTime)
        };

        // 节点着色 + 悬浮提示（源 ChartService.skipMetadata + FlwChartExtServiceImpl）
        await DecorateAsync(instance, defJson, cancellationToken);

        defJson.ChartStatusColor = configuration.GetSection("WarmFlow:ChartStatusColor").Get<string[]>() is { Length: > 0 } colors
            ? [.. colors]
            : [.. WorkflowChartStatus.Colors];
        defJson.TopTextShow = configuration.GetValue("WarmFlow:TopTextShow", true);
        defJson.TopText = $"流程名称: {defJson.FlowName}";
        return defJson;
    }

    /// <summary>按定义 id 组装设计器 JSON（定义缺失时返回空图，流程实例仍可查看轨迹）</summary>
    private async Task<DefJson> LoadSnapshotAsync(long definitionId, CancellationToken ct)
    {
        var definition = await fsql.Select<FlowDefinition>()
            .Where(a => a.Id == definitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync(ct);
        if (definition is null)
        {
            return new DefJson();
        }
        var nodes = await fsql.Select<FlowNode>()
            .Where(a => a.DefinitionId == definitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(ct);
        var skips = await fsql.Select<FlowSkip>()
            .Where(a => a.DefinitionId == definitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(ct);
        var snapshot = FlowDefinitionJson.FromEntities(definition, nodes, skips);
        snapshot.IsPublish = null;
        return snapshot;
    }

    /// <summary>
    /// 节点状态：历史任务节点 → 已办理；当前待办节点 → 待办理；其余未办理；流程结束后结束节点置已办理。
    /// 悬浮提示：每个节点附任务名称；历史按审批人聚合（状态/耗时/时间/意见）；待办附待办人。
    /// </summary>
    private async Task DecorateAsync(FlowInstance instance, DefJson defJson, CancellationToken ct)
    {
        var hisTasks = await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instance.Id
                        && a.NodeType == WorkflowNodeType.Between
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderByDescending(a => a.UpdateTime)
            .ToListAsync(ct);
        var tasks = await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instance.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(ct);
        var taskIds = tasks.Select(task => task.Id).ToArray();
        var pendingUsers = taskIds.Length == 0
            ? []
            : await fsql.Select<FlowTaskUser>()
                .Where(a => taskIds.Contains(a.TaskId)
                            && (a.Type == WorkflowUserType.Approver
                                || a.Type == WorkflowUserType.Transfer
                                || a.Type == WorkflowUserType.Delegate)
                            && (a.DelFlag == null || a.DelFlag != "1"))
                .ToListAsync(ct);

        var userIds = hisTasks.Select(his => long.TryParse(his.Approver, out var id) ? id : 0L)
            .Concat(pendingUsers.Select(user => user.UserId))
            .Where(id => id > 0)
            .Distinct()
            .ToArray();
        var names = userIds.Length == 0
            ? new Dictionary<long, string>()
            : new Dictionary<long, string>(await directory.GetUserNamesAsync(userIds, ct));

        string NameOf(string? id)
            => long.TryParse(id, out var value) && names.TryGetValue(value, out var name) ? name : id ?? string.Empty;

        var hisByNode = hisTasks.GroupBy(his => his.NodeCode ?? string.Empty)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
        var pendingByNode = pendingUsers
            .Join(tasks, user => user.TaskId, task => task.Id, (user, task) => new { user, task })
            .GroupBy(pair => pair.task.NodeCode)
            .ToDictionary(group => group.Key, group => group.Select(pair => pair.user).ToList(),
                StringComparer.Ordinal);

        foreach (var node in defJson.NodeList)
        {
            var nodeCode = node.NodeCode ?? string.Empty;
            node.Status = WorkflowChartStatus.NotDone;
            node.PromptContent = new PromptContentVo();
            node.PromptContent.Info.Add(new PromptInfoItemVo
            {
                Prefix = "任务名称: ",
                Content = node.NodeName ?? nodeCode
            });

            if (hisByNode.TryGetValue(nodeCode, out var nodeHis))
            {
                node.Status = WorkflowChartStatus.Done;
                foreach (var his in nodeHis
                             .GroupBy(item => item.Approver ?? string.Empty)
                             .Select(group => group.OrderByDescending(item => item.UpdateTime).First()))
                {
                    node.PromptContent.Info.Add(new PromptInfoItemVo
                    {
                        Prefix = "👥 ",
                        Content = NameOf(his.Approver)
                    });
                    node.PromptContent.Info.Add(new PromptInfoItemVo
                    {
                        Prefix = "审批状态: ",
                        Content = his.FlowStatus == WorkflowTaskStatus.Pass ? "审批通过"
                            : his.FlowStatus == WorkflowTaskStatus.Back ? "已退回"
                            : his.FlowStatus ?? string.Empty
                    });
                    node.PromptContent.Info.Add(new PromptInfoItemVo
                    {
                        Prefix = "审批耗时: ",
                        Content = WorkflowDuration.Format(his.CreateTime, his.UpdateTime) ?? "-"
                    });
                    node.PromptContent.Info.Add(new PromptInfoItemVo
                    {
                        Prefix = "办理时间: ",
                        Content = DesignerDefaults.FormatTime(his.UpdateTime) ?? "-"
                    });
                    if (!string.IsNullOrWhiteSpace(his.Message))
                    {
                        node.PromptContent.Info.Add(new PromptInfoItemVo
                        {
                            Prefix = "审批意见: ",
                            Content = his.Message
                        });
                    }
                }
            }

            if (pendingByNode.TryGetValue(nodeCode, out var pending))
            {
                node.Status = WorkflowChartStatus.Todo;
                foreach (var user in pending)
                {
                    node.PromptContent.Info.Add(new PromptInfoItemVo
                    {
                        Prefix = "👥 ",
                        Content = NameOf(user.UserId.ToString(CultureInfo.InvariantCulture))
                    });
                    node.PromptContent.Info.Add(new PromptInfoItemVo
                    {
                        Prefix = "审批状态: ",
                        Content = "待审批"
                    });
                }
            }
        }

        if (instance.FlowStatus == WorkflowStatus.Finish)
        {
            foreach (var node in defJson.NodeList.Where(node => node.NodeType == WorkflowNodeType.End))
            {
                node.Status = WorkflowChartStatus.Done;
            }
        }
    }
}

/// <summary>办理人页签 Handler（源 handler-type）</summary>
public sealed class GetHandlerTypeQueryHandler : IQueryHandler<GetHandlerTypeQuery, IReadOnlyList<string>>
{
    public ValueTask<IReadOnlyList<string>> Handle(GetHandlerTypeQuery query, CancellationToken cancellationToken)
        => new(WorkflowAssigneeStorage.HandlerTypes);
}

/// <summary>
/// 办理人列表 Handler（源 FlwTaskAssigneeServiceImpl.getHandlerSelect）：
/// 用户/角色/部门/岗位走系统目录只读端口，SpEL 走模块内表达式表；用户/部门/岗位附部门树。
/// </summary>
public sealed class GetHandlerResultQueryHandler(IFreeSql fsql, ISystemDirectory directory)
    : IQueryHandler<GetHandlerResultQuery, HandlerSelectVo>
{
    public async ValueTask<HandlerSelectVo> Handle(GetHandlerResultQuery query, CancellationToken cancellationToken)
    {
        var condition = query.Query;
        var handlerType = string.IsNullOrWhiteSpace(condition.HandlerType) ? "用户" : condition.HandlerType!;
        var pageNum = condition.PageNum is > 0 ? condition.PageNum.Value : 1;
        var pageSize = condition.PageSize is > 0 ? condition.PageSize.Value : 10;
        var groupId = long.TryParse(condition.GroupId, out var parsedGroupId) ? parsedGroupId : (long?)null;

        List<HandlerAuthVo> rows;
        long total;
        var needsDeptTree = false;

        switch (handlerType)
        {
            case "用户":
                {
                    needsDeptTree = true;
                    var page = await directory.ListUsersAsync(condition.HandlerCode, condition.HandlerName, groupId,
                        pageNum, pageSize, cancellationToken);
                    total = page.Total;
                    rows = page.Items.Select(item => new HandlerAuthVo
                    {
                        StorageId = WorkflowAssigneeStorage.Build(WorkflowAssigneeType.User, item.Id),
                        HandlerCode = item.Code,
                        HandlerName = item.Name,
                        CreateTime = DesignerDefaults.FormatTime(item.CreateTime),
                        GroupId = item.GroupId
                    }).ToList();
                    break;
                }
            case "角色":
                {
                    var page = await directory.ListRolesAsync(condition.HandlerCode, condition.HandlerName,
                        pageNum, pageSize, cancellationToken);
                    total = page.Total;
                    rows = page.Items.Select(item => new HandlerAuthVo
                    {
                        StorageId = WorkflowAssigneeStorage.Build(WorkflowAssigneeType.Role, item.Id),
                        HandlerCode = item.Code,
                        HandlerName = item.Name,
                        CreateTime = DesignerDefaults.FormatTime(item.CreateTime)
                    }).ToList();
                    break;
                }
            case "部门":
                {
                    needsDeptTree = true;
                    var depts = await directory.GetDeptsAsync(cancellationToken);
                    var filtered = depts
                        .Where(item => groupId is null || item.ParentId == groupId)
                        .Where(item => string.IsNullOrWhiteSpace(condition.HandlerCode) || item.Id.ToString(CultureInfo.CurrentCulture) == condition.HandlerCode)
                        .Where(item => string.IsNullOrWhiteSpace(condition.HandlerName)
                                       || (item.Name ?? string.Empty).Contains(condition.HandlerName!))
                        .ToList();
                    total = filtered.Count;
                    rows = filtered.Skip((pageNum - 1) * pageSize).Take(pageSize).Select(item => new HandlerAuthVo
                    {
                        StorageId = WorkflowAssigneeStorage.Build(WorkflowAssigneeType.Dept, item.Id),
                        HandlerCode = item.Id.ToString(CultureInfo.CurrentCulture),
                        HandlerName = item.Name,
                        GroupId = item.ParentId
                    }).ToList();
                    break;
                }
            case "岗位":
                {
                    needsDeptTree = true;
                    var page = await directory.ListPostsAsync(condition.HandlerCode, condition.HandlerName,
                        pageNum, pageSize, cancellationToken);
                    total = page.Total;
                    rows = page.Items.Select(item => new HandlerAuthVo
                    {
                        StorageId = WorkflowAssigneeStorage.Build(WorkflowAssigneeType.Post, item.Id),
                        HandlerCode = item.Code,
                        HandlerName = item.Name,
                        CreateTime = DesignerDefaults.FormatTime(item.CreateTime),
                        GroupId = item.GroupId
                    }).ToList();
                    break;
                }
            case "SpEL表达式":
                {
                    var select = fsql.Select<FlowSpel>()
                        .Where(a => a.Status == FlowSpel.StatusNormal)
                        .WhereIf(!string.IsNullOrWhiteSpace(condition.HandlerCode),
                            a => a.ViewSpel.Contains(condition.HandlerCode!))
                        .WhereIf(!string.IsNullOrWhiteSpace(condition.HandlerName),
                            a => a.Remark!.Contains(condition.HandlerName!));
                    total = await select.CountAsync(cancellationToken);
                    var spels = await select.OrderBy(a => a.Id)
                        .Skip((pageNum - 1) * pageSize)
                        .Take(pageSize)
                        .ToListAsync(cancellationToken);
                    rows = spels.Select(item => new HandlerAuthVo
                    {
                        StorageId = item.ViewSpel,
                        HandlerCode = item.ViewSpel,
                        HandlerName = string.IsNullOrWhiteSpace(item.Remark) ? "无" : item.Remark,
                        CreateTime = DesignerDefaults.FormatTime(item.CreateTime)
                    }).ToList();
                    break;
                }
            default:
                throw new ServiceException("未知的办理人类型: " + handlerType);
        }

        // 分组名称：用户/岗位/部门取所属部门名称，角色固定"默认分组"
        var groupIds = rows.Where(item => item.GroupId.HasValue).Select(item => item.GroupId!.Value).Distinct().ToArray();
        var groupNames = groupIds.Length == 0
            ? new Dictionary<long, string>()
            : new Dictionary<long, string>(await directory.GetDeptNamesAsync(groupIds, cancellationToken));
        foreach (var row in rows)
        {
            row.GroupName = handlerType == "角色"
                ? WorkflowAssigneeStorage.DefaultGroupName
                : row.GroupId.HasValue && groupNames.TryGetValue(row.GroupId.Value, out var deptName)
                    ? deptName
                    : WorkflowAssigneeStorage.DefaultGroupName;
            row.GroupId = null;
        }

        IReadOnlyList<TreeVo> tree = [];
        if (needsDeptTree)
        {
            var depts = await directory.GetDeptsAsync(cancellationToken);
            tree = DesignerDefaults.BuildTree(depts
                .Select(item => (item.Id.ToString(CultureInfo.InvariantCulture), item.Name, item.ParentId.ToString(CultureInfo.InvariantCulture)))
                .ToList());
        }

        return new HandlerSelectVo
        {
            HandlerAuths = new FlowPageVo<HandlerAuthVo> { Total = total, Rows = rows },
            TreeSelections = tree
        };
    }
}

/// <summary>办理人名称回显 Handler（源 handlerFeedback：按存储前缀分组批量取名，保持入参顺序）</summary>
public sealed class GetHandlerFeedbackQueryHandler(IFreeSql fsql, ISystemDirectory directory)
    : IQueryHandler<GetHandlerFeedbackQuery, IReadOnlyList<HandlerFeedBackVo>>
{
    public async ValueTask<IReadOnlyList<HandlerFeedBackVo>> Handle(GetHandlerFeedbackQuery query,
        CancellationToken cancellationToken)
    {
        var storageIds = query.StorageIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToArray();
        if (storageIds.Length == 0)
        {
            return [];
        }

        var byType = new Dictionary<WorkflowAssigneeType, List<string>>();
        foreach (var storageId in storageIds)
        {
            var parsed = WorkflowAssigneeStorage.Parse(storageId);
            if (parsed is not { } item)
            {
                continue;
            }
            if (!byType.TryGetValue(item.Type, out var keys))
            {
                keys = [];
                byType[item.Type] = keys;
            }
            keys.Add(item.Key);
        }

        var names = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (type, keys) in byType)
        {
            var ids = keys.Select(key => long.TryParse(key, out var parsedId) ? parsedId : 0L)
                .Where(id => id > 0).Distinct().ToArray();

            IReadOnlyDictionary<long, string> loaded = type switch
            {
                WorkflowAssigneeType.User => await directory.GetUserNamesAsync(ids, cancellationToken),
                WorkflowAssigneeType.Role => await directory.GetRoleNamesAsync(ids, cancellationToken),
                WorkflowAssigneeType.Dept => await directory.GetDeptNamesAsync(ids, cancellationToken),
                WorkflowAssigneeType.Post => await directory.GetPostNamesAsync(ids, cancellationToken),
                _ => new Dictionary<long, string>()
            };

            if (type == WorkflowAssigneeType.Spel)
            {
                var spels = await fsql.Select<FlowSpel>()
                    .Where(a => keys.Contains(a.ViewSpel))
                    .ToListAsync(a => new { a.ViewSpel, a.Remark }, cancellationToken);
                foreach (var spel in spels)
                {
                    names[spel.ViewSpel] = spel.Remark;
                }
                continue;
            }

            foreach (var (id, name) in loaded)
            {
                names[WorkflowAssigneeStorage.Build(type, id)] = name;
            }
        }

        return storageIds.Select(storageId =>
            new HandlerFeedBackVo(storageId, names.GetValueOrDefault(storageId))).ToList();
    }
}

/// <summary>表达式下拉 Handler（源 handler-dict 的默认兜底项）</summary>
public sealed class GetHandlerDictQueryHandler : IQueryHandler<GetHandlerDictQuery, IReadOnlyList<DictVo>>
{
    public ValueTask<IReadOnlyList<DictVo>> Handle(GetHandlerDictQuery query, CancellationToken cancellationToken)
        => new(new List<DictVo>
        {
            new() { Label = "默认表达式", Value = "${handler}" },
            new() { Label = "spel表达式", Value = "#{@user.evalVar(#handler)}" },
            new() { Label = "其他", Value = string.Empty }
        });
}

/// <summary>
/// 节点扩展属性 Handler（源 FlwNodeExtServiceImpl.getNodeExt）：
/// 基础设置页签（自定义参数，文本域）+ 权限页签（按钮权限多选，默认勾选 copy/back/termination/file）。
/// </summary>
public sealed class GetNodeExtQueryHandler : IQueryHandler<GetNodeExtQuery, IReadOnlyList<NodeExtVo>>
{
    /// <summary>
    /// 权限页签的按钮清单（值 → 文案）。默认勾选项由 <see cref="WorkflowConstants.DefaultButtonPermissions"/> 决定，
    /// 保证「设计器默认值」与「运行期读模型兜底」同源，不再两处各写一份。
    /// </summary>
    private static readonly (string Value, string Label)[] ButtonPermissions =
    [
        ("pop", "是否弹窗选人"),
        ("trust", "是否能委托"),
        ("transfer", "是否能转办"),
        ("copy", "是否能抄送"),
        ("back", "是否显示退回"),
        ("addSign", "是否能加签"),
        ("subSign", "是否能减签"),
        ("termination", "是否能终止"),
        ("file", "是否能上传附件")
    ];

    public ValueTask<IReadOnlyList<NodeExtVo>> Handle(GetNodeExtQuery query, CancellationToken cancellationToken)
        => new(new List<NodeExtVo>
        {
            new()
            {
                Code = "wf_basic_tab",
                Name = "基础设置",
                Type = 1,
                Childs =
                [
                    new ChildNodeVo
                    {
                        Code = "VariablesEnum",
                        Label = "自定义参数",
                        Type = 2,
                        Must = false,
                        Multiple = false,
                        Desc = "节点执行时可设置自定义参数，多个参数以逗号分隔，如：key1=value1,key2=value2",
                        Dict = []
                    },
                    new ChildNodeVo
                    {
                        Code = "ApproverFallback",
                        Label = "无人可审时",
                        Type = 3,
                        Must = false,
                        Multiple = false,
                        Desc = "办理人解析为空时的兜底：候选池由用户认领、挂起等待管理员改派、指定人员直接派给所选人",
                        Dict =
                        [
                            new DictItemVo("不兜底", string.Empty, false),
                            new DictItemVo("候选池（用户认领）", "candidate", false),
                            new DictItemVo("挂起（等待改派）", "suspend", false),
                            new DictItemVo("指定人员", "__static", false)
                        ]
                    },
                    new ChildNodeVo
                    {
                        Code = WorkflowConstants.ExtAllowSelfApprove,
                        Label = "发起人自审",
                        Type = 3,
                        Must = false,
                        Multiple = false,
                        Desc = "直属上级/部门负责人/逐级审批默认剔除发起人本人；需要发起人审批自己时改为「允许」",
                        Dict =
                        [
                            new DictItemVo("不允许", string.Empty, true),
                            new DictItemVo("允许", "true", false)
                        ]
                    }
                ]
            },
            new()
            {
                Code = "wf_button_tab",
                Name = "权限",
                Type = 2,
                Childs =
                [
                    new ChildNodeVo
                    {
                        Code = WorkflowConstants.ExtButtonPermission,
                        Label = "权限按钮",
                        Type = 4,
                        Must = false,
                        Multiple = true,
                        Desc = "控制该节点的按钮权限；未配置时按默认集（抄送/退回/终止/附件）生效",
                        Dict = ButtonPermissions
                            .Select(item => new DictItemVo(item.Label, item.Value,
                                WorkflowConstants.DefaultButtonPermissions.Contains(item.Value)))
                            .ToList()
                    }
                ]
            }
        });
}

/// <summary>
/// 监听器下拉 Handler（源 ListenerListService 的等价物）：列出应用注册的 <see cref="IWorkflowListener"/>。
/// 源端该 SPI 由宿主实现（MudAdmin 未提供即返回空），本端默认同样为空，注册实现后设计器即可选到。
/// </summary>
public sealed class GetListenerListQueryHandler(WorkflowListenerDispatcher dispatcher)
    : IQueryHandler<GetListenerListQuery, IReadOnlyList<ListenerVo>>
{
    public ValueTask<IReadOnlyList<ListenerVo>> Handle(GetListenerListQuery query, CancellationToken cancellationToken)
        => new(dispatcher.Registered()
            .Select(item => new ListenerVo { Path = item.Path, Description = item.Description })
            .ToList());
}

/// <summary>
/// 待办任务表单加载 Handler（源 TaskServiceImpl.load）：
/// 节点 form_custom=Y 优先、节点未设置时回落定义级；读取前执行节点/定义的 formLoad 监听器；
/// data 取实例变量里的 formData。
/// </summary>
public sealed class GetTaskFormQueryHandler(
    IFlowEngineRepository runtime,
    IFlowDefinitionRepository definitions,
    IFlowFormRepository forms,
    IFlowFormDataRepository formDataRepository,
    WorkflowListenerDispatcher listeners,
    WorkflowTaskAccessGuard taskGuard,
    ICurrentUser currentUser)
    : IQueryHandler<GetTaskFormQuery, FlowExecuteVo>
{
    public async ValueTask<FlowExecuteVo> Handle(GetTaskFormQuery query, CancellationToken cancellationToken)
    {
        // 先校验当前办理人，再触发可能产生副作用的 formLoad 监听器。
        var (task, instance, _) = await taskGuard.EnsureAsync(query.TaskId, cancellationToken);
        var definition = await definitions.GetAsync(instance.DefinitionId, cancellationToken)
                         ?? throw new ServiceException(WorkflowMessages.DefinitionNotFound);
        var node = (await definitions.GetNodesAsync(definition.Id, cancellationToken))
                   .FirstOrDefault(item => item.NodeCode == task.NodeCode)
                   ?? throw new DomainException($"当前节点[{task.NodeCode}]不存在");

        // 任务行绑定快照即生效绑定（发起时已把定义级默认落到开始节点）。
        // 固化版本缺失时先拒绝，不能先触发监听器再返回不完整数据。
        var binding = WorkflowFormBinding.FromStorage(task.FormBinding);
        var form = binding.IsOnline && binding.FormId is { } formId
            ? await forms.GetAsync(formId, cancellationToken)
            : null;
        var version = form is null
            ? null
            : await ExecuteFlowFormCommandHandler.ResolveInstanceVersionAsync(forms, formDataRepository, form,
                task.InstanceId, cancellationToken)
              ?? throw new ServiceException("表单版本不存在");

        if (binding.IsOnline)
        {
            await listeners.NotifyAsync(WorkflowListenerTypes.FormLoad, new WorkflowListenerContext
            {
                Definition = definition,
                Instance = instance,
                Node = node,
                Task = task,
                Variables = WorkflowVariables.ToMap(instance.Variable),
                Approvers = new Dictionary<long, List<long>>(),
                Handler = currentUser.UserId?.ToString(CultureInfo.CurrentCulture)
            }, cancellationToken);
        }
        return new FlowExecuteVo
        {
            Form = form is null ? null : DesignerDefaults.MapForm(form, version),
            Data = WorkflowVariables.ReadFormData(instance.Variable),
            NodeKind = WorkflowNodeKindConfig.Parse(node?.Ext).Kind,
            FieldPermissions = WorkflowFormFieldPermissionConfig.Parse(node)
        };
    }
}

/// <summary>
/// 已办任务表单加载 Handler（源 TaskServiceImpl.hisLoad）：
/// 与 load 同一表单解析规则，data 取历史任务变量里的 formData；源端此处不执行 formLoad 监听器。
/// </summary>
public sealed class GetHisTaskFormQueryHandler(
    IFreeSql fsql,
    IFlowEngineRepository runtime,
    IFlowDefinitionRepository definitions,
    IFlowFormRepository forms,
    IFlowFormDataRepository formDataRepository,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetHisTaskFormQuery, FlowExecuteVo>
{
    public async ValueTask<FlowExecuteVo> Handle(GetHisTaskFormQuery query, CancellationToken cancellationToken)
    {
        var hisTask = await runtime.GetHisTaskAsync(query.HisTaskId, cancellationToken)
                      ?? throw new ServiceException("历史任务不存在!");
        await WorkflowParticipantGuard.LoadVisibleAsync(fsql, currentUser, dataScope, hisTask.InstanceId,
            "workflow:task:list", "历史任务不存在!", cancellationToken);
        var definition = await definitions.GetAsync(hisTask.DefinitionId, cancellationToken)
                         ?? throw new ServiceException(WorkflowMessages.DefinitionNotFound);
        var node = (await definitions.GetNodesAsync(definition.Id, cancellationToken))
                   .FirstOrDefault(item => item.NodeCode == hisTask.NodeCode)
                   ?? throw new DomainException($"当前节点[{hisTask.NodeCode}]不存在");

        // 历史任务行绑定快照即当时生效绑定（不受后续定义绑定调整影响）
        var binding = WorkflowFormBinding.FromStorage(hisTask.FormBinding);
        var form = binding.IsOnline && binding.FormId is { } formId
            ? await forms.GetAsync(formId, cancellationToken)
            : null;
        var version = form is null
            ? null
            : await ExecuteFlowFormCommandHandler.ResolveInstanceVersionAsync(forms, formDataRepository, form,
                hisTask.InstanceId, cancellationToken)
              ?? throw new ServiceException("表单版本不存在");
        return new FlowExecuteVo
        {
            Form = form is null ? null : DesignerDefaults.MapForm(form, version),
            Data = WorkflowVariables.ReadFormData(hisTask.Variable),
            NodeKind = WorkflowNodeKindConfig.Parse(node?.Ext).Kind,
            FieldPermissions = WorkflowFormFieldPermissionConfig.Parse(node)
        };
    }
}
