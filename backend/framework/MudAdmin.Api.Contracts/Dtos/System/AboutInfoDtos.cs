namespace MudAdmin.Api.Contracts.Dtos.System;

/// <summary>
/// 后端服务信息（GET /system/about）：供管理端「关于」页与前端信息并排展示。
/// 只返回产品标识、版本、宿主运行时与关键组件版本，不含连接串、安装路径等部署敏感信息；
/// 进程/CPU/磁盘/依赖健康等运行指标仍由 /monitor/server/info（权限 monitor:admin:list）提供。
/// </summary>
public sealed class AboutInfoVo
{
    /// <summary>产品标识（程序集 Product，如 MudAdmin.net）</summary>
    public string? Product { get; set; }

    /// <summary>服务版本（程序集信息版本）</summary>
    public string? Version { get; set; }

    /// <summary>运行环境（Development/Production/...）</summary>
    public string? Environment { get; set; }

    /// <summary>主机名</summary>
    public string? MachineName { get; set; }

    /// <summary>.NET 运行时描述</summary>
    public string? FrameworkDescription { get; set; }

    /// <summary>操作系统描述</summary>
    public string? OsDescription { get; set; }

    /// <summary>操作系统架构</summary>
    public string? OsArchitecture { get; set; }

    /// <summary>进程架构</summary>
    public string? ProcessArchitecture { get; set; }

    /// <summary>时区标识</summary>
    public string? TimeZone { get; set; }

    /// <summary>进程启动时间（UTC；平台不支持时为空）</summary>
    public DateTimeOffset? StartedAt { get; set; }

    /// <summary>进程已运行秒数</summary>
    public long UptimeSeconds { get; set; }

    /// <summary>服务器当前时间（UTC）</summary>
    public DateTimeOffset ServerTime { get; set; }

    /// <summary>后端关键组件版本（按程序集版本采集，未加载的组件不返回）</summary>
    public IReadOnlyList<AboutComponentVo> Components { get; set; } = [];
}

/// <summary>后端关键组件（名称 + 版本 + 职责说明）</summary>
public sealed class AboutComponentVo
{
    /// <summary>组件显示名（平台模块或第三方包名）</summary>
    public string? Name { get; set; }

    /// <summary>组件版本（程序集版本，去掉末尾的 .0 修订号）</summary>
    public string? Version { get; set; }

    /// <summary>组件职责说明（如「认证与授权：JWT + BCrypt」），用于区分同类能力模块</summary>
    public string? Description { get; set; }
}
