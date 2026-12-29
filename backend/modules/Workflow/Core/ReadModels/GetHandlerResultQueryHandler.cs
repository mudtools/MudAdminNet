using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Utils;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 办理人列表 Handler（源 FlwTaskAssigneeServiceImpl.getHandlerSelect）：
/// 用户/角色/部门/岗位走系统目录只读端口，SpEL 走模块内表达式表；用户/部门/岗位附部门树。
/// </summary>
public sealed class GetHandlerResultQueryHandler(IFreeSql fsql, ISystemDirectory directory)
    : IQueryHandler<GetHandlerResultQuery, HandlerSelectVo>
{
    public async ValueTask<HandlerSelectVo> Handle(GetHandlerResultQuery query, CancellationToken cancellationToken)
    {
        var condition = query.Query;
        var handlerType = string.IsNullOrWhiteSpace(condition.HandlerType) ? "用户" : condition.HandlerType!;
        var pageNum = condition.PageNum is > 0 ? condition.PageNum.Value : 1;
        var pageSize = condition.PageSize is > 0 ? condition.PageSize.Value : 10;
        var groupId = long.TryParse(condition.GroupId, out var parsedGroupId) ? parsedGroupId : (long?)null;

        List<HandlerAuthVo> rows;
        long total;
        var needsDeptTree = false;

        switch (handlerType)
        {
            case "用户":
                {
                    needsDeptTree = true;
                    var page = await directory.ListUsersAsync(condition.HandlerCode, condition.HandlerName, groupId,
                        pageNum, pageSize, cancellationToken);
                    total = page.Total;
                    rows = page.Items.Select(item => new HandlerAuthVo
                    {
                        StorageId = WorkflowAssigneeStorage.Build(WorkflowAssigneeType.User, item.Id),
                        HandlerCode = item.Code,
                        HandlerName = item.Name,
                        CreateTime = DesignerDefaults.FormatTime(item.CreateTime),
                        GroupId = item.GroupId
                    }).ToList();
                    break;
                }
            case "角色":
                {
                    var page = await directory.ListRolesAsync(condition.HandlerCode, condition.HandlerName,
                        pageNum, pageSize, cancellationToken);
                    total = page.Total;
                    rows = page.Items.Select(item => new HandlerAuthVo
                    {
                        StorageId = WorkflowAssigneeStorage.Build(WorkflowAssigneeType.Role, item.Id),
                        HandlerCode = item.Code,
                        HandlerName = item.Name,
                        CreateTime = DesignerDefaults.FormatTime(item.CreateTime)
                    }).ToList();
                    break;
                }
            case "部门":
                {
                    needsDeptTree = true;
                    var depts = await directory.GetDeptsAsync(cancellationToken);
                    var filtered = depts
                        .Where(item => groupId is null || item.ParentId == groupId)
                        .Where(item => string.IsNullOrWhiteSpace(condition.HandlerCode) || item.Id.ToString(CultureInfo.CurrentCulture) == condition.HandlerCode)
                        .Where(item => string.IsNullOrWhiteSpace(condition.HandlerName)
                                       || (item.Name ?? string.Empty).Contains(condition.HandlerName!))
                        .ToList();
                    total = filtered.Count;
                    rows = filtered.Skip((pageNum - 1) * pageSize).Take(pageSize).Select(item => new HandlerAuthVo
                    {
                        StorageId = WorkflowAssigneeStorage.Build(WorkflowAssigneeType.Dept, item.Id),
                        HandlerCode = item.Id.ToString(CultureInfo.CurrentCulture),
                        HandlerName = item.Name,
                        GroupId = item.ParentId
                    }).ToList();
                    break;
                }
            case "岗位":
                {
                    needsDeptTree = true;
                    var page = await directory.ListPostsAsync(condition.HandlerCode, condition.HandlerName,
                        groupId, pageNum, pageSize, cancellationToken);
                    total = page.Total;
                    rows = page.Items.Select(item => new HandlerAuthVo
                    {
                        StorageId = WorkflowAssigneeStorage.Build(WorkflowAssigneeType.Post, item.Id),
                        HandlerCode = item.Code,
                        HandlerName = item.Name,
                        CreateTime = DesignerDefaults.FormatTime(item.CreateTime),
                        GroupId = item.GroupId
                    }).ToList();
                    break;
                }
            case "SpEL表达式":
                {
                    var select = fsql.Select<FlowSpel>()
                        .Where(a => a.Status == FlowSpel.StatusNormal)
                        .WhereIf(!string.IsNullOrWhiteSpace(condition.HandlerCode),
                            a => a.ViewSpel.Contains(condition.HandlerCode!))
                        .WhereIf(!string.IsNullOrWhiteSpace(condition.HandlerName),
                            a => a.Remark!.Contains(condition.HandlerName!));
                    total = await select.CountAsync(cancellationToken);
                    var spels = await select.OrderBy(a => a.Id)
                        .Skip((pageNum - 1) * pageSize)
                        .Take(pageSize)
                        .ToListAsync(cancellationToken);
                    rows = spels.Select(item => new HandlerAuthVo
                    {
                        StorageId = item.ViewSpel,
                        HandlerCode = item.ViewSpel,
                        HandlerName = string.IsNullOrWhiteSpace(item.Remark) ? "无" : item.Remark,
                        CreateTime = DesignerDefaults.FormatTime(item.CreateTime)
                    }).ToList();
                    break;
                }
            default:
                throw new ServiceException("未知的办理人类型: " + handlerType);
        }

        // 分组名称：用户/岗位/部门取所属部门名称，角色固定"默认分组"
        var groupIds = rows.Where(item => item.GroupId.HasValue).Select(item => item.GroupId!.Value).Distinct().ToArray();
        var groupNames = groupIds.Length == 0
            ? new Dictionary<long, string>()
            : new Dictionary<long, string>(await directory.GetDeptNamesAsync(groupIds, cancellationToken));
        foreach (var row in rows)
        {
            row.GroupName = handlerType == "角色"
                ? WorkflowAssigneeStorage.DefaultGroupName
                : row.GroupId.HasValue && groupNames.TryGetValue(row.GroupId.Value, out var deptName)
                    ? deptName
                    : WorkflowAssigneeStorage.DefaultGroupName;
            row.GroupId = null;
        }

        IReadOnlyList<TreeVo> tree = [];
        if (needsDeptTree)
        {
            var depts = await directory.GetDeptsAsync(cancellationToken);
            tree = DesignerDefaults.BuildTree(depts
                .Select(item => (item.Id.ToString(CultureInfo.InvariantCulture), item.Name,
                    (string?)item.ParentId.ToString(CultureInfo.InvariantCulture)))
                .ToList());
        }

        return new HandlerSelectVo
        {
            HandlerAuths = new FlowPageVo<HandlerAuthVo> { Total = total, Rows = rows },
            TreeSelections = tree
        };
    }
}
