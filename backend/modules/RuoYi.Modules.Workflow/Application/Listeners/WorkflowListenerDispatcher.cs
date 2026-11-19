using Microsoft.Extensions.Logging;

using RuoYi.Modules.Workflow.Domain;

namespace RuoYi.Modules.Workflow.Application.Listeners;

/// <summary>
/// 监听器调度（对应源 warm-flow <c>ListenerUtil.executeListener</c>）：
/// 执行顺序为「节点监听器 → 定义监听器 → 全局监听器」，每层按
/// <c>listener_type</c>（逗号分隔）与 <c>listener_path</c>（<c>@@</c> 分隔）下标对齐取路径；
/// 路径可带参数 <c>path({"k":"v"})</c>，原文经 <see cref="WorkflowListenerContext.ListenerParams"/> 透出。
/// 未注册的路径只记日志并跳过（源端对取不到的 bean 同样静默跳过）。
/// </summary>
public sealed class WorkflowListenerDispatcher
{
    private static readonly string[] EngineTypes =
    [
        WorkflowListenerTypes.START,
        WorkflowListenerTypes.ASSIGNMENT,
        WorkflowListenerTypes.FINISH,
        WorkflowListenerTypes.CREATE
    ];

    private readonly Dictionary<string, IWorkflowListener> _listeners;
    private readonly IReadOnlyList<IWorkflowGlobalListener> _globalListeners;
    private readonly ILogger<WorkflowListenerDispatcher> _logger;

    public WorkflowListenerDispatcher(IEnumerable<IWorkflowListener> listeners,
        IEnumerable<IWorkflowGlobalListener> globalListeners, ILogger<WorkflowListenerDispatcher> logger)
    {
        _logger = logger;
        _globalListeners = globalListeners.ToList();
        _listeners = new Dictionary<string, IWorkflowListener>(StringComparer.Ordinal);
        foreach (var listener in listeners)
        {
            if (string.IsNullOrWhiteSpace(listener.Path))
            {
                _logger.LogWarning("监听器[{Listener}]未声明 Path，已忽略", listener.GetType().FullName);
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
                case WorkflowListenerTypes.START:
                    await globalListener.OnStartAsync(context, ct);
                    break;
                case WorkflowListenerTypes.ASSIGNMENT:
                    await globalListener.OnAssignmentAsync(context, ct);
                    break;
                case WorkflowListenerTypes.FINISH:
                    await globalListener.OnFinishAsync(context, ct);
                    break;
                case WorkflowListenerTypes.CREATE:
                    await globalListener.OnCreateAsync(context, ct);
                    break;
            }
        }
    }

    private async Task ExecuteAsync(string type, string? listenerTypes, string? listenerPaths,
        WorkflowListenerContext context, CancellationToken ct)
    {
        foreach (var (path, parameters) in WorkflowListenerConfig.Resolve(listenerTypes, listenerPaths, type, _logger))
        {
            if (!_listeners.TryGetValue(path, out var listener))
            {
                _logger.LogDebug("监听器路径[{Path}]未注册，跳过（类型 {Type}）", path, type);
                continue;
            }

            context.ListenerParams = parameters;
            await listener.NotifyAsync(type, context, ct);
        }
    }
}

/// <summary>监听器配置解析（源 ListenerUtil.execute / getListenerPath）</summary>
public static class WorkflowListenerConfig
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
                logger?.LogWarning("监听器配置缺少路径（类型 {Type}，下标 {Index}），已跳过", type, index);
                continue;
            }

            var raw = pathArray[index].Trim();
            if (raw.Length == 0)
            {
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

    /// <summary>把监听器改写的办理人计划落到任务上（覆盖时先清空旧办理人）</summary>
    public static bool NeedsOverride(IReadOnlyList<long>? planned, IReadOnlyList<long>? desired)
    {
        if (desired is null || desired.Count == 0)
        {
            return false;
        }
        return planned is null || !planned.OrderBy(id => id).SequenceEqual(desired.OrderBy(id => id));
    }
}
