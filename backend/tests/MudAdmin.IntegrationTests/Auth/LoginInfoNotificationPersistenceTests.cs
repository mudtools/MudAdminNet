using FreeSql;

using Mediator;

using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using MudAdmin.Api.Composition;
using MudAdmin.Api.Contracts.Events;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;

namespace MudAdmin.IntegrationTests.Auth;

/// <summary>
/// 登录日志通知链路回归（离线 SQLite 临时库）：真实组合根发布 <see cref="LoginInfoEvent"/>，
/// 跨程序集处理器把记录写入 sys_login_info。
/// 事件定义在 Api.Contracts、处理器在 Platform，Mediator 3 源生成器不登记这种组合，
/// 组合根漏登记时发布静默短路——本用例钉住"发布即有行"，而不只是 DI 里能解析到处理器。
/// </summary>
[Trait("Category", "Component")]
public sealed class LoginInfoNotificationPersistenceTests : IAsyncLifetime
{
    private const string ProbeUserName = "probe-login-user";

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"mudadmin_logininfo_{Guid.NewGuid():N}.db");

    private WebApplication _app = null!;
    private IFreeSql _fsql = null!;

    public Task InitializeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FreeSql:Provider"] = "sqlite",
                ["FreeSql:ConnectionString"] = $"Data Source={_dbPath}",
                ["FreeSql:AutoSyncStructure"] = "true",
                ["Encryption:Enabled"] = "false",
                ["Message:Enabled"] = "false",
                ["Scheduling:UseAdoStore"] = "false",
                ["SchedulingAi:UseAdoStore"] = "false",
            })
            .Build();

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development"
        });
        builder.Logging.ClearProviders();
        // 单用例只发布一条通知，不需要全图构建期校验（组合根级校验见 HostCompositionDiTests）
        builder.Host.UseDefaultServiceProvider(o =>
        {
            o.ValidateOnBuild = false;
            o.ValidateScopes = false;
        });

        builder.Services.AddMudAdminApiComposition(configuration, builder.Environment);
        _app = builder.Build();
        _fsql = _app.Services.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        _fsql.CodeFirst.SyncStructure<SysLoginInfo>();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _app.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try
        {
            if (File.Exists(_dbPath))
            {
                File.Delete(_dbPath);
            }
        }
        catch (IOException)
        {
            // 临时库删除失败不影响用例结论
        }
    }

    [Fact]
    public async Task 登录事件发布后应写入登录日志表()
    {
        var mediator = _app.Services.GetRequiredService<IMediator>();
        var loginTime = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);
        var notification = new LoginInfoEvent(
            ProbeUserName,
            "mud-admin-2026",
            "pc",
            "203.0.113.7",
            null,
            "Chrome",
            "Windows",
            "0",
            "登录成功",
            loginTime);

        await mediator.Publish(notification);

        var rows = _fsql.Select<SysLoginInfo>().Where(x => x.UserName == ProbeUserName).ToList();
        var row = Assert.Single(rows);
        Assert.Equal("203.0.113.7", row.Ipaddr);
    }
}
