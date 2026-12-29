using FreeSql;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 单据分页 Handler：表单维度 + 筛选条件 + 数据权限叠加；
/// 状态筛选经实例 EXISTS 子查询完成，展示状态与节点名按页内实例批量回填。
/// </summary>
public sealed class GetFlowFormDataPageQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope,
    IFlowFormRepository forms,
    ISystemDirectory directory)
    : IQueryHandler<GetFlowFormDataPageQuery, PageResult<FlowFormDataVo>>
{
    public async ValueTask<PageResult<FlowFormDataVo>> Handle(GetFlowFormDataPageQuery query,
        CancellationToken cancellationToken)
    {
        var select = FlowFormDataFilters.Apply(fsql,
            fsql.Select<FlowFormData>().Where(a => a.FormId == query.FormId), query.Query);

        select = await WorkflowParticipantGuard.ScopeFormDataAsync(fsql, select, currentUser, dataScope,
            "workflow:form:data:list", cancellationToken);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        var orders = OrderByMapper.Map<FlowFormData>(pageRequest);
        if (orders.Count == 0)
        {
            select = select.OrderByDescending(a => a.CreateTime).OrderByDescending(a => a.Id);
        }
        else
        {
            foreach (var order in orders)
            {
                select = select.OrderByPropertyName(order.Column, order.Ascending);
            }
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize).ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return PageResult.Build(new List<FlowFormDataVo>(), total);
        }

        var instanceIds = rows.Select(row => row.InstanceId).Distinct().ToList();
        var instances = await fsql.Select<FlowInstance>()
            .Where(a => instanceIds.Contains(a.Id))
            .ToListAsync(a => new { a.Id, a.FlowStatus, a.NodeName }, cancellationToken);
        var instanceMap = instances.ToDictionary(item => item.Id);

        var creatorIds = rows.Where(row => row.CreateBy is not null)
            .Select(row => row.CreateBy!.Value).Distinct().ToArray();
        var names = creatorIds.Length == 0
            ? new Dictionary<long, string>()
            : new Dictionary<long, string>(await directory.GetUserNamesAsync(creatorIds, cancellationToken));

        // 表单编码取表头；版本号按各行固化的 form_version_id 批量回填（历史单据按发起时版本展示）
        var form = await forms.GetAsync(query.FormId, cancellationToken);
        var versionMap = await forms.GetVersionMapAsync(
            rows.Select(row => row.FormVersionId).Distinct().ToList(), cancellationToken);

        var list = rows.Select(row =>
        {
            instanceMap.TryGetValue(row.InstanceId, out var instance);
            return new FlowFormDataVo
            {
                Id = row.Id,
                FormId = row.FormId,
                FormCode = form?.FormCode,
                FormVersion = versionMap.TryGetValue(row.FormVersionId, out var version)
                    ? FlowFormVersion.Format(version.Version)
                    : null,
                DefinitionId = row.DefinitionId,
                InstanceId = row.InstanceId,
                BusinessId = row.BusinessId,
                BusinessTitle = row.BusinessTitle,
                Data = WorkflowVariables.DeserializeFormData(row.Data),
                Status = instance?.FlowStatus,
                NodeName = instance?.NodeName,
                CreateBy = row.CreateBy,
                CreateByName = row.CreateBy is { } creator ? names.GetValueOrDefault(creator) : null,
                CreateTime = row.CreateTime
            };
        }).ToList();
        return PageResult.Build(list, total);
    }
}
