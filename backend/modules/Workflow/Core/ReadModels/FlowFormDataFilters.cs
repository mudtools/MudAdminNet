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
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>单据筛选条件（分页与导出共用；状态经实例 EXISTS 子查询，避免拉回全量实例）</summary>
internal static class FlowFormDataFilters
{
    internal static ISelect<FlowFormData> Apply(IFreeSql fsql, ISelect<FlowFormData> select,
        FlowFormDataQueryBo filter)
    {
        select = select
            .WhereIf(!string.IsNullOrWhiteSpace(filter.Keyword),
                a => a.BusinessId.Contains(filter.Keyword!)
                     || (a.BusinessTitle != null && a.BusinessTitle.Contains(filter.Keyword!)))
            .WhereIf(!string.IsNullOrWhiteSpace(filter.BusinessId), a => a.BusinessId.Contains(filter.BusinessId!))
            .WhereIf(!string.IsNullOrWhiteSpace(filter.BusinessTitle),
                a => a.BusinessTitle != null && a.BusinessTitle.Contains(filter.BusinessTitle!))
            .WhereIf(filter.BeginTime is not null, a => a.CreateTime >= filter.BeginTime)
            .WhereIf(filter.EndTime is not null, a => a.CreateTime <= filter.EndTime);

        if (filter.CreateByIds is { Length: > 0 } creatorIds)
        {
            select = select.Where(a => a.CreateBy != null && creatorIds.Contains(a.CreateBy.Value));
        }

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            var status = filter.Status.Trim();
            select = select.Where(a => fsql.Select<FlowInstance>()
                .Where(instance => instance.Id == a.InstanceId
                                   && instance.FlowStatus == status
                                   && (instance.DelFlag == null || instance.DelFlag != "1"))
                .Any());
        }

        return select;
    }
}
