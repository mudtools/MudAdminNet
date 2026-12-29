using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Serialization;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>流程变量 Handler（源 instanceVariable：variableList + variable 原文）</summary>
public sealed class GetInstanceVariableQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetInstanceVariableQuery, InstanceVariableVo>
{
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

    public async ValueTask<InstanceVariableVo> Handle(GetInstanceVariableQuery query, CancellationToken cancellationToken)
    {
        var instance = await WorkflowParticipantGuard.LoadVisibleAsync(fsql, currentUser, dataScope,
            query.InstanceId, "workflow:instance:list", WorkflowMessages.InstanceNotFound, cancellationToken);

        var items = new List<InstanceVariableItemVo>();
        if (!string.IsNullOrWhiteSpace(instance.Variable))
        {
            try
            {
                var map = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(instance.Variable!, JsonOptions);
                if (map is not null)
                {
                    items.AddRange(map.Select(pair => new InstanceVariableItemVo
                    {
                        Key = pair.Key,
                        Value = pair.Value
                    }));
                }
            }
            catch (JsonException)
            {
                // 变量非 JSON（历史脏数据）：仅回传原文，不阻断详情页
            }
        }

        return new InstanceVariableVo { VariableList = items, Variable = instance.Variable };
    }
}
