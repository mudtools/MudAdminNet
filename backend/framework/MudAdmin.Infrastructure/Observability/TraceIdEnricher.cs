using System.Diagnostics;

using Serilog.Core;
using Serilog.Events;

namespace MudAdmin.Infrastructure.Observability;

/// <summary>
/// 日志关联 TraceId（observability-remediation-plan M3）：从 Activity.Current 取当前 trace 标识，
/// 非默认值时附加 TraceId 属性。OTel 埋点与 Serilog 共享 Activity.Current，trace 与日志由此可互查；
/// 覆盖请求日志之外的全部日志事件（中间件/Handler/调度）。
/// </summary>
public sealed class TraceIdEnricher : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        var traceId = Activity.Current?.TraceId;
        if (traceId is null || traceId == default(ActivityTraceId))
        {
            return;
        }

        logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("TraceId", traceId.Value.ToString()));
    }
}