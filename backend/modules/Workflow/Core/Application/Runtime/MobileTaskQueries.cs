using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Runtime;

/// <summary>移动任务详情；taskId 可为待办 id 或已办/抄送列表的历史任务 id。</summary>
public sealed record GetMobileTaskQuery(long TaskId) : IQuery<MobileTaskDetailVo>;