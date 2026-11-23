namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// 可观测配置（配置节 <c>Observability</c>，对应源 Spring Boot Admin / Micrometer 的能力位）。
/// 默认开启：只注册 ActivitySource/Meter 与 ASP.NET Core/HTTP/Runtime 埋点，
/// 不产生任何导出开销；导出器（OTLP/Prometheus）由部署侧按需接入。
/// </summary>
public sealed class ObservabilityOptions
{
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

    /// <summary>解析生效的 OTLP 端点：显式配置 &gt; 环境变量 &gt; 空</summary>
    public string? ResolveOtlpEndpoint()
        => !string.IsNullOrWhiteSpace(OtlpEndpoint)
            ? OtlpEndpoint
            : Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT");
}
