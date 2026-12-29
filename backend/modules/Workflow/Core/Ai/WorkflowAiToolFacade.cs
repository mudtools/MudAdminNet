using Mediator;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Modules.Workflow.ReadModels;
using MudAdmin.SharedKernel.Attributes;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.Ai;

/// <summary>
/// 工作流 AI 工具端口实现：只做权限守卫转发与 DTO 映射，查询实现复用既有处理器（<c>ReadModels</c>），
/// 事务由命令管道承担，本层不开事务。
/// </summary>
public sealed class WorkflowAiToolFacade(
    IMediator mediator,
    ITranslationService translation,
    TimeProvider timeProvider,
    WorkflowStartProposalService startProposals,
    WorkflowCompleteProposalService completeProposals) : IWorkflowAiToolFacade
{
    /// <inheritdoc />
    public bool Available => true;

    /// <inheritdoc />
    public async Task<IReadOnlyList<WorkflowStartableProcessDto>> GetStartableProcessesAsync(string? keyword,
        int limit, CancellationToken ct = default)
        => await mediator.Send(new GetWorkflowStartableProcessesQuery(keyword, limit), ct);

    /// <inheritdoc />
    public async Task<WorkflowFormSchemaDto?> GetFormSchemaAsync(string? flowCode, long? definitionId,
        CancellationToken ct = default)
        => await mediator.Send(new GetWorkflowFormSchemaQuery(flowCode, definitionId), ct);

    /// <inheritdoc />
    public async Task<WorkflowTaskPageDto> GetPendingTasksAsync(string? keyword, int page, int pageSize,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new GetFlowTaskWaitPageQuery(
            new PageQuery { PageNum = page, PageSize = pageSize },
            new FlowTaskBo { Keyword = keyword }, All: false), ct);

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var sponsors = result.Rows.Select(row => row.CreateBy).Where(id => id.HasValue)
            .Select(id => id!.Value.ToString(CultureInfo.InvariantCulture))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var names = sponsors.Length == 0
            ? new Dictionary<string, string?>()
            : await translation.TranslateBatchAsync(TranslationTypes.UserIdToNickname, sponsors, null, ct);
        return new WorkflowTaskPageDto(result.Total,
            result.Rows.Select(row => ToPendingTask(row, now, names)).ToList());
    }

    /// <inheritdoc />
    public async Task<WorkflowTaskDetailResultDto?> GetTaskDetailAsync(long? taskId, string? businessId,
        CancellationToken ct = default)
    {
        if (taskId is { } id)
        {
            // 详情 Handler 内部已做可见性守卫，越权与不存在同语义
            var task = await mediator.Send(new GetFlowTaskQuery(id), ct);
            return task is null ? null : new WorkflowTaskDetailResultDto(await LoadDetailAsync(task, ct), []);
        }

        if (string.IsNullOrWhiteSpace(businessId))
        {
            return null;
        }

        var candidates = await mediator.Send(new GetWorkflowPendingTaskCandidatesQuery(businessId!), ct);
        return candidates.Count switch
        {
            0 => null,
            1 => new WorkflowTaskDetailResultDto(await LoadCandidateDetailAsync(candidates[0].TaskId, ct), []),
            _ => new WorkflowTaskDetailResultDto(null, candidates)
        };
    }

    /// <inheritdoc />
    public Task<WorkflowStartProposalResult> CreateStartProposalAsync(WorkflowStartProposalRequest request,
        CancellationToken ct = default)
        => startProposals.PrepareAsync(request, ct);

    /// <inheritdoc />
    public Task<WorkflowCompleteProposalResult> CreateCompleteProposalAsync(WorkflowCompleteProposalRequest request,
        CancellationToken ct = default)
        => completeProposals.PrepareAsync(request, ct);

    /// <inheritdoc />
    public async Task<WorkflowProgressDto?> GetProgressAsync(string businessId, CancellationToken ct = default)
    {
        var instance = await mediator.Send(new GetFlowInstanceByBusinessIdQuery(businessId), ct);
        if (instance is null)
        {
            return null;
        }

        var timeline = await mediator.Send(new GetFlowHisTaskTimelineQuery(instance.Id, null), ct);
        var names = await TranslateUsersAsync(timeline.List.Select(item => item.Approver), ct);
        var nodes = timeline.List
            .Select(item => new WorkflowProgressNodeDto(
                item.NodeCode,
                item.NodeName,
                State: string.IsNullOrWhiteSpace(item.FlowTaskStatus) ? null : item.FlowTaskStatus,
                HandlerName: TranslateUsers(names, item.Approver),
                item.CreateTime,
                item.UpdateTime))
            .ToList();
        var current = nodes.FirstOrDefault(item =>
            string.Equals(item.State, "pending", StringComparison.OrdinalIgnoreCase)
            || string.Equals(item.State, "back", StringComparison.OrdinalIgnoreCase));
        return new WorkflowProgressDto(instance.Id, instance.FlowName, instance.FlowStatus,
            CurrentNodeName: current?.NodeName ?? instance.NodeName, nodes);
    }

    private async Task<WorkflowTaskDetailDto> LoadCandidateDetailAsync(long taskId, CancellationToken ct)
    {
        var task = await LoadTaskAsync(taskId, ct);
        return await LoadDetailAsync(task, ct);
    }

    private async Task<FlowTaskVo> LoadTaskAsync(long taskId, CancellationToken ct)
        => await mediator.Send(new GetFlowTaskQuery(taskId), ct)
           ?? throw new DomainException("任务不存在！");

    private async Task<WorkflowTaskDetailDto> LoadDetailAsync(FlowTaskVo task, CancellationToken ct)
    {
        var timeline = await mediator.Send(new GetFlowHisTaskTimelineQuery(task.InstanceId, null), ct);
        var nextNodes = await mediator.Send(new GetNextNodeListQuery(task.Id, null), ct);
        var variable = await mediator.Send(new GetInstanceVariableQuery(task.InstanceId), ct);
        var names = await TranslateUsersAsync(timeline.List.Select(item => item.Approver), ct);

        var history = timeline.List
            .Select(item => new WorkflowTaskHistoryDto(
                item.NodeName,
                UserName: TranslateUsers(names, item.Approver),
                Action: item.SkipType,
                item.Message,
                item.UpdateTime ?? item.CreateTime))
            .ToList();

        return new WorkflowTaskDetailDto(
            task.Id,
            task.FlowName,
            task.NodeName,
            FormSnapshot: variable.Variable,
            History: history,
            NextNodes: nextNodes.Select(node => new WorkflowNextNodeDto(node.NodeCode, node.NodeName)).ToList());
    }

    private Task<IReadOnlyDictionary<string, string?>> TranslateUsersAsync(
        IEnumerable<string?> users, CancellationToken ct)
    {
        var ids = users
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return ids.Length == 0
            ? Task.FromResult<IReadOnlyDictionary<string, string?>>(new Dictionary<string, string?>())
            : translation.TranslateBatchAsync(TranslationTypes.UserIdToNickname, ids, null, ct);
    }

    private static WorkflowPendingTaskDto ToPendingTask(FlowTaskVo task, DateTime now,
        IReadOnlyDictionary<string, string?> names)
    {
        var sponsor = task.CreateBy?.ToString(CultureInfo.InvariantCulture);
        return new WorkflowPendingTaskDto(
            task.Id,
            task.FlowName,
            task.NodeName,
            task.BusinessCode,
            task.BusinessTitle,
            SponsorName: sponsor is null ? null : names.GetValueOrDefault(sponsor),
            NodeArriveTime: task.CreateTime,
            StaySeconds: task.CreateTime is { } arrived
                ? Math.Max(0, (long)(now - arrived).TotalSeconds)
                : 0);
    }

    private static string? TranslateUsers(IReadOnlyDictionary<string, string?> names, string? userIds)
    {
        if (names.Count == 0 || string.IsNullOrWhiteSpace(userIds))
        {
            return null;
        }
        var parts = userIds.Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var translated = parts
            .Select(part => names.TryGetValue(part, out var name) && !string.IsNullOrWhiteSpace(name) ? name : null)
            .Where(name => name is not null)
            .Select(name => name!)
            .ToList();
        return translated.Count == 0 ? null : string.Join("、", translated);
    }
}
