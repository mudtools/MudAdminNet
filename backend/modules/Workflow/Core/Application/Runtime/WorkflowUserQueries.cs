using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Runtime;

/// <summary>工作流人员选择目录；仅返回账号、昵称与部门，不替代系统用户治理列表。</summary>
public sealed record GetWorkflowUserOptionsQuery(
    string? UserName,
    string? NickName,
    long? DeptId,
    int PageNum,
    int PageSize) : IQuery<PageResult<WorkflowUserOptionVo>>;