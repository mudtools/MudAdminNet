using FreeSql;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RuoYi.Application;
using RuoYi.Domain.System;
using RuoYi.Infrastructure;
using RuoYi.Infrastructure.Serialization;

namespace RuoYi.IntegrationTests;

/// <summary>
/// WP0.2/WP0.3 容器级冒烟：验证 DI 图可完整构建（无生命周期错配/缺失注册），
/// 并验证 FreeSql 实体映射（蛇形表名/列名 + 主键约定）在**不连库**的前提下可解析。
/// 不连接真实 MySQL/Redis —— 只为在 CI 中拦截装配回归。
/// </summary>
public class DiSmokeTests
{
    private static WebApplication BuildHost()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development"
        });
        builder.Logging.ClearProviders();

        builder.Services.AddRuoYiApplication();
        builder.Services.AddMediator(o =>
        {
            o.ServiceLifetime = ServiceLifetime.Scoped;
            o.GenerateTypesAsInternal = false;
        });
        builder.Services.AddRuoYiInfrastructure(builder.Configuration);
        builder.Services.AddRuoYiJson();
        builder.Services.AddControllers();

        return builder.Build();
    }

    [Fact]
    public void 应用应能完整构建服务容器()
    {
        var app = BuildHost();
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;

        Assert.NotNull(sp.GetRequiredService<Mediator.IMediator>());
        Assert.NotNull(sp.GetRequiredService<RuoYi.Api.Contracts.Auth.ITokenService>());
        Assert.NotNull(sp.GetRequiredService<RuoYi.Api.Contracts.Caching.IRedisService>());
        Assert.NotNull(sp.GetRequiredService<RuoYi.Domain.Shared.IDataScopeService>());
        Assert.NotNull(sp.GetRequiredService<RuoYi.Api.Contracts.Auth.IAuthStrategy>());
    }

    [Fact]
    public void FreeSql_实体映射应为蛇形表名并识别主键()
    {
        var app = BuildHost();
        var fsql = app.Services.GetRequiredService<IFreeSql>();

        // 表名：SysUser → sys_user（PascalCaseToUnderscoreWithLower）
        var select = fsql.Select<SysUser>().Limit(1);
        var sql = select.ToSql();
        Assert.Contains("sys_user", sql, StringComparison.OrdinalIgnoreCase);

        // 主键约定：SysUser 主键为 UserId（首个 *Id），由 Aop.ConfigEntityProperty 注入
        var table = fsql.CodeFirst.GetTableByEntity(typeof(SysUser));
        Assert.NotNull(table);
        Assert.NotEmpty(table!.Primarys);
        Assert.Contains(table.Primarys, k => k.CsName.Equals("UserId", StringComparison.OrdinalIgnoreCase));

        // 列名蛇形：NickName → nick_name
        Assert.Contains("nick_name", sql, StringComparison.OrdinalIgnoreCase);
    }
}
