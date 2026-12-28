using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Application.Ports;

namespace MudAdmin.Modules.AiOrchestration.Persistence;

/// <summary>
/// 运行录制器工厂：录制器绑定 runId，无法直接 Singleton/Scoped 构造，故以工厂注入创建。
/// Runner 与分叉服务经此拿到同一构造口径，消除两处手工 <c>new AiWorkflowRunRecorder</c>。
/// </summary>
public interface IAiWorkflowRunRecorderFactory
{
    AiWorkflowRunRecorder Create(long runId);
}

public sealed class AiWorkflowRunRecorderFactory(
    IAiWorkflowCheckpointStore checkpoints,
    IAiWorkflowRunStore runs,
    IExecutionEventStore events,
    TimeProvider clock,
    ILoggerFactory loggerFactory,
    IOptions<AiOrchestrationOptions> options) : IAiWorkflowRunRecorderFactory
{
    public AiWorkflowRunRecorder Create(long runId)
        => new(checkpoints, runs, events, clock, loggerFactory.CreateLogger<AiWorkflowRunRecorder>(), runId,
            options.Value.LeaseSeconds);
}
