using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components.Nodes;
using MudAdmin.Modules.AiOrchestration.Runtime.Macros;
using MudAdmin.Modules.AiOrchestration.Runtime.Scheduling;

namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>节点/运行级执行异常：<see cref="Code"/> 为收敛错误码（如 QUOTA_EXCEEDED）。</summary>
public sealed class AiWorkflowExecutionException(string code, string message) : Exception(message)
{
    /// <summary>收敛错误码。</summary>
    public string Code { get; } = code ?? throw new ArgumentNullException(nameof(code));
}

/// <summary>
/// DAG 调度器门面：以编译产物为唯一输入，按入边计数推进就绪队列；
/// fan_in 屏障等待全部上游、Condition 互斥选边、失败按 failFast 终止或负向剪枝；
/// 支持单节点快路径与多分支 Clone+受控合并，全程经 <see cref="IAiRunObserver"/> 异步暴露事件。

/// <para>
/// 检查点语义：每个节点「完整成功」（含副作用提交）后立即写检查点，快照携带
/// dsl_hash/schema/compiler 三元组；人工挂起前先落检查点再回调 <see cref="IAiRunObserver.SuspendedAsync"/>，
/// 由编排层据此把运行置为 WaitingForUser 并释放租约。续跑从检查点画布恢复，被挂起节点注入
/// 用户载荷重跑一次（<see cref="AiWorkflowRunResume"/>），其余已完成/已跳过节点不重复执行。
/// </para>
/// <para>
/// 本类只负责「准备运行态 + 单分支分派」：主循环状态机在 <see cref="AiWorkflowRunSession"/>，
/// 重试编排在 <see cref="AiNodeAttemptExecutor"/>，分支门选路在 <see cref="AiBranchRouter"/>，
/// Loop/Parallel 在 <see cref="LoopMacroExecutor"/>/<see cref="ParallelMacroExecutor"/>。
/// </para>
/// </summary>
public sealed class AiWorkflowRunner : IAiBranchRunner
{
    private readonly AiOrchestrationOptions _options;
    private readonly TimeProvider _clock;
    private readonly Dictionary<string, IAiNodeHandler> _handlers;
    private readonly AiNodeAttemptExecutor _attempts;
    private readonly Dictionary<string, IAiMacroExecutor> _macros;
    private readonly ILogger<AiNodeExecutionContext> _logger;
    private readonly IAiWorkflowRunStore _runs;

    /// <summary>
    /// 创建调度器：处理器按节点类型建立索引，重复注册直接失败；
    /// <paramref name="runs"/> 供执行状态机在节点批次边界检测外部叫停（Cancelled）后停止推进。
    /// </summary>
    public AiWorkflowRunner(IOptions<AiOrchestrationOptions> options, IEnumerable<IAiNodeHandler> handlers,
        TimeProvider clock, ILogger<AiNodeExecutionContext> logger, IAiWorkflowRunStore runs)
    {
        _options = (options ?? throw new ArgumentNullException(nameof(options))).Value;
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _handlers = BuildHandlerMap(handlers);
        _logger = logger;
        _runs = runs ?? throw new ArgumentNullException(nameof(runs));
        _attempts = new AiNodeAttemptExecutor(_options, _clock, logger);
        _macros = new IAiMacroExecutor[]
        {
            new LoopMacroExecutor(_options),
            new ParallelMacroExecutor(_options),
        }.ToDictionary(static executor => executor.NodeType, StringComparer.Ordinal);
    }

    /// <summary>
    /// 执行一次运行（全新、续跑或回放种子），返回最终画布与收敛状态。
    /// <paramref name="resume"/> 非空时必须与最近检查点的三元组和节点 id 匹配，校验由编排层完成；
    /// <paramref name="seedCanvas"/> 为回放/fork 注入的冻结画布：其中已完成节点不重复执行，
    /// 调度从其就绪边界继续。两者互斥，<paramref name="resume"/> 优先。
    /// </summary>
    public async Task<AiWorkflowRunResult> ExecuteAsync(
        AiCompiledWorkflow workflow,
        AiWorkflowRunRequest request,
        AiNodePorts ports,
        AiWorkflowRunResume? resume = null,
        AiCanvasState? seedCanvas = null,
        IAiRunObserver? observer = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(ports);

        if (resume is not null && !workflow.NodesById.ContainsKey(resume.NodeId))
        {
            throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.ResumeNodeMissing,
                $"续跑节点不存在于当前编译图：{resume.NodeId}");
        }

        var session = new AiWorkflowRunSession(workflow, request, ports, _options, _clock, resume, seedCanvas,
            observer, _runs, ct);
        return await session.RunAsync(this).ConfigureAwait(false);
    }

    /// <inheritdoc />
    async Task<InFlightOutcome> IAiBranchRunner.RunAsync(BranchExecution execution)
    {
        var node = execution.Node;
        var branch = execution.Canvas.Clone();
        var branchExecution = execution with { Canvas = branch };

        // 每次分支以主画布的克隆起步：token/用量只在合并时按输出对落账，分支内不污染主画布。
        if (AiWorkflowRunSupport.RemainingWallClockSeconds(execution.Request, execution.Run, _clock) is <= 0)
        {
            return AiWorkflowRunSupport.WallClockOutcome(node, branch, execution.Cursor, execution.Request);
        }

        if (execution.Observer is not null)
        {
            await execution.Observer.NodeStartedAsync(node, execution.Ct).ConfigureAwait(false);
        }

        // 宏不进处理器表：由调度器直接执行子图（Loop/Parallel 提供迭代与并发语义）。
        if (_macros.TryGetValue(node.Type, out var macro))
        {
            return await macro.RunAsync(branchExecution, this).ConfigureAwait(false);
        }

        if (!_handlers.TryGetValue(node.Type, out var handler))
        {
            const string message = "未注册的节点处理器";
            if (execution.Observer is not null)
            {
                await execution.Observer.NodeFailedAsync(node, AiOrchestrationRunCodes.NodeHandlerMissing, message,
                    true, execution.Ct).ConfigureAwait(false);
            }

            return new InFlightOutcome(node, branch, execution.Cursor, null,
                AiOrchestrationRunCodes.NodeHandlerMissing, message, FailFast: true, null, FailureNotified: true);
        }

        // 续跑载荷只注入被挂起节点本身；Agent 确认恢复路径绝不重试，避免提案重复确认。
        var resumePayload = execution.ResumePayloadFor(node);
        var policy = RetryPolicy.FromNode(node);
        if (policy.MaxAttempts <= 1 || resumePayload is not null)
        {
            return await _attempts.ExecuteSingleAsync(branchExecution, handler, resumePayload).ConfigureAwait(false);
        }

        return await _attempts.ExecuteRetryAsync(branchExecution, handler, policy).ConfigureAwait(false);
    }

    private static Dictionary<string, IAiNodeHandler> BuildHandlerMap(IEnumerable<IAiNodeHandler> handlers)
    {
        ArgumentNullException.ThrowIfNull(handlers);
        var map = new Dictionary<string, IAiNodeHandler>(StringComparer.Ordinal);
        foreach (var handler in handlers)
        {
            if (!map.TryAdd(handler.NodeType, handler))
            {
                throw new InvalidOperationException($"节点类型重复注册处理器：{handler.NodeType}");
            }
        }

        return map;
    }
}
