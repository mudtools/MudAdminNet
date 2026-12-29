using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>实例版本迁移选项 Handler：当前待办节点 + 同流程编码已发布版本的可映射节点</summary>
public sealed class GetFlowMigrateInfoQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetFlowMigrateInfoQuery, FlowMigrateInfoVo>
{
    public async ValueTask<FlowMigrateInfoVo> Handle(GetFlowMigrateInfoQuery query,
        CancellationToken cancellationToken)
    {
        var instance = await WorkflowParticipantGuard.LoadVisibleAsync(fsql, currentUser, dataScope,
            query.InstanceId, "workflow:instance:list", WorkflowMessages.InstanceNotFound, cancellationToken);
        var current = await fsql.Select<FlowDefinition>()
                          .Where(a => a.Id == instance.DefinitionId && (a.DelFlag == null || a.DelFlag != "1"))
                          .FirstAsync(cancellationToken)
                      ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);

        var tasks = await fsql.Select<FlowTask>()
            .Where(a => a.InstanceId == instance.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);

        var versions = await fsql.Select<FlowDefinition>()
            .Where(a => a.FlowCode == current.FlowCode && a.Id != current.Id
                        && a.IsPublish == WorkflowPublishStatus.Published
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderByDescending(a => a.Id)
            .ToListAsync(cancellationToken);

        var versionIds = versions.Select(version => version.Id).ToArray();
        var versionNodes = versionIds.Length == 0
            ? []
            : await fsql.Select<FlowNode>()
                .Where(a => versionIds.Contains(a.DefinitionId) && (a.DelFlag == null || a.DelFlag != "1"))
                .OrderBy(a => a.Id)
                .ToListAsync(cancellationToken);

        return new FlowMigrateInfoVo
        {
            InstanceId = instance.Id,
            DefinitionId = instance.DefinitionId,
            FlowCode = current.FlowCode,
            DefinitionVersion = instance.DefinitionVersion ?? current.Version,
            Nodes = tasks
                .GroupBy(task => task.NodeCode, StringComparer.Ordinal)
                .Select(group => new FlowMigrateNodeVo
                {
                    NodeCode = group.Key,
                    NodeName = group.First().NodeName
                })
                .ToList(),
            Versions = versions.Select(version => new FlowMigrateVersionVo
            {
                DefinitionId = version.Id,
                Version = version.Version,
                FlowName = version.FlowName,
                Nodes = versionNodes
                    .Where(node => node.DefinitionId == version.Id && IsTaskNode(node))
                    .Select(node => new FlowMigrateNodeVo
                    {
                        NodeCode = node.NodeCode,
                        NodeName = node.NodeName
                    })
                    .ToList()
            }).ToList()
        };
    }

    private static bool IsTaskNode(FlowNode node)
    {
        var kind = WorkflowNodeKindConfig.Parse(node);
        return node.NodeType == WorkflowNodeType.Between && (kind.IsApproval || kind.IsRecipient);
    }
}
