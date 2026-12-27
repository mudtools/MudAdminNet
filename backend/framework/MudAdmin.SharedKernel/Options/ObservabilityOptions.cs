namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// 可观测配置（配置节 <c>Observability</c>）。
/// 默认开启：只注册 ActivitySource/Meter 与 ASP.NET Core/HTTP/Runtime 埋点，
/// 不产生任何导出开销；导出器（OTLP/Prometheus）由部署侧按需接入。
/// </summary>
public sealed class ObservabilityOptions
{
    /// <summary>环境变量来源键：未显式配置端点时的回退来源</summary>
    public const string OtlpEndpointEnvironmentVariable = "OTEL_EXPORTER_OTLP_ENDPOINT";

    /// <summary>配置节名</summary>
    public const string SectionName = "Observability";

    /// <summary>是否启用 OpenTelemetry（关闭时宿主不注册 TracerProvider/MeterProvider）</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>服务名（缺省用宿主传入的名称，如 mudadmin-api / mudadmin-jobworker）</summary>
    public string? ServiceName { get; set; }

    /// <summary>是否输出控制台导出（开发态排障用；生产应接 OTLP/Collector）</summary>
    public bool ConsoleExporter { get; set; }

    /// <summary>
    /// OTLP 导出端点（如 http://localhost:4317）。为空时回退环境变量 OTEL_EXPORTER_OTLP_ENDPOINT
    /// （Aspire AddProject 自动注入）；两者皆空则只采集不导出。
    /// </summary>
    public string? OtlpEndpoint { get; set; }

    /// <summary>
    /// 是否把 Serilog 日志经 OTLP 导出（复用同一 OTLP 端点）。默认关闭，避免日志量洪泛；
    /// 访问日志接入集中日志平台时置为 true。
    /// </summary>
    public bool LogsToOtlp { get; set; }

    /// <summary>
    /// OTLP 日志导出的最低级别（Serilog LogEventLevel 名称，如 Information/Warning），缺省 Information；
    /// 仅约束 OTLP 出口，不影响文件与控制台 sink。
    /// </summary>
    public string? LogsMinimumLevel { get; set; }

    /// <summary>解析生效的 OTLP 端点：显式配置 &gt; 环境变量 &gt; 空</summary>
    public string? ResolveOtlpEndpoint()
        => !string.IsNullOrWhiteSpace(OtlpEndpoint)
            ? OtlpEndpoint
            : Environment.GetEnvironmentVariable(OtlpEndpointEnvironmentVariable);

    /// <summary>
    /// 校验并解析生效的 OTLP 端点（注册期与启动校验共用同一逻辑）。
    /// 空白合法（只采集不导出）；非空必须是绝对 http/https URI，
    /// 失败时错误信息同时指明配置键与环境变量两个来源。
    /// </summary>
    public static bool TryParseOtlpEndpoint(string? resolved, out Uri? uri, out string? error)
    {
        uri = null;
        error = null;
        if (string.IsNullOrWhiteSpace(resolved))
        {
            return true;
        }

        if (!Uri.TryCreate(resolved, UriKind.Absolute, out var parsed)
            || (!string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            error = $"OTLP 端点非法：必须是绝对 http/https URI，当前值「{resolved}」。" +
                    $"请检查配置键 {SectionName}:OtlpEndpoint 或环境变量 {OtlpEndpointEnvironmentVariable}。";
            return false;
        }

        uri = parsed;
        return true;
    }
}
