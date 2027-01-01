using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiOrchestration.Persistence;

/// <summary>
/// 编排运行运维读模型（sys_ai_workflow_run）：只读分页检索，
/// 与状态机存储（<see cref="AiWorkflowRunStore"/>）分离以控制单类体量。
/// </summary>
public sealed class AiWorkflowRunOpsQueries(IFreeSql fsql) : IAiWorkflowRunOpsQueries
{
    /// <summary>单页上限（防止前端一次拉全表）</summary>
    private const int MaxPageSize = 100;

    /// <inheritdoc />
    public async Task<PageResult<SysAiWorkflowRun>> ListAsync(AiWorkflowRunOpsFilter filter,
        CancellationToken ct = default)
    {
        var page = Math.Max(1, filter.PageNum);
        var size = Math.Clamp(filter.PageSize, 1, MaxPageSize);
        var query = fsql.Select<SysAiWorkflowRun>();
        if (!string.IsNullOrWhiteSpace(filter.Source))
        {
            var source = filter.Source.Trim();
            query = query.Where(run => run.Source == source);
        }

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            var status = filter.Status.Trim();
            query = query.Where(run => run.Status == status);
        }

        if (filter.AgentId is { } agentId)
        {
            query = query.Where(run => run.AgentId == agentId);
        }

        if (filter.JobId is { } jobId)
        {
            query = query.Where(run => run.JobId == jobId);
        }

        if (filter.BeginUtc is { } begin)
        {
            query = query.Where(run => run.CreateTime >= begin);
        }

        if (filter.EndExclusiveUtc is { } end)
        {
            query = query.Where(run => run.CreateTime < end);
        }

        var total = await query.CountAsync(ct).ConfigureAwait(false);
        if (total == 0)
        {
            return PageResult.Build<SysAiWorkflowRun>();
        }

        var rows = await query.OrderByDescending(run => run.CreateTime).Page(page, size)
            .ToListAsync(ct).ConfigureAwait(false);
        return PageResult.Build(rows, total);
    }
}
