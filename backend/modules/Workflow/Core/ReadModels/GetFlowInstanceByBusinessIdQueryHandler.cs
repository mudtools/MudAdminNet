using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>按业务 id 查实例详情 Handler（源 queryByBusinessId：实例 + 定义字段合并）</summary>
public sealed class GetFlowInstanceByBusinessIdQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetFlowInstanceByBusinessIdQuery, FlowInstanceVo?>
{
    public async ValueTask<FlowInstanceVo?> Handle(GetFlowInstanceByBusinessIdQuery query, CancellationToken cancellationToken)
    {
        var select = await WorkflowParticipantGuard.ScopeAsync(fsql, currentUser, dataScope,
            "workflow:instance:list", cancellationToken);
        var instance = await select.Where(fi => fi.BusinessId == query.BusinessId).FirstAsync(cancellationToken);
        if (instance is null)
        {
            return null;
        }
        await WorkflowParticipantGuard.EnsureAsync(fsql, currentUser, instance, WorkflowMessages.InstanceNotFound,
            cancellationToken);

        var vo = await fsql.Select<FlowInstance, FlowDefinition>()
            .LeftJoin((fi, fd) => fd.Id == fi.DefinitionId)
            .Where((fi, fd) => fi.Id == instance.Id)
            .FirstAsync((fi, fd) => new FlowInstanceVo
            {
                Id = fi.Id,
                CreateTime = fi.CreateTime,
                UpdateTime = fi.UpdateTime,
                DefinitionId = fi.DefinitionId,
                BusinessId = fi.BusinessId,
                NodeType = fi.NodeType,
                NodeCode = fi.NodeCode,
                NodeName = fi.NodeName,
                Variable = fi.Variable,
                FlowStatus = fi.FlowStatus,
                ActivityStatus = fi.ActivityStatus,
                Ext = fi.Ext,
                CreateBy = fi.CreateBy,
                FlowName = fd.FlowName,
                FlowCode = fd.FlowCode,
                Version = fd.Version,
                FormBindingSnapshot = fi.FormBinding,
                Category = fd.Category,
                BusinessCode = fi.BusinessCode,
                BusinessTitle = fi.BusinessTitle
            }, cancellationToken);
        return vo is null ? null : WithBinding(vo);

        static FlowInstanceVo WithBinding(FlowInstanceVo value)
        {
            (value.FormCustom, value.FormPath) = FormBindingView.Of(value.FormBindingSnapshot);
            return value;
        }
    }
}
