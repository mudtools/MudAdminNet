using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Tools;

namespace MudAdmin.AI.Middleware;

/// <summary>
/// 中间件管道：按 <see cref="IAiTurnMiddleware.Order"/> 升序稳定排序，六钩子顺序派发；
/// 工具调用与模型装饰均按「Order 小者在外层」包成洋葱（<see cref="WrapModelAsync"/> 与
/// <see cref="BuildToolInvoker"/> 语义一致），Order 最小者最先进入、覆盖整段下游耗时。
/// 默认顺序收敛为 Telemetry(100) → Guard(200) → Approval(300) → Reduction(400) →
/// Skill(500) → SubAgent(600) → DynamicToolSearch(700) → Summarization(800)；
/// <c>Ai:Middleware:Order</c> 可按键覆盖单个中间件（应急调序，未列出者保持默认）。
/// 管道本身无状态；轮级可变字段全部留在 <see cref="AiTurnAttemptScope"/>。
/// </summary>
internal sealed class AiMiddlewarePipeline
{
    private readonly List<IAiTurnMiddleware> _middlewares;
    private readonly List<IToolContributor> _contributors;
    private readonly Dictionary<string, int> _orderOverrides;
    private readonly int _maxParallelReadOnly;

    public AiMiddlewarePipeline(IEnumerable<IAiTurnMiddleware> middlewares,
        IEnumerable<IToolContributor> contributors,
        IOptionsMonitor<AiOptions>? options = null)
    {
        _maxParallelReadOnly = options?.CurrentValue.Tools.MaxParallelReadOnly ?? 4;
        _orderOverrides = options?.CurrentValue.Middleware.Order
            .Where(pair => pair.Value > 0)
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase)
            ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        _middlewares = middlewares
            .OrderBy(EffectiveOrder)
            .ThenBy(middleware => middleware.GetType().FullName, StringComparer.Ordinal)
            .ToList();
        _contributors = contributors
            .OrderBy(contributor => contributor.Order)
            .ThenBy(contributor => contributor.GetType().FullName, StringComparer.Ordinal)
            .ToList();
    }

    private int EffectiveOrder(IAiTurnMiddleware middleware)
        => _orderOverrides.TryGetValue(middleware.GetType().Name, out var configured) ? configured : middleware.Order;

    /// <summary>已装配的中间件（只读视图，顺序即执行顺序）。</summary>
    public IReadOnlyList<IAiTurnMiddleware> Middlewares => _middlewares;

    /// <summary>BeforeAgent：顺序派发，返回最后草稿。</summary>
    public async ValueTask<AiTurnAgentDraft> BeforeAgentAsync(AiTurnAttemptScope scope, AiTurnAgentDraft draft,
        CancellationToken ct)
    {
        var current = draft;
        foreach (var middleware in _middlewares)
        {
            current = await middleware.BeforeAgentAsync(scope, current, ct).ConfigureAwait(false);
        }

        return current;
    }

    /// <summary>BeforeModelRewrite：顺序派发。</summary>
    public async ValueTask<string> BeforeModelRewriteAsync(AiTurnAttemptScope scope, string content,
        CancellationToken ct)
    {
        var current = content;
        foreach (var middleware in _middlewares)
        {
            current = await middleware.BeforeModelRewriteAsync(scope, current, ct).ConfigureAwait(false);
        }

        return current;
    }

    /// <summary>AfterModelRewrite：顺序派发。</summary>
    public async ValueTask<AiModelStreamEvent> AfterModelRewriteAsync(AiTurnAttemptScope scope,
        AiModelStreamEvent modelEvent, CancellationToken ct)
    {
        var current = modelEvent;
        foreach (var middleware in _middlewares)
        {
            current = await middleware.AfterModelRewriteAsync(scope, current, ct).ConfigureAwait(false);
        }

        return current;
    }

    /// <summary>WrapModel：按注册顺序装饰模型调用（前者更靠近内层），结果类型由链路决定。</summary>
    public ValueTask<T> WrapModelAsync<T>(AiTurnAttemptScope scope, AiTurnAttemptPlan plan,
        Func<AiTurnAttemptPlan, CancellationToken, ValueTask<T>> next, CancellationToken ct)
        => InvokeWrapAsync(scope, plan, next, 0, ct);

    private async ValueTask<T> InvokeWrapAsync<T>(AiTurnAttemptScope scope,
        AiTurnAttemptPlan plan,
        Func<AiTurnAttemptPlan, CancellationToken, ValueTask<T>> next,
        int index, CancellationToken ct)
    {
        if (index >= _middlewares.Count)
        {
            return await next(plan, ct).ConfigureAwait(false);
        }

        var middleware = _middlewares[index];
        return await middleware.WrapModelAsync(scope, plan,
            (innerPlan, innerCt) => InvokeWrapAsync(scope, innerPlan, next, index + 1, innerCt), ct)
            .ConfigureAwait(false);
    }

    /// <summary>AfterAgent：顺序派发。</summary>
    public async ValueTask<AiTurnAgentOutcome> AfterAgentAsync(AiTurnAttemptScope scope, AiTurnAgentOutcome outcome,
        CancellationToken ct)
    {
        var current = outcome;
        foreach (var middleware in _middlewares)
        {
            current = await middleware.AfterAgentAsync(scope, current, ct).ConfigureAwait(false);
        }

        return current;
    }

    /// <summary>工具贡献：合并所有贡献者（含直返表）。</summary>
    public async Task<IReadOnlyList<AiToolFunction>> ContributeToolsAsync(AiTurnToolsetRequest request,
        AiTurnAttemptScope attemptScope, CancellationToken ct)
    {
        var items = new List<AiToolFunction>();
        foreach (var contributor in _contributors)
        {
            var contributed = await contributor.ContributeToolsAsync(request, attemptScope, ct).ConfigureAwait(false);
            items.AddRange(contributed);
        }

        return items;
    }

    /// <summary>
    /// 直返表：按贡献顺序合并各贡献者，重复键保留先贡献者（与工具集去重口径一致）。
    /// </summary>
    public IReadOnlyDictionary<string, string> CollectReturnDirectlyTables(AiTurnToolsetRequest request)
    {
        var table = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var contributor in _contributors)
        {
            if (!contributor.ContributeReturnDirectly(request, out var contributed) || contributed is null)
            {
                continue;
            }

            foreach (var pair in contributed)
            {
                table.TryAdd(pair.Key, pair.Value);
            }
        }

        return table;
    }

    /// <summary>组合本次尝试的工具洋葱：返回统一 invoker（元数据包装由调用方完成）。</summary>
    public Func<AiToolInvocation, CancellationToken, ValueTask<AiToolExecution>> BuildToolInvoker(
        AiTurnAttemptScope scope)
    {
        // 逆序包装：列表中靠前者更靠近内层，靠后者更靠近外层
        AiToolInvokeNext chain = InnerInvokeAsync;
        foreach (var middleware in EnumerateReverse())
        {
            var current = middleware;
            var next = chain;
            chain = (invocation, ct) => current.ToolInvokeAsync(scope, invocation, next, ct);
        }

        return (invocation, ct) => chain(invocation, ct);

        async ValueTask<AiToolExecution> InnerInvokeAsync(AiToolInvocation invocation, CancellationToken ct)
        {
            AiToolConcurrencyGate? gate;
            lock (scope)
            {
                gate = scope.ConcurrencyGate ??= new AiToolConcurrencyGate(
                    scope.MaxParallelReadOnly > 0 ? scope.MaxParallelReadOnly : _maxParallelReadOnly);
            }

            var result = await gate.InvokeAsync(invocation.Descriptor.GetEffectiveCapability(),
                async innerCt => await invocation.Function.InvokeAsync(invocation.Arguments, innerCt)
                    .ConfigureAwait(false),
                ct).ConfigureAwait(false);
            return new AiToolExecution(result, AiToolExecution.Success, null, 0,
                AiToolErrorEnvelope.CharsOf(result));
        }
    }

    private IEnumerable<IAiTurnMiddleware> EnumerateReverse()
    {
        for (var i = _middlewares.Count - 1; i >= 0; i--)
        {
            yield return _middlewares[i];
        }
    }
}
