using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Seeding;

/// <summary>
/// 公网演示站点红线守卫（仅 Deployment:Profile=Demo 生效）：
/// 启动期断言共享账号的菜单授权是 InstallSeedData.DemoViewerMenuPerms 的子集，
/// 出现白名单外授权即拒绝启动（防止共享凭据越权访问治理/配置能力）。
/// 未安装或未导入演示数据时只记录日志并跳过。
/// </summary>
public sealed partial class DemoSiteGuardHostedService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<DemoSiteGuardHostedService> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var profile = configuration.GetValue<string>($"{DeploymentOptions.SectionName}:Profile");
        if (!string.Equals(profile, DeploymentOptions.DemoProfile, StringComparison.OrdinalIgnoreCase))
        {
            return Task.CompletedTask;
        }

        // 同步阻塞：异常必须从 StartAsync 传播出去才能阻断宿主启动（BackgroundService 的异步异常不可靠）；
        // IFreeSql 为 scoped，单例 HostedService 经根 provider 无法直接消费，需在启动瞬间自建作用域
        using var scope = scopeFactory.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        GuardAsync(fsql, cancellationToken).GetAwaiter().GetResult();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private async Task GuardAsync(IFreeSql fsql, CancellationToken cancellationToken)
    {
        var userExists = await fsql.Select<SysUser>()
            .Where(user => user.UserId == InstallSeedData.DemoAccountUserId)
            .AnyAsync(cancellationToken);
        if (!userExists)
        {
            Log.LogSkipped(logger);
            return;
        }

        var grantedMenuIds = await fsql.Select<SysRoleMenu>()
            .Where(roleMenu => roleMenu.RoleId == InstallSeedData.DemoViewerRoleId)
            .ToListAsync(roleMenu => roleMenu.MenuId, cancellationToken);
        var grantedPerms = (await fsql.Select<SysMenu>()
                .Where(menu => grantedMenuIds.Contains(menu.MenuId))
                .ToListAsync(menu => menu.Perms, cancellationToken))
            .Where(perms => !string.IsNullOrWhiteSpace(perms))
            .Select(perms => perms!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var whitelist = InstallSeedData.DemoViewerMenuPerms.ToHashSet(StringComparer.Ordinal);
        var extra = grantedPerms.Where(perms => !whitelist.Contains(perms)).ToList();
        if (extra.Count > 0)
        {
            throw new InvalidOperationException(
                $"公网演示站点红线被触发：共享账号存在白名单外授权（{string.Join("、", extra)}），已拒绝启动；" +
                "请在管理端收敛「演示管理员」角色授权或重新导入演示数据后重启。");
        }

        Log.LogPassed(logger, grantedMenuIds.Count);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "公网演示站点红线检查通过：共享账号 {GrantedCount} 项授权均在白名单内")]
        public static partial void LogPassed(ILogger logger, int grantedCount);

        [LoggerMessage(Level = LogLevel.Information,
            Message = "公网演示站点红线检查跳过：共享账号尚未创建（未导入演示数据）")]
        public static partial void LogSkipped(ILogger logger);
    }
}
