using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Serialization;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 流程轨迹 Handler（源 flowHisTaskList(instanceId, businessId)）：
/// 先运行中待办任务（附办理人），再历史任务（按办结时间倒序）；返回 { list, instanceId }。
/// </summary>
public sealed class GetFlowHisTaskTimelineQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetFlowHisTaskTimelineQuery, FlowHisTaskTimelineVo>
{
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    public async ValueTask<FlowHisTaskTimelineVo> Handle(GetFlowHisTaskTimelineQuery query, CancellationToken cancellationToken)
    {
        if (query.InstanceId is null && string.IsNullOrWhiteSpace(query.BusinessId))
        {
            throw new DomainException("流程实例 ID 和业务 ID 不能同时为空");
        }

        var select = await WorkflowParticipantGuard.ScopeAsync(fsql, currentUser, dataScope,
            "workflow:instance:list", cancellationToken);
        var instance = query.InstanceId is { } instanceId
            ? await select.Where(a => a.Id == instanceId).FirstAsync(cancellationToken)
            : await select.Where(a => a.BusinessId == query.BusinessId!).FirstAsync(cancellationToken);

        if (instance is null
            || (!string.IsNullOrWhiteSpace(query.BusinessId) && instance.BusinessId != query.BusinessId))
        {
            throw new DomainException(WorkflowMessages.InstanceNotFound);
        }
        await WorkflowParticipantGuard.EnsureAsync(fsql, currentUser, instance, WorkflowMessages.InstanceNotFound,
            cancellationToken);

        var timeline = new List<FlowHisTaskVo>();

        // 运行中任务：状态列保留任务自身 flow_status（pending/back），不覆盖成实例状态
        var runningTasks = await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instance.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);
        if (runningTasks.Count > 0)
        {
            var taskIds = runningTasks.Select(a => a.Id).ToArray();
            var users = await fsql.Select<FlowTaskUser>()
                .Where(a => taskIds.Contains(a.TaskId) && (a.DelFlag == null || a.DelFlag != "1"))
                .ToListAsync(cancellationToken);
            var usersByTask = users.Where(a => a.TaskId > 0)
                .GroupBy(a => a.TaskId)
                .ToDictionary(group => group.Key, group => string.Join(",",
                    group.Select(user => user.UserId.ToString(CultureInfo.InvariantCulture))));

            foreach (var task in runningTasks)
            {
                var (formCustom, formPath) = FormBindingView.Of(task.FormBinding);
                timeline.Add(new FlowHisTaskVo
                {
                    Id = task.Id,
                    CreateTime = task.CreateTime,
                    DefinitionId = task.DefinitionId,
                    InstanceId = task.InstanceId,
                    NodeCode = task.NodeCode,
                    NodeName = task.NodeName,
                    NodeType = task.NodeType,
                    FlowTaskStatus = task.FlowStatus,
                    FormCustom = formCustom,
                    FormPath = formPath,
                    Approver = usersByTask.GetValueOrDefault(task.Id)
                });
            }
        }

        // 历史任务：只取中间节点，按办结时间倒序
        var hisTasks = await fsql.Select<FlowHisTask>()
            .Where(a => a.InstanceId == instance.Id
                        && a.NodeType == WorkflowNodeType.Between
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderByDescending(a => a.UpdateTime)
            .ToListAsync(cancellationToken);
        var fieldChanges = await BuildFieldChangesAsync(instance.Id, hisTasks, cancellationToken);
        foreach (var his in hisTasks)
        {
            var (formCustom, formPath) = FormBindingView.Of(his.FormBinding);
            timeline.Add(new FlowHisTaskVo
            {
                Id = his.Id,
                CreateTime = his.CreateTime,
                UpdateTime = his.UpdateTime,
                DefinitionId = his.DefinitionId,
                InstanceId = his.InstanceId,
                TaskId = his.TaskId,
                NodeCode = his.NodeCode,
                NodeName = his.NodeName,
                NodeType = his.NodeType,
                TargetNodeCode = his.TargetNodeCode,
                TargetNodeName = his.TargetNodeName,
                Approver = his.Approver,
                CooperateType = his.CooperateType,
                Collaborator = his.Collaborator,
                SkipType = his.SkipType,
                FlowTaskStatus = his.FlowStatus,
                Message = his.Message,
                Ext = his.Ext,
                FormCustom = formCustom,
                FormPath = formPath,
                RunDuration = WorkflowDuration.Format(his.CreateTime, his.UpdateTime),
                FieldChanges = fieldChanges.GetValueOrDefault(his.Id) ?? []
            });
        }

        return new FlowHisTaskTimelineVo { List = timeline, InstanceId = instance.Id };
    }

    /// <summary>
    /// 字段变更：按办理时间升序遍历变量快照，逐步 diff 其中的 formData。
    /// 首条带快照的留痕作为基线不出变更；无快照的留痕（自动通过等）跳过且不打断基线。
    /// </summary>
    private async Task<Dictionary<long, IReadOnlyList<FlowHisTaskFieldChangeVo>>> BuildFieldChangesAsync(
        long instanceId, IReadOnlyList<FlowHisTask> hisTasks, CancellationToken ct)
    {
        var result = new Dictionary<long, IReadOnlyList<FlowHisTaskFieldChangeVo>>();
        var snapshots = hisTasks
            .OrderBy(a => a.UpdateTime)
            .ThenBy(a => a.Id)
            .Select(his => (his.Id, Data: FlattenFormData(his.Variable)))
            .Where(item => item.Data is not null)
            .ToList();
        if (snapshots.Count == 0)
        {
            return result;
        }

        var fields = await LoadFormFieldsAsync(instanceId, ct);
        result[snapshots[0].Id] = [];
        for (var index = 1; index < snapshots.Count; index++)
        {
            result[snapshots[index].Id] = DiffFormData(snapshots[index - 1].Data!, snapshots[index].Data!, fields);
        }
        return result;
    }

    /// <summary>单据对应的表单字段元数据（路径 → 标题）；无单据或无表单时为空，标签回退字段路径</summary>
    private async Task<IReadOnlyList<WorkflowFieldDescriptor>> LoadFormFieldsAsync(long instanceId, CancellationToken ct)
    {
        var formData = await fsql.Select<FlowFormData>()
            .Where(a => a.InstanceId == instanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderByDescending(a => a.Id)
            .FirstAsync(ct);
        if (formData is null)
        {
            return [];
        }

        // 字段元数据只取单据固化的版本行；缺失或不属于该表单时安全回退为路径标签，
        // 绝不使用表头当前版本，避免历史变更记录被贴上错误的新字段标题。
        var version = await fsql.Select<FlowFormVersionRecord>()
            .Where(a => a.Id == formData.FormVersionId && a.FormId == formData.FormId)
            .FirstAsync(ct);
        return WorkflowFormRuleValidator.ExtractFields(version?.FormContent);
    }

    /// <summary>取变量快照中的 formData 并拍平为路径 → 值（子表单用 parent.child）；无快照或无非对象 formData 返回 null</summary>
    private static Dictionary<string, JsonNode?>? FlattenFormData(string? variableJson)
    {
        if (string.IsNullOrWhiteSpace(variableJson))
        {
            return null;
        }

        var root = WorkflowVariables.Parse(variableJson);
        if (root[WorkflowVariables.FormData] is not JsonObject formData)
        {
            return null;
        }

        var result = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        FlattenObject(formData, null, result);
        return result;
    }

    private static void FlattenObject(JsonObject node, string? parent, Dictionary<string, JsonNode?> result)
    {
        foreach (var (key, child) in node)
        {
            var path = parent is null ? key : $"{parent}.{key}";
            if (child is JsonObject nested)
            {
                FlattenObject(nested, path, result);
                continue;
            }
            result[path] = child;
        }
    }

    /// <summary>对比两份 formData 快照：字段按表单顺序，表单外的键按路径排序追加；值相同不产生变更</summary>
    private static List<FlowHisTaskFieldChangeVo> DiffFormData(
        IReadOnlyDictionary<string, JsonNode?> previous,
        IReadOnlyDictionary<string, JsonNode?> current,
        IReadOnlyList<WorkflowFieldDescriptor> fields)
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var field in fields)
        {
            var path = field.Path ?? field.Field;
            if (string.IsNullOrWhiteSpace(path) || !labels.TryAdd(path, field.Title ?? field.Field ?? path))
            {
                continue;
            }
            order.Add(path);
        }

        foreach (var path in previous.Keys.Concat(current.Keys)
                     .Distinct(StringComparer.Ordinal).OrderBy(key => key, StringComparer.Ordinal))
        {
            if (labels.ContainsKey(path))
            {
                continue;
            }
            labels[path] = path;
            order.Add(path);
        }

        var changes = new List<FlowHisTaskFieldChangeVo>();
        foreach (var path in order)
        {
            var hasOld = previous.TryGetValue(path, out var oldValue);
            var hasNew = current.TryGetValue(path, out var newValue);
            if (hasOld && hasNew && JsonNode.DeepEquals(oldValue, newValue))
            {
                continue;
            }
            if (!hasOld && !hasNew)
            {
                continue;
            }
            changes.Add(new FlowHisTaskFieldChangeVo
            {
                Field = path,
                Label = labels[path],
                OldValue = hasOld ? FormatNode(oldValue) : null,
                NewValue = hasNew ? FormatNode(newValue) : null
            });
        }
        return changes;
    }

    private static string? FormatNode(JsonNode? node)
        => node is null ? null : WorkflowFormDataCells.Format(JsonSerializer.Deserialize<JsonElement>(node.ToJsonString(), JsonOptions));
}
