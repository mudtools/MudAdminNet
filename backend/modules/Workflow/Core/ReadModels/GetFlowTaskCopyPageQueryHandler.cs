using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 抄送任务分页 Handler
/// flow_cc 接收行关联 flow_his_task，再带出实例/定义/业务扩展；按抄送时间倒序，回填已读状态。
/// </summary>
public sealed class GetFlowTaskCopyPageQueryHandler(IFreeSql fsql, ICurrentUser currentUser)
    : IQueryHandler<GetFlowTaskCopyPageQuery, PageResult<FlowTaskVo>>
{
    public async ValueTask<PageResult<FlowTaskVo>> Handle(GetFlowTaskCopyPageQuery query, CancellationToken cancellationToken)
    {
        var filter = query.Filter;
        if (currentUser.UserId is not { } userId)
        {
            return PageResult.Build<FlowTaskVo>();
        }

        var select = fsql.Select<FlowCc, FlowHisTask, FlowInstance, FlowDefinition>()
            .LeftJoin((a, b, c, d) => b.Id == a.HisTaskId)
            .LeftJoin((a, b, c, d) => c.Id == b.InstanceId)
            .LeftJoin((a, b, c, d) => d.Id == c.DefinitionId)
            .Where((a, b, c, d) => (a.DelFlag == null || a.DelFlag != "1")
                                       && a.UserId == userId);

        // 关键字：与「我的申请」同口径，另外补上任务节点名称（任务列表按节点办理）
        if (!string.IsNullOrWhiteSpace(filter.Keyword))
        {
            var keyword = filter.Keyword.Trim();
            select = select.Where((a, b, c, d) =>
                d.FlowName.Contains(keyword)
                || d.FlowCode.Contains(keyword)
                || b.NodeName!.Contains(keyword)
                || c.BusinessId.Contains(keyword)
                || (c.BusinessCode != null && c.BusinessCode.Contains(keyword))
                || (c.BusinessTitle != null && c.BusinessTitle.Contains(keyword)));
        }
        if (!string.IsNullOrWhiteSpace(filter.NodeName))
        {
            select = select.Where((a, b, c, d) => b.NodeName!.Contains(filter.NodeName!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowName))
        {
            select = select.Where((a, b, c, d) => d.FlowName.Contains(filter.FlowName!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowCode))
        {
            select = select.Where((a, b, c, d) => d.FlowCode.Contains(filter.FlowCode!));
        }
        if (!string.IsNullOrWhiteSpace(filter.FlowStatus))
        {
            select = select.Where((a, b, c, d) => c.FlowStatus.Contains(filter.FlowStatus!));
        }
        if (filter.BeginTime is { } beginTime)
        {
            select = select.Where((a, b, c, d) => a.CreateTime >= beginTime);
        }
        if (filter.EndTime is { } endTime)
        {
            select = select.Where((a, b, c, d) => a.CreateTime < endTime);
        }
        if (filter.InstanceId is { } instanceId)
        {
            select = select.Where((a, b, c, d) => b.InstanceId == instanceId);
        }
        if (filter.CreateByIds is { Length: > 0 } createByIds)
        {
            select = select.Where((a, b, c, d) => c.CreateBy != null && createByIds.Contains(c.CreateBy.Value));
        }
        if (!string.IsNullOrWhiteSpace(filter.Category) && long.TryParse(filter.Category, out var categoryId))
        {
            var categoryIds = await FlowDefinitionProjection.ExpandCategoryIdsAsync(fsql, categoryId, cancellationToken);
            select = select.Where((a, b, c, d) => d.Category != null && categoryIds.Contains(d.Category));
        }

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);
        // 接收人 id 是 long 列，FreeSql 不翻译 ToString；先按原生类型投影，再在内存里组装 VO
        var items = await select
            .OrderByDescending((a, b, c, d) => a.CreateTime)
            .OrderByDescending((a, b, c, d) => b.UpdateTime)
            .Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync((a, b, c, d) => new CopyRow
            {
                Id = b.Id,
                CreateTime = a.CreateTime,
                UpdateTime = b.UpdateTime,
                DefinitionId = b.DefinitionId,
                InstanceId = b.InstanceId,
                FlowName = d.FlowName,
                BusinessId = c.BusinessId,
                NodeCode = b.NodeCode,
                NodeName = b.NodeName,
                NodeType = b.NodeType,
                // 历史任务行未落快照时退回实例默认绑定（抄送呈现与待办/已办一致）
                FormBindingSnapshot = b.FormBinding ?? c.FormBinding,
                FlowCode = d.FlowCode,
                Version = d.Version,
                FlowStatus = c.FlowStatus,
                Category = d.Category,
                CcUserId = a.UserId,
                ReadStatus = a.ReadStatus,
                CreateBy = c.CreateBy,
                BusinessCode = c.BusinessCode,
                BusinessTitle = c.BusinessTitle
            }, cancellationToken);

        var rows = items.Select(item =>
        {
            var (formCustom, formPath) = FormBindingView.Of(item.FormBindingSnapshot);
            return new FlowTaskVo
            {
                Id = item.Id,
            CreateTime = item.CreateTime,
            UpdateTime = item.UpdateTime,
            DefinitionId = item.DefinitionId,
            InstanceId = item.InstanceId,
            FlowName = item.FlowName,
            BusinessId = item.BusinessId,
            NodeCode = item.NodeCode,
            NodeName = item.NodeName,
            NodeType = item.NodeType ?? 0,
            FormCustom = formCustom,
            FormPath = formPath,
            FlowCode = item.FlowCode,
            Version = item.Version,
            // 抄送来自历史任务，不关联待办实体，TaskVersion 保持 null。
            TaskVersion = null,
            FlowStatus = item.FlowStatus,
            Category = item.Category,
            ProcessedBy = item.CcUserId.ToString(CultureInfo.InvariantCulture),
            CreateBy = item.CreateBy,
            BusinessCode = item.BusinessCode,
            BusinessTitle = item.BusinessTitle,
            CcUnread = item.ReadStatus != WorkflowCcReadStatus.Read
            };
        }).ToList();

        return PageResult.Build(rows, total);
    }

    /// <summary>抄送分页原生投影（避免在 SQL 里转换 long 接收人 id）</summary>
    private sealed class CopyRow
    {
        public long Id { get; set; }
        public DateTime? CreateTime { get; set; }
        public DateTime? UpdateTime { get; set; }
        public long DefinitionId { get; set; }
        public long InstanceId { get; set; }
        public string? FlowName { get; set; }
        public string? BusinessId { get; set; }
        public string? NodeCode { get; set; }
        public string? NodeName { get; set; }
        public int? NodeType { get; set; }
        public string? FormBindingSnapshot { get; set; }
        public string? FlowCode { get; set; }
        public string? Version { get; set; }
        public string? FlowStatus { get; set; }
        public string? Category { get; set; }
        public long CcUserId { get; set; }
        public string? ReadStatus { get; set; }
        public long? CreateBy { get; set; }
        public string? BusinessCode { get; set; }
        public string? BusinessTitle { get; set; }
    }
}
