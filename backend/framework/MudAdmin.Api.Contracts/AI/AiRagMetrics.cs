using System.Diagnostics.Metrics;

using MudAdmin.SharedKernel.Diagnostics;

namespace MudAdmin.Api.Contracts.AI;

/// <summary>
/// 知识编译、导航检索与图谱新增可观测指标：统一登记在平台业务 Meter（<see cref="TelemetryNames.PlatformMeter"/>），
/// 随宿主 <c>AddMudAdminObservability</c> 全量订阅导出。命名与维度均为闭合集合，不带高基数标签。
/// </summary>
public static class AiRagMetrics
{
    private static readonly Meter Meter = new(TelemetryNames.PlatformMeter);

    /// <summary>知识编译单次执行耗时（ms，标签 result：compiled/reused/skipped/busy/failed）</summary>
    public static readonly Histogram<double> CompileDuration =
        Meter.CreateHistogram<double>("ai.rag.compile.duration", "ms", "知识编译单次执行耗时");

    /// <summary>知识编译执行结果次数（标签 result：compiled/reused/skipped/busy/failed）</summary>
    public static readonly Counter<long> CompileResultCount =
        Meter.CreateCounter<long>("ai.rag.compile.result", "{time}", "知识编译执行结果次数");

    /// <summary>结构导航工具调用次数（标签 tool/result）</summary>
    public static readonly Counter<long> NavigateCallCount =
        Meter.CreateCounter<long>("ai.rag.navigate.call", "{call}", "结构导航工具调用次数");

    /// <summary>图谱/本体工具调用次数（标签 tool/result）</summary>
    public static readonly Counter<long> GraphExploreCallCount =
        Meter.CreateCounter<long>("ai.rag.graph.explore", "{call}", "图谱/本体工具调用次数");

    /// <summary>候选判官结果（标签 head：local/remote/off；result：kept/dropped/skipped/degraded，degraded 附 reason）</summary>
    public static readonly Counter<long> JudgeResultCount =
        Meter.CreateCounter<long>("ai.retrieval.judge", "{result}", "候选相关性判定头结果");

    /// <summary>外置判定头失败次数（标签 reason：endpoint_missing/policy_blocked/timeout/http_<code>/parse_failed/error）</summary>
    public static readonly Counter<long> JudgeRemoteFailureCount =
        Meter.CreateCounter<long>("ai.retrieval.judge.remote_failure", "{time}",
            "外置判定头失败次数（按原因单独计数，与本地判官失败口径隔离）");

    /// <summary>智能体轮级中间件钩子派发次数（标签 hook/result）</summary>
    public static readonly Counter<long> MiddlewareHookCount =
        Meter.CreateCounter<long>("ai.agent.middleware.hook", "{hook}", "智能体轮级中间件钩子派发次数");

    /// <summary>动态工具挂载事件次数（标签 action：mount/unmount，tool）</summary>
    public static readonly Counter<long> DynamicToolMountCount =
        Meter.CreateCounter<long>("ai.tool.dynamic.mount", "{mount}", "动态工具检索挂载事件次数");

    /// <summary>Push 抢占次数（标签 mode：safe/immediate）</summary>
    public static readonly Counter<long> PushPreemptCount =
        Meter.CreateCounter<long>("ai.push.preempt", "{preempt}", "Push 抢占次数");

    /// <summary>Push 停止次数（标签 mode：safe/immediate，result）</summary>
    public static readonly Counter<long> PushStopCount =
        Meter.CreateCounter<long>("ai.push.stop", "{stop}", "Push 停止次数");

    /// <summary>记录一次知识编译耗时与结果</summary>
    public static void OnCompile(double elapsedMs, string result)
    {
        CompileDuration.Record(elapsedMs, new KeyValuePair<string, object?>("result", result));
        CompileResultCount.Add(1, new KeyValuePair<string, object?>("result", result));
    }

    /// <summary>记录一次结构导航工具调用（result：ok/not_compiled/forbidden/blocked/error）</summary>
    public static void OnNavigateCall(string tool, string result)
        => NavigateCallCount.Add(1,
            new KeyValuePair<string, object?>("tool", tool),
            new KeyValuePair<string, object?>("result", result));

    /// <summary>记录一次图谱/本体工具调用（result：ok/not_compiled/forbidden/blocked/error）</summary>
    public static void OnGraphExplore(string tool, string result)
        => GraphExploreCallCount.Add(1,
            new KeyValuePair<string, object?>("tool", tool),
            new KeyValuePair<string, object?>("result", result));

    /// <summary>
    /// 记录一次判定头结果（head：local/remote/off；result：kept/dropped/skipped/degraded；degraded 附 reason）。
    /// </summary>
    public static void OnJudge(long count, string result, string? reason = null,
        string head = AiDecisionHeadModes.Local)
    {
        if (reason is null)
        {
            JudgeResultCount.Add(count,
                new KeyValuePair<string, object?>("head", head),
                new KeyValuePair<string, object?>("result", result));
            return;
        }

        JudgeResultCount.Add(count,
            new KeyValuePair<string, object?>("head", head),
            new KeyValuePair<string, object?>("result", result),
            new KeyValuePair<string, object?>("reason", reason));
    }

    /// <summary>记录一次外置判定头失败（reason：endpoint_missing/policy_blocked/timeout/http_&lt;code&gt;/parse_failed/error）</summary>
    public static void OnJudgeRemoteFailure(string reason)
        => JudgeRemoteFailureCount.Add(1, new KeyValuePair<string, object?>("reason", reason));

    /// <summary>记录一次中间件钩子派发（result：ok/error；异常路径由管道统一记 error）</summary>
    public static void OnMiddlewareHook(string hook, string result)
        => MiddlewareHookCount.Add(1,
            new KeyValuePair<string, object?>("hook", hook),
            new KeyValuePair<string, object?>("result", result));

    /// <summary>记录一次动态工具挂载/卸载事件</summary>
    public static void OnDynamicToolMount(string action, string tool)
        => DynamicToolMountCount.Add(1,
            new KeyValuePair<string, object?>("action", action),
            new KeyValuePair<string, object?>("tool", tool));

    /// <summary>记录一次 Push 抢占（mode：safe/immediate）</summary>
    public static void OnPushPreempt(string mode)
        => PushPreemptCount.Add(1, new KeyValuePair<string, object?>("mode", mode));

    /// <summary>记录一次 Push 停止（mode：safe/immediate，result：accepted/rejected/duplicated）</summary>
    public static void OnPushStop(string mode, string result)
        => PushStopCount.Add(1,
            new KeyValuePair<string, object?>("mode", mode),
            new KeyValuePair<string, object?>("result", result));
}
