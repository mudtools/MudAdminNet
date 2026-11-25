using System.Globalization;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 请假单读侧（对应源 TestLeaveMapper.selectVoPage/selectVoList/selectVoById）：
/// 查询条件＝请假类型等值 + 天数区间，按创建时间倒序；详情在已发起时回填 flowCode（续提交用）。
/// </summary>
internal static class TestLeaveProjection
{
    internal const string DataPermissionKey = "workflow:leave:list";

    internal static async Task<ISelect<TestLeave>> BuildScopedAsync(IFreeSql fsql, TestLeaveBo filter,
        ICurrentUser currentUser, IDataScopeService dataScope, CancellationToken cancellationToken)
    {
        var select = Build(fsql, filter);
        return await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.CreateDept, a => a.CreateBy, DataPermissionKey, cancellationToken);
    }

    public static ISelect<TestLeave> Build(IFreeSql fsql, TestLeaveBo filter)
        => fsql.Select<TestLeave>()
            .WhereIf(!string.IsNullOrWhiteSpace(filter.LeaveType), a => a.LeaveType == filter.LeaveType)
            .WhereIf(filter.StartLeaveDays.HasValue, a => a.LeaveDays >= filter.StartLeaveDays!.Value)
            .WhereIf(filter.EndLeaveDays.HasValue, a => a.LeaveDays <= filter.EndLeaveDays!.Value)
            .WhereIf(!string.IsNullOrWhiteSpace(filter.Keyword), a =>
                a.ApplyCode.Contains(filter.Keyword!) ||
                a.LeaveType.Contains(filter.Keyword!) ||
                a.Remark!.Contains(filter.Keyword!));

    public static TestLeaveVo Map(TestLeave leave, string? flowCode = null) => new()
    {
        Id = leave.Id,
        ApplyCode = leave.ApplyCode,
        LeaveType = leave.LeaveType,
        StartDate = leave.StartDate,
        EndDate = leave.EndDate,
        LeaveDays = leave.LeaveDays,
        Remark = leave.Remark,
        Status = leave.Status,
        FlowCode = flowCode,
        CreateTime = leave.CreateTime
    };
}

/// <summary>请假单分页 Handler</summary>
public sealed class GetTestLeavePageQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetTestLeavePageQuery, PageResult<TestLeaveVo>>
{
    public async ValueTask<PageResult<TestLeaveVo>> Handle(GetTestLeavePageQuery query, CancellationToken cancellationToken)
    {
        var select = await TestLeaveProjection.BuildScopedAsync(fsql, query.Filter, currentUser, dataScope,
            cancellationToken);
        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderByDescending(a => a.CreateTime);
        foreach (var order in OrderByMapper.Map<TestLeave>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize).ToListAsync(cancellationToken);
        return PageResult.Build(rows.Select(leave => TestLeaveProjection.Map(leave)).ToList(), total);
    }
}

/// <summary>请假单列表 Handler（导出复用）</summary>
public sealed class GetTestLeaveListQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope)
    : IQueryHandler<GetTestLeaveListQuery, IReadOnlyList<TestLeaveVo>>
{
    public async ValueTask<IReadOnlyList<TestLeaveVo>> Handle(GetTestLeaveListQuery query, CancellationToken cancellationToken)
    {
        var select = await TestLeaveProjection.BuildScopedAsync(fsql, query.Filter, currentUser, dataScope,
            cancellationToken);
        var rows = await select.OrderByDescending(a => a.CreateTime).ToListAsync(cancellationToken);
        return rows.Select(leave => TestLeaveProjection.Map(leave)).ToList();
    }
}

/// <summary>请假单详情 Handler（数据范围不可见等价不存在；回填已发起流程的编码）</summary>
public sealed class GetTestLeaveQueryHandler(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope) : IQueryHandler<GetTestLeaveQuery, TestLeaveVo?>
{
    public async ValueTask<TestLeaveVo?> Handle(GetTestLeaveQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<TestLeave>().Where(a => a.Id == query.Id);
        select = await select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.CreateDept, a => a.CreateBy, TestLeaveProjection.DataPermissionKey, cancellationToken);
        var leave = await select.FirstAsync(cancellationToken);
        if (leave is null)
        {
            return null;
        }

        var businessId = leave.Id.ToString(CultureInfo.CurrentCulture);
        var instance = await fsql.Select<FlowInstance>()
            .Where(a => a.BusinessId == businessId && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync(cancellationToken);
        string? flowCode = null;
        if (instance is not null)
        {
            var codes = await fsql.Select<FlowDefinition>()
                .Where(a => a.Id == instance.DefinitionId && (a.DelFlag == null || a.DelFlag != "1"))
                .ToListAsync(a => a.FlowCode, cancellationToken);
            flowCode = codes.FirstOrDefault();
        }

        return TestLeaveProjection.Map(leave, flowCode);
    }
}
