namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// 跨域配置（对应源 ResourcesConfig#corsFilter，docs/需求说明-01-系统基础设施.md 第 4 级）。
/// 默认安全值：不反射任意来源、不允许携带凭证；本地开发由 appsettings.Development.json 显式放开。
/// 注意：<see cref="AllowAnyOrigin"/>=true 时 <see cref="AllowedOrigins"/> 完全失效（等价反射任意 Origin）。
/// </summary>
public sealed class CorsOptions
{
    /// <summary>配置节名</summary>
    public const string SectionName = "Cors";

    /// <summary>策略名（UseCors 与源端 default 对齐）</summary>
    public const string PolicyName = "default";

    /// <summary>是否启用跨域（关闭时不注册策略中间件）</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>是否允许任意来源（等价反射任意 Origin；仅本地开发建议开启）</summary>
    public bool AllowAnyOrigin { get; set; }

    /// <summary>显式允许的来源（<see cref="AllowAnyOrigin"/>=false 时生效）</summary>
    public string[] AllowedOrigins { get; set; } = [];

    /// <summary>是否允许携带凭证（Cookie/Authorization）</summary>
    public bool AllowCredentials { get; set; }

    /// <summary>允许的请求头（空 = 任意）</summary>
    public string[] AllowedHeaders { get; set; } = [];

    /// <summary>允许的 HTTP 方法（空 = 任意）</summary>
    public string[] AllowedMethods { get; set; } = [];

    /// <summary>暴露给浏览器的响应头（源端 exposeHeaders）</summary>
    public string[] ExposedHeaders { get; set; } = [];

    /// <summary>预检结果缓存时长（秒）</summary>
    public int MaxAgeSeconds { get; set; } = 1800;
}
