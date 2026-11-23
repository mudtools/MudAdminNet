using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 后端服务信息 Handler（GET /system/about）：
/// 只读采集产品标识、版本、宿主运行时与关键组件版本，不触碰数据库。
/// 任何采集项失败都只降级为缺失值，不能阻断整页（与 /monitor/server/info 的降级约定一致）。
/// </summary>
public sealed class AboutInfoQueryHandler(TimeProvider timeProvider)
    : IQueryHandler<GetAboutInfoQuery, AboutInfoVo>
{
    /// <summary>关于页展示的后端关键组件（程序集名 → 显示名）</summary>
    private static readonly (string AssemblyName, string DisplayName)[] TrackedComponents =
    [
        ("FreeSql", "FreeSql"),
        ("Mediator", "Mediator"),
        ("Quartz", "Quartz.NET"),
        ("Serilog", "Serilog"),
        ("StackExchange.Redis", "StackExchange.Redis"),
        ("Microsoft.Agents.AI", "Microsoft Agent Framework")
    ];

    /// <summary>组件版本与进程无关，进程内只采集一次（Assembly.Load 也有加载开销）</summary>
    private static readonly Lazy<IReadOnlyList<AboutComponentVo>> Components = new(ReadComponents);

    public ValueTask<AboutInfoVo> Handle(GetAboutInfoQuery query, CancellationToken cancellationToken)
    {
        var entryAssembly = Assembly.GetEntryAssembly();
        var now = timeProvider.GetUtcNow();
        var startedAt = TryReadStartedAt();
        var uptime = startedAt is null ? TimeSpan.Zero : now - startedAt.Value;

        return ValueTask.FromResult(new AboutInfoVo
        {
            Product = entryAssembly?.GetCustomAttribute<AssemblyProductAttribute>()?.Product
                      ?? entryAssembly?.GetName().Name,
            Version = NormalizeVersion(
                entryAssembly?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? entryAssembly?.GetName().Version?.ToString()),
            Environment = query.EnvironmentName,
            MachineName = Environment.MachineName,
            FrameworkDescription = RuntimeInformation.FrameworkDescription,
            OsDescription = RuntimeInformation.OSDescription,
            OsArchitecture = RuntimeInformation.OSArchitecture.ToString(),
            ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
            TimeZone = TimeZoneInfo.Local.Id,
            StartedAt = startedAt,
            UptimeSeconds = Math.Max(0, (long)uptime.TotalSeconds),
            ServerTime = now,
            Components = Components.Value
        });
    }

    /// <summary>部分平台不支持读取进程启动时间（Unix 某些受限环境），失败降级为空值</summary>
    private static DateTimeOffset? TryReadStartedAt()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            return new DateTimeOffset(process.StartTime).ToUniversalTime();
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException
                                       or PlatformNotSupportedException or Win32Exception)
        {
            return null;
        }
    }

    /// <summary>去掉追加在信息版本后的源码提交号（1.0.0+abc123 → 1.0.0）</summary>
    private static string? NormalizeVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return null;
        }

        var index = version.IndexOf('+', StringComparison.Ordinal);
        return index > 0 ? version[..index] : version;
    }

    private static IReadOnlyList<AboutComponentVo> ReadComponents()
    {
        var components = new List<AboutComponentVo>();
        foreach (var (assemblyName, displayName) in TrackedComponents)
        {
            var version = TryReadAssemblyVersion(assemblyName);
            if (version is not null)
            {
                components.Add(new AboutComponentVo { Name = displayName, Version = version });
            }
        }

        return components;
    }

    /// <summary>按程序集名取版本；未随应用发布的组件（裁剪部署）静默跳过</summary>
    private static string? TryReadAssemblyVersion(string assemblyName)
    {
        try
        {
            var assembly = Assembly.Load(new AssemblyName(assemblyName));
            return FormatVersion(assembly.GetName().Version);
        }
        catch (Exception ex) when (ex is FileNotFoundException or FileLoadException
                                       or BadImageFormatException or ArgumentException)
        {
            return null;
        }
    }

    private static string? FormatVersion(Version? version)
    {
        if (version is null)
        {
            return null;
        }

        if (version.Build < 0)
        {
            return $"{version.Major}.{version.Minor}";
        }

        return version.Revision > 0
            ? $"{version.Major}.{version.Minor}.{version.Build}.{version.Revision}"
            : $"{version.Major}.{version.Minor}.{version.Build}";
    }
}
