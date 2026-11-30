using Microsoft.Extensions.Options;

using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

public sealed class GetFlowStartScopeQueryHandler(
    IFlowStartScopeRepository scopes,
    IFlowDefinitionRepository definitions,
    IFlowCategoryRepository categories,
    IOptions<WorkflowStartScopeOptions> options)
    : IQueryHandler<GetFlowStartScopeQuery, FlowStartScopeConfigVo>
{
    public async ValueTask<FlowStartScopeConfigVo> Handle(GetFlowStartScopeQuery query,
        CancellationToken cancellationToken)
    {
        if (query.DefinitionId is { } definitionId)
        {
            if (await definitions.GetAsync(definitionId, cancellationToken) is null)
            {
                throw new DomainException("流程定义不存在或已删除");
            }
            var effective = await scopes.GetEffectiveForDefinitionsAsync([definitionId], cancellationToken);
            return FlowStartScopeInput.Map(FlowStartScopeTarget.Definition, definitionId, effective, options.Value);
        }
        if (query.CategoryId is { } categoryId)
        {
            if (await categories.GetAsync(categoryId, cancellationToken) is null)
            {
                throw new DomainException("流程分类不存在或已删除");
            }
            var direct = await scopes.GetDirectAsync(FlowStartScopeTarget.Category, categoryId, cancellationToken);
            var rows = direct.Select(item => new FlowStartScopeRow(0, item.TargetId, null,
                item.SubjectType, item.SubjectId)).ToArray();
            return FlowStartScopeInput.Map(FlowStartScopeTarget.Category, categoryId, rows, options.Value,
                inheritedAsDirect: true);
        }
        throw new DomainException("必须指定流程定义或流程分类");
    }
}
