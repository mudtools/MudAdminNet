using System.Diagnostics;

using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

using RuoYi.Gateway;

using Serilog;
using Serilog.Core;
using Serilog.Events;

var builder = WebApplication.CreateBuilder(args);

// —— 日志 ——
// TraceId 增强器与独立 error 文件 sink 与 Api 同构（observability-remediation-plan M3/M5）
// sink 与保留期由代码固定（仓库不含 Serilog 节），级别由 Logging:LogLevel 经 MEL 过滤器控制。
builder.Host.UseSerilog((context, services, cfg) => cfg
    .Enrich.FromLogContext()
    .Enrich.With<TraceIdEnricher>()
    .WriteTo.Console()
    .WriteTo.File("logs/gateway-.log", rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30)
    .WriteTo.File("logs/gateway-error-.log", restrictedToMinimumLevel: LogEventLevel.Error,
        rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30));

// —— 绞杀者分流网关（docs §3.1/§7.2）——
// 1) YARP 配置驱动：路由/集群由 Strangler 模块表动态生成，支持热更新
// 2) 前缀规则：按模块（/system/**、/demo/**、/auth/**）分流到 Java 或 .NET 集群
// 3) 回切开关：KillSwitch=true 一键全部回切 Java，无需改代码/重启
builder.Services.AddRuoYiGateway(builder.Configuration);

// —— 可观测内联装配（observability-remediation-plan M5）——
// 语义与 Api 的 AddRuoYiObservability 完全一致，但零 Infrastructure 项目引用：
// 绞杀者薄宿主独立部署，不拖入 FreeSql/Redis/Quartz 全栈。读同一 Observability 配置节
// （Enabled/ServiceName/ConsoleExporter/OtlpEndpoint + 环境变量回退）；YARP 转发经 HttpClient 埋点自动覆盖。
var observability = builder.Configuration.GetSection("Observability");
if (observability.GetValue("Enabled", true))
{
    var serviceName = observability["ServiceName"];
    if (string.IsNullOrWhiteSpace(serviceName))
    {
        serviceName = "ruoyi-gateway";
    }
    var consoleExporter = observability.GetValue("ConsoleExporter", false);
    var otlpEndpoint = observability["OtlpEndpoint"];
    if (string.IsNullOrWhiteSpace(otlpEndpoint))
    {
        otlpEndpoint = Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT");
    }

    builder.Services.AddOpenTelemetry()
        .ConfigureResource(resource => resource.AddService(serviceName))
        .WithTracing(tracing =>
        {
            tracing.AddSource("RuoYi.Net")
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation();
            if (consoleExporter)
            {
                tracing.AddConsoleExporter();
            }
            if (!string.IsNullOrWhiteSpace(otlpEndpoint))
            {
                tracing.AddOtlpExporter(o => o.Endpoint = new Uri(otlpEndpoint));
            }
        })
        .WithMetrics(metrics =>
        {
            metrics.AddMeter("RuoYi.Net")
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation();
            if (consoleExporter)
            {
                metrics.AddConsoleExporter();
            }
            if (!string.IsNullOrWhiteSpace(otlpEndpoint))
            {
                metrics.AddOtlpExporter(o => o.Endpoint = new Uri(otlpEndpoint));
            }
        });
}

var app = builder.Build();

// 切流生效值首行打印（P0）：仓库不再携带生效状态的 override 文件，
// 运维必须能一眼确认 KillSwitch 的真实值与来源（覆盖文件 vs 主配置）。
var strangler = app.Services.GetRequiredService<RuoYi.Gateway.IStranglerRouter>().Current;
StartupLog.StranglerInEffect(app.Logger, strangler.KillSwitch, strangler.KillSwitchSource, strangler.DotNetEnabled,
    strangler.JavaCluster, strangler.DotNetCluster);

// 请求日志追加 TraceId（同 Activity.Current；网关无登录态，不写 UserName）
app.UseSerilogRequestLogging(options => options.EnrichDiagnosticContext = (diagnostic, _) =>
{
    var traceId = Activity.Current?.TraceId;
    if (traceId is not null && traceId != default(ActivityTraceId))
    {
        diagnostic.Set("TraceId", traceId.Value.ToString());
    }
});
app.UseRuoYiGateway();

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "ruoyi-gateway" }));
app.MapGet("/gateway/strangler", (IStranglerRouter router) => Results.Ok(router.Current.ToReport()));

app.Run();

/// <summary>
/// 日志关联 TraceId（M3 等价实现）：薄宿主本地类型，不共享 Infrastructure。
/// 从 Activity.Current 取当前 trace 标识，非默认值时附加 TraceId 属性，trace 与日志由此可互查。
/// </summary>
internal sealed class TraceIdEnricher : ILogEventEnricher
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

/// <summary>启动期日志定义（顶层语句无法声明 partial 方法，故用独立静态类；[LoggerMessage] 源生成，零分配）。</summary>
internal static partial class StartupLog
{
    [LoggerMessage(Level = LogLevel.Information,
        Message = "绞杀者分流生效：KillSwitch={KillSwitch}（来源：{Source}），DotNetEnabled={DotNetEnabled}，Java={Java}，DotNet={DotNet}")]
    public static partial void StranglerInEffect(Microsoft.Extensions.Logging.ILogger logger, bool killSwitch, string source,
        bool dotNetEnabled, string java, string dotNet);
}