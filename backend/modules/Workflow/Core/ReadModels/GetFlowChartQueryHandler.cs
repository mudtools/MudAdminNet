using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Utils;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 流程图 Handler（源 queryFlowChart）：按实例固定的定义版本读取定义/节点/跳转渲染 + 三原色 + 顶部文字开关。
/// 节点着色/悬浮提示（ChartExtService）随后续办理引擎切片补齐。
/// </summary>
public sealed class GetFlowChartQueryHandler(
    IFreeSql fsql,
    IOptions<WorkflowDesignerOptions> options,
    ISystemDirectory directory,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetFlowChartQuery, DefJson>
{
    public async ValueTask<DefJson> Handle(GetFlowChartQuery query, CancellationToken cancellationToken)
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

        var settings = options.Value;
        defJson.ChartStatusColor = [.. settings.ResolveChartStatusColor()];
        defJson.TopTextShow = settings.TopTextShow;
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
