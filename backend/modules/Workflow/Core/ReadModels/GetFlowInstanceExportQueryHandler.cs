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

/// <summary>
/// 流程实例导出 Handler（源 export：与分页同筛选口径，不分页）：
/// 复用 <see cref="FlowInstanceProjection"/> 构建查询，导出列见 <see cref="FlowInstanceExportVo"/>；
/// 表单名按定义级绑定回填，申请人昵称经系统目录批量取数（导出不经 JSON 翻译管线）。
/// </summary>
public sealed class GetFlowInstanceExportQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope, ISystemDirectory directory)
    : IQueryHandler<GetFlowInstanceExportQuery, IReadOnlyList<FlowInstanceExportVo>>
{
    public async ValueTask<IReadOnlyList<FlowInstanceExportVo>> Handle(GetFlowInstanceExportQuery query,
        CancellationToken cancellationToken)
    {
        var select = await FlowInstanceProjection.BuildAsync(fsql, query.Filter, query.Scope,
            currentUser, dataScope, cancellationToken);
        var rows = await select
            .OrderByDescending((fi, fd) => fi.CreateTime)
            .ToListAsync((fi, fd) => new
            {
                fi.CreateTime,
                fi.NodeName,
                fi.FlowStatus,
                fi.CreateBy,
                fd.FlowName,
                fd.FlowCode,
                fd.Version,
                fi.FormBinding,
                fi.BusinessTitle
            }, cancellationToken);
        if (rows.Count == 0)
        {
            return [];
        }

        var formNames = await FlowInstanceProjection.LoadOnlineFormNameMapAsync(fsql,
            rows.Select(row => row.FormBinding), cancellationToken);
        var userIds = rows
            .Where(row => row.CreateBy.HasValue)
            .Select(row => row.CreateBy!.Value)
            .Distinct()
            .ToArray();
        var userNames = userIds.Length == 0
            ? new Dictionary<long, string>()
            : await directory.GetUserNamesAsync(userIds, cancellationToken);

        return rows.Select(row =>
        {
            var binding = WorkflowFormBinding.FromStorage(row.FormBinding);
            return new FlowInstanceExportVo
            {
                FlowName = row.FlowName,
                NodeName = row.NodeName,
                FlowCode = row.FlowCode,
                FormName = binding.IsOnline ? formNames.GetValueOrDefault(binding.FormId!.Value) : null,
                CreateByName = row.CreateBy is { } createBy ? userNames.GetValueOrDefault(createBy) : null,
                Version = row.Version,
                FlowStatus = row.FlowStatus,
                BusinessTitle = row.BusinessTitle,
                CreateTime = row.CreateTime
            };
        }).ToList();
    }
}
