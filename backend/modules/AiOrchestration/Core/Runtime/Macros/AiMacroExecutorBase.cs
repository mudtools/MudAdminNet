using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Runtime.Scheduling;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Macros;

/// <summary>
/// 宏执行骨架：把原 <c>RunMacroAsync</c> 的「子图构建 → 分派 → 截断/异常收敛 → 完成回调」收口到基类，
/// Loop/Parallel 只实现各自的迭代与并发语义（<see cref="ExecuteCoreAsync"/>）。
/// </summary>
internal abstract class AiMacroExecutorBase(AiOrchestrationOptions options) : IAiMacroExecutor
{
    private readonly AiOrchestrationOptions _options = options ?? throw new ArgumentNullException(nameof(options));

    protected AiOrchestrationOptions Options => _options;

    /// <summary>本执行器支持的节点类型，由子类声明。</summary>
    public abstract string NodeType { get; }

    public async Task<InFlightOutcome> RunAsync(BranchExecution execution, IAiBranchRunner branches)
    {
        var node = execution.Node;
        var context = new MacroContext(execution, branches,
            AiMacroSubgraph.BuildShape(execution.Workflow, node), execution.ResumePayloadForMacro(node));
        try
        {
            var result = await ExecuteCoreAsync(context).ConfigureAwait(false);
            if (result.Truncated)
            {
                const string message = "Loop 达到 maxIterations 上限被截断";
                return new InFlightOutcome(node, execution.Canvas, execution.Cursor, result.Data,
                    AiOrchestrationRunCodes.LoopMaxIterations, message, FailFast: false, null);
            }

            if (execution.Observer is not null)
            {
                await execution.Observer.NodeFinishedAsync(node, result.Data, execution.Cursor, execution.Ct)
                    .ConfigureAwait(false);
            }

            return new InFlightOutcome(node, execution.Canvas, execution.Cursor, result.Data,
                null, null, FailFast: true, result.Data.Suspend);
        }
        catch (OperationCanceledException) when (execution.Ct.IsCancellationRequested)
        {
            throw;
        }
        catch (AiWorkflowExecutionException exception)
        {
            var failFast = AiWorkflowRunSupport.IsAttention(exception.Code)
                           || AiWorkflowRunSupport.FailFastOf(node);
            if (execution.Observer is not null)
            {
                await execution.Observer.NodeFailedAsync(node, exception.Code, exception.Message, failFast,
                    execution.Ct).ConfigureAwait(false);
            }

            return new InFlightOutcome(node, execution.Canvas, execution.Cursor, null,
                exception.Code, exception.Message, failFast, null, FailureNotified: true);
        }
        catch (Exception exception)
        {
            var failFast = AiWorkflowRunSupport.FailFastOf(node);
            if (execution.Observer is not null)
            {
                await execution.Observer.NodeFailedAsync(node, AiOrchestrationRunCodes.NodeFailed,
                    exception.Message, failFast, execution.Ct).ConfigureAwait(false);
            }

            return new InFlightOutcome(node, execution.Canvas, execution.Cursor, null,
                AiOrchestrationRunCodes.NodeFailed, exception.Message, failFast, null, FailureNotified: true);
        }
    }

    /// <summary>子类实现：返回本轮宏的执行数据与是否截断。</summary>
    protected abstract Task<MacroExecution> ExecuteCoreAsync(MacroContext context);
}
