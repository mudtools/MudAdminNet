using Microsoft.Extensions.Logging;

using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Listeners;

/// <summary>
/// 监听器调度
/// 执行顺序为「节点监听器 → 定义监听器 → 全局监听器」，每层按
/// <c>listener_type</c>（逗号分隔）与 <c>listener_path</c>（<c>@@</c> 分隔）下标对齐取路径；
/// 路径可带参数 <c>path({"k":"v"})</c>，原文经 <see cref="WorkflowListenerContext.ListenerParams"/> 透出。
/// 路径为 <c>#{@bean.method(#listenerVariable)}</c> 时按表达式侧效执行（源 <c>ListenerStrategySpel</c>），
/// 未注册的路径只记日志并跳过（源端对取不到的 bean 同样静默跳过）。
/// </summary>
public sealed partial class WorkflowListenerDispatcher
{
    private static readonly string[] EngineTypes =
    [
        WorkflowListenerTypes.Start,
        WorkflowListenerTypes.Assignment,
        WorkflowListenerTypes.Finish,
        WorkflowListenerTypes.Create,
        // 表单加载监听器：设计器 execute/load 读取表单前触发（源 ListenerUtil.execute(... FORM_LOAD ...)）
        WorkflowListenerTypes.FormLoad
    ];

    private readonly Dictionary<string, IWorkflowListener> _listeners;
    private readonly IReadOnlyList<IWorkflowGlobalListener> _globalListeners;
    private readonly IWorkflowSpelBeanResolver? _spelBeans;
    private readonly ILogger<WorkflowListenerDispatcher> _logger;

    /// <summary>无 SpEL Bean 解析器（表达式路径跳过求值）：与带解析器的构造等价，显式声明可选端口</summary>
    public WorkflowListenerDispatcher(IEnumerable<IWorkflowListener> listeners,
        IEnumerable<IWorkflowGlobalListener> globalListeners, ILogger<WorkflowListenerDispatcher> logger)
        : this(listeners, globalListeners, null, logger)
    {
    }

    public WorkflowListenerDispatcher(IEnumerable<IWorkflowListener> listeners,
        IEnumerable<IWorkflowGlobalListener> globalListeners, IWorkflowSpelBeanResolver? spelBeans,
        ILogger<WorkflowListenerDispatcher> logger)
    {
        _logger = logger;
        _spelBeans = spelBeans;
        _globalListeners = globalListeners.ToList();
        _listeners = new Dictionary<string, IWorkflowListener>(StringComparer.Ordinal);
        foreach (var listener in listeners)
        {
            if (string.IsNullOrWhiteSpace(listener.Path))
            {
                Log.LogWarning1(_logger, listener.GetType().FullName);
                continue;
            }
            _listeners[listener.Path.Trim()] = listener;
        }
    }

    /// <summary>设计器下拉：已注册监听器（源 ListenerListService 的等价物；源端由宿主 SPI 提供）</summary>
    public IReadOnlyList<(string Path, string? Description)> Registered()
        => _listeners.Values
            .Select(listener => (listener.Path, listener.Description))
            .OrderBy(item => item.Path, StringComparer.Ordinal)
            .ToList();

    /// <summary>按类型派发（节点 → 定义 → 全局）</summary>
    public async Task NotifyAsync(string type, WorkflowListenerContext context, CancellationToken ct)
    {
        if (!EngineTypes.Contains(type, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        await ExecuteAsync(type, context.Node?.ListenerType, context.Node?.ListenerPath, context, ct);
        await ExecuteAsync(type, context.Definition.ListenerType, context.Definition.ListenerPath, context, ct);

        foreach (var globalListener in _globalListeners)
        {
            switch (type)
            {
                case WorkflowListenerTypes.Start:
                    await globalListener.OnStartAsync(context, ct);
                    break;
                case WorkflowListenerTypes.Assignment:
                    await globalListener.OnAssignmentAsync(context, ct);
                    break;
                case WorkflowListenerTypes.Finish:
                    await globalListener.OnFinishAsync(context, ct);
                    break;
                case WorkflowListenerTypes.Create:
                    await globalListener.OnCreateAsync(context, ct);
                    break;
            }
        }
    }

    private async Task ExecuteAsync(string type, string? listenerTypes, string? listenerPaths,
        WorkflowListenerContext context, CancellationToken ct)
    {
        Dictionary<string, object?>? variables = null;
        foreach (var (path, parameters) in WorkflowListenerConfig.Resolve(listenerTypes, listenerPaths, type, _logger))
        {
            context.ListenerParams = parameters;
            if (WorkflowListenerConfig.IsExpression(path))
            {
                variables ??= BuildExpressionVariables(context);
                EvaluateExpression(path, variables);
                continue;
            }

            if (!_listeners.TryGetValue(path, out var listener))
            {
                Log.LogDebug2(_logger, path, type);
                continue;
            }

            await listener.NotifyAsync(type, context, ct);
        }
    }

    /// <summary>监听器表达式变量：源 ListenerUtil 只放 listenerVariable，这里同时透出流程变量</summary>
    private static Dictionary<string, object?> BuildExpressionVariables(WorkflowListenerContext context)
    {
        var variables = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["listenerVariable"] = context
        };
        foreach (var (key, value) in context.Variables)
        {
            variables[key] = value;
        }
        return variables;
    }

    /// <summary>执行 <c>#{@bean.method(...)}</c> 监听器（源 ListenerStrategySpel：恒视为已处理）</summary>
    private void EvaluateExpression(string path, IReadOnlyDictionary<string, object?> variables)
    {
        try
        {
            WorkflowCondition.EvaluateTemplate(path, variables, _spelBeans);
        }
        catch (DomainException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new DomainException($"监听器表达式[{path}]执行失败：{ex.Message}");
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "监听器[{Listener}]未声明 Path，已忽略")]
        public static partial void LogWarning1(ILogger logger, string? listener);

        [LoggerMessage(Level = LogLevel.Debug, Message = "监听器路径[{Path}]未注册，跳过（类型 {Type}）")]
        public static partial void LogDebug2(ILogger logger, string path, string type);
    }
}

/// <summary>监听器配置解析（源 ListenerUtil.execute / getListenerPath）</summary>
public static partial class WorkflowListenerConfig
{
    /// <summary>
    /// 从类型串 + 路径串中取出指定类型的路径（下标对齐），并拆出括号内参数。
    /// 类型多于路径时跳过缺失项（源端会数组越界，这里按配置错误降级处理）。
    /// </summary>
    public static IReadOnlyList<(string Path, string? Parameters)> Resolve(string? listenerTypes,
        string? listenerPaths, string type, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(listenerTypes) || string.IsNullOrWhiteSpace(listenerPaths))
        {
            return [];
        }

        var typeArray = listenerTypes.Split(',');
        var pathArray = listenerPaths.Split("@@", StringSplitOptions.None);
        var result = new List<(string Path, string? Parameters)>(typeArray.Length);
        for (var index = 0; index < typeArray.Length; index++)
        {
            if (!string.Equals(typeArray[index].Trim(), type, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (index >= pathArray.Length)
            {
                if (logger is not null)
                {
                    Log.LogListenerPathMissing(logger, type, index);
                }

                continue;
            }

            var raw = pathArray[index].Trim();
            if (raw.Length == 0)
            {
                continue;
            }

            // 表达式监听器（#{@bean.method(...)}）整体保留：括号属于调用语法，不能当参数截断
            if (IsExpression(raw))
            {
                result.Add((raw, null));
                continue;
            }

            var open = raw.IndexOf('(');
            if (open < 0)
            {
                result.Add((raw, null));
                continue;
            }

            var close = raw.LastIndexOf(')');
            var parameters = close > open ? raw[(open + 1)..close] : raw[(open + 1)..];
            result.Add((raw[..open].Trim(), parameters));
        }
        return result;
    }

    /// <summary>是否表达式监听器（<c>#{...}</c>/<c>${...}</c>/<c>@bean</c>）</summary>
    public static bool IsExpression(string path)
        => path.StartsWith("#{", StringComparison.Ordinal)
           || path.StartsWith("${", StringComparison.Ordinal)
           || path.StartsWith('@');

    /// <summary>把监听器改写的办理人计划落到任务上（覆盖时先清空旧办理人）</summary>
    public static bool NeedsOverride(IReadOnlyList<long>? planned, IReadOnlyList<long>? desired)
    {
        if (desired is null || desired.Count == 0)
        {
            return false;
        }
        return planned is null || !planned.OrderBy(id => id).SequenceEqual(desired.OrderBy(id => id));
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "监听器配置缺少路径（类型 {Type}，下标 {Index}），已跳过")]
        public static partial void LogListenerPathMissing(ILogger logger, string type, int index);
    }
}
