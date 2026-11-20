namespace RuoYi.SharedKernel.Options;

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

    /// <summary>服务名（缺省用宿主传入的名称，如 ruoyi-api / ruoyi-jobworker）</summary>
    public string? ServiceName { get; set; }

    /// <summary>是否输出控制台导出（开发态排障用；生产应接 OTLP/Collector）</summary>
    public bool ConsoleExporter { get; set; }
}
