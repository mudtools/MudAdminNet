using FreeSql;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RuoYi.Api.Serialization;
using RuoYi.Application;
using RuoYi.Domain.System;
using RuoYi.Infrastructure;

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
        Assert.NotNull(sp.GetRequiredService<RuoYi.Api.Contracts.Caching.ICacheStore>());
        Assert.NotNull(sp.GetRequiredService<RuoYi.Api.Contracts.Caching.IDistributedLock>());
        Assert.NotNull(sp.GetRequiredService<RuoYi.Api.Contracts.Caching.IAtomicScript>());
        Assert.NotNull(sp.GetRequiredService<RuoYi.Api.Contracts.Context.ICurrentUser>());
        Assert.NotNull(sp.GetRequiredService<RuoYi.Api.Contracts.Security.IDataScopeService>());
        Assert.NotNull(sp.GetRequiredService<RuoYi.Api.Contracts.Auth.IAuthStrategy>());
        Assert.NotNull(sp.GetRequiredService<RuoYi.Application.Common.Ports.IUnitOfWork>());
        Assert.NotNull(sp.GetRequiredService<RuoYi.Application.Demo.Ports.ITestDemoRepository>());
        Assert.NotNull(sp.GetRequiredService<RuoYi.Api.Contracts.Security.IPasswordVerifier>());
        Assert.NotNull(sp.GetRequiredService<RuoYi.Api.Contracts.Context.IClientInfo>());
    }

    /// <summary>
    /// 读侧 Handler 位于 Infrastructure（方案 B）：验证 Mediator 源生成器确实扫描了引用程序集，
    /// 否则运行期 Send 会因未注册而失败。
    /// </summary>
    [Fact]
    public void 读侧查询处理器应在容器中可解析()
    {
        var app = BuildHost();
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;

        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<
            RuoYi.Application.Demo.GetTestDemoPageQuery,
            RuoYi.SharedKernel.Domain.PageResult<RuoYi.Api.Contracts.Dtos.TestDemoVo>>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<
            RuoYi.Application.Demo.GetTestDemoQuery,
            RuoYi.Api.Contracts.Dtos.TestDemoVo?>>());
        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<
            RuoYi.Application.Auth.GetUserInfoQuery,
            RuoYi.Api.Contracts.Dtos.UserInfoVo>>());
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
