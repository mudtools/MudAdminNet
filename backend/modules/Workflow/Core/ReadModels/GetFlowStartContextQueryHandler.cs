using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>按流程编码读取最新已发布且激活的定义，作为业务发起页的并发校验凭据。</summary>
public sealed class GetFlowStartContextQueryHandler(IFlowDefinitionRepository definitions)
    : IQueryHandler<GetFlowStartContextQuery, FlowStartContextVo>
{
    public async ValueTask<FlowStartContextVo> Handle(GetFlowStartContextQuery query,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query.FlowCode))
        {
            throw new DomainException("流程编码不能为空");
        }

        var flowCode = query.FlowCode.Trim();
        var definition = await definitions.GetLatestStartableByFlowCodeAsync(flowCode, cancellationToken)
                         ?? throw new DomainException($"流程【{flowCode}】未发布或已挂起，无法发起");
        return new FlowStartContextVo
        {
            DefinitionId = definition.Id,
            DesignRevision = definition.DesignRevision.ToString(CultureInfo.InvariantCulture),
            FlowCode = definition.FlowCode
        };
    }
}
