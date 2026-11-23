using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Application.Monitor;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Monitor;

/// <summary>
/// 服务节点运行信息 Handler（GET /monitor/server/info）：
/// 只读采集运行时/进程/CPU/磁盘；依赖健康复用宿主已注册的就绪探针（tag=ready），不新增检查项。
/// 任何采集项失败都只降级为缺失值，不阻断其余指标返回。
/// </summary>
public sealed partial class ServerInfoQueryHandler(
    HealthCheckService healthCheckService,
    TimeProvider timeProvider,
    ILogger<ServerInfoQueryHandler> logger) : IQueryHandler<GetServerInfoQuery, ServerInfoVo>
{
    /// <summary>依赖健康整体超时：探针各自 3s 超时，整体留出余量，避免监控页被慢依赖拖死</summary>
    private static readonly TimeSpan HealthCheckTimeout = TimeSpan.FromSeconds(8);

    public async ValueTask<ServerInfoVo> Handle(GetServerInfoQuery query, CancellationToken cancellationToken)
    {
        using var process = Process.GetCurrentProcess();
        var now = timeProvider.GetUtcNow();
        var startTime = TryRead(() => process.StartTime);
        var uptime = startTime is null
            ? TimeSpan.Zero
            : now - new DateTimeOffset(startTime.Value).ToUniversalTime();

        var processorCount = Environment.ProcessorCount;
        var totalProcessorSeconds = TryRead(() => process.TotalProcessorTime.TotalSeconds) ?? 0;

        return new ServerInfoVo
        {
            Runtime = new ServerRuntimeVo
            {
                MachineName = Environment.MachineName,
                FrameworkDescription = RuntimeInformation.FrameworkDescription,
                OsDescription = RuntimeInformation.OSDescription,
                OsArchitecture = RuntimeInformation.OSArchitecture.ToString(),
                ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
                TimeZone = TimeZoneInfo.Local.Id,
                UptimeSeconds = Math.Max(0, (long)uptime.TotalSeconds)
            },
            Process = new ServerProcessVo
            {
                WorkingSetBytes = TryRead(() => process.WorkingSet64) ?? 0,
                PrivateMemoryBytes = TryRead(() => process.PrivateMemorySize64) ?? 0,
                ManagedHeapBytes = GC.GetTotalMemory(forceFullCollection: false),
                ThreadCount = TryRead(() => process.Threads.Count) ?? 0,
                HandleCount = TryRead(() => process.HandleCount) ?? 0
            },
            Cpu = new ServerCpuVo
            {
                ProcessorCount = processorCount,
                TotalProcessorTimeSeconds = Math.Round(totalProcessorSeconds, 3),
                AverageUsagePercent = AverageCpuPercent(totalProcessorSeconds, uptime, processorCount)
            },
            Disks = ReadDisks(),
            Dependencies = await ReadDependenciesAsync(cancellationToken),
            CollectedAt = now
        };
    }

    /// <summary>部分进程指标在 Unix 上不受支持；单项失败降级为缺失值，不能阻断整页</summary>
    private static T? TryRead<T>(Func<T> read) where T : struct
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException or NotSupportedException
                                       or InvalidOperationException or Win32Exception)
        {
            return null;
        }
    }

    private static double AverageCpuPercent(double processorSeconds, TimeSpan uptime, int processorCount)
    {
        if (uptime.TotalSeconds <= 0 || processorCount <= 0)
        {
            return 0;
        }
        var percent = processorSeconds / uptime.TotalSeconds / processorCount * 100;
        return Math.Round(Math.Clamp(percent, 0, 100), 1);
    }

    private static List<ServerDiskVo> ReadDisks()
    {
        var disks = new List<ServerDiskVo>();
        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch (IOException)
        {
            return disks;
        }
        catch (UnauthorizedAccessException)
        {
            return disks;
        }

        foreach (var drive in drives)
        {
            try
            {
                if (!drive.IsReady || drive.TotalSize <= 0)
                {
                    continue;
                }

                var used = drive.TotalSize - drive.AvailableFreeSpace;
                disks.Add(new ServerDiskVo
                {
                    Name = drive.Name,
                    DriveType = drive.DriveType.ToString(),
                    Format = drive.DriveFormat,
                    TotalBytes = drive.TotalSize,
                    FreeBytes = drive.AvailableFreeSpace,
                    UsedPercent = Math.Round(used * 100d / drive.TotalSize, 1)
                });
            }
            catch (IOException)
            {
                // 挂载点被卸载或不可读：跳过该磁盘，不影响其它指标
            }
            catch (UnauthorizedAccessException)
            {
                // 无权限读取的挂载点：跳过
            }
        }
        return disks;
    }

    private async Task<List<ServerDependencyVo>> ReadDependenciesAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(HealthCheckTimeout);
        try
        {
            var report = await healthCheckService.CheckHealthAsync(
                registration => registration.Tags.Contains("ready"), timeout.Token);

            return report.Entries
                .Select(entry => new ServerDependencyVo
                {
                    Name = entry.Key,
                    Status = entry.Value.Status.ToString(),
                    Description = entry.Value.Description
                                  ?? (entry.Value.Exception is null ? null : "检查失败，详见服务端日志"),
                    DurationMs = (long)entry.Value.Duration.TotalMilliseconds
                })
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Log.LogHealthCheckTimeout(logger, HealthCheckTimeout);
            return
            [
                new ServerDependencyVo
                {
                    Name = "health-check",
                    Status = "Timeout",
                    Description = $"依赖健康检查超过 {HealthCheckTimeout.TotalSeconds:0} 秒未完成"
                }
            ];
        }
        catch (Exception ex)
        {
            Log.LogHealthCheckFailed(logger, ex);
            return
            [
                new ServerDependencyVo
                {
                    Name = "health-check",
                    Status = "Unknown",
                    Description = "健康检查执行失败，详见服务端日志"
                }
            ];
        }
    }


    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "依赖健康检查超过 {Timeout} 秒未完成，监控页降级展示")]
        public static partial void LogHealthCheckTimeout(ILogger logger, TimeSpan timeout);

        [LoggerMessage(Level = LogLevel.Warning, Message = "依赖健康检查执行异常，监控页降级展示")]
        public static partial void LogHealthCheckFailed(ILogger logger, Exception exception);
    }
}
