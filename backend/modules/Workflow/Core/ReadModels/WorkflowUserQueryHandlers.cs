using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>工作流人员目录读侧：数据权限由系统目录端口统一执行。</summary>
public sealed class GetWorkflowUserOptionsQueryHandler(ISystemDirectory directory)
    : IQueryHandler<GetWorkflowUserOptionsQuery, PageResult<WorkflowUserOptionVo>>
{
    public async ValueTask<PageResult<WorkflowUserOptionVo>> Handle(GetWorkflowUserOptionsQuery query,
        CancellationToken cancellationToken)
    {
        var page = await directory.ListWorkflowUserOptionsAsync(query.UserName, query.NickName, query.DeptId,
            query.PageNum, query.PageSize, cancellationToken);
        var rows = page.Items.Select(item => new WorkflowUserOptionVo
        {
            UserId = item.UserId,
            UserName = item.UserName,
            NickName = item.NickName,
            DeptId = item.DeptId
        }).ToList();
        return PageResult.Build(rows, page.Total);
    }
}