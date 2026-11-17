using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RuoYi.Api.Contracts.Auth;
using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Context;
using RuoYi.Domain.Common;
using RuoYi.Domain.Shared;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Caching;
using RuoYi.Infrastructure.Identity;
using RuoYi.Infrastructure.Persistence;
using RuoYi.Infrastructure.Persistence.DataPermission;
using RuoYi.SharedKernel.Serialization.Attributes;
using RuoYi.Infrastructure.Serialization.Encryption;
using RuoYi.Infrastructure.Serialization.Translation;
using StackExchange.Redis;

namespace RuoYi.Infrastructure;

/// <summary>
/// 基础设施装配入口（宿主 Program.cs 调用）。
/// 注册：FreeSql（多库/过滤器/AOP/加密字段）、Redis、Identity Stores + BCrypt、Token 服务、数据权限服务、仓储、序列化管线、翻译、加密。
/// </summary>
public static class InfrastructureExtensions
{
    public static IServiceCollection AddRuoYiInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // 1) FreeSql 数据访问（延迟构建；postBuild 挂载加密字段 AOP，见 Serialization/Encryption）
        services.AddRuoYiFreeSql(
            o => configuration.GetSection("FreeSql").Bind(o),
            (fsql, sp) => EncryptFieldAop.Register(fsql, sp.GetRequiredService<IDataEncryptRouter>()));

        // 2) Redis + 缓存服务
        services.Configure<RedisOptions>(configuration.GetSection("Redis"));
        // Lazy：连接在首次使用时建立，避免启动/容器构建阶段硬连 Redis 导致不可用
        services.AddSingleton<IConnectionMultiplexer>(LazyConnection.Create(() =>
            ConnectionMultiplexer.Connect(
                configuration.GetSection("Redis").Get<RedisOptions>()?.Configuration
                ?? throw new InvalidOperationException("缺少 Redis:Configuration 配置"))));
        services.AddSingleton<IRedisService, RedisService>();
        services.AddMemoryCache();

        // 3) Identity 凭证管理（自定义 Store 映射既有 sys_* 表，不建 AspNet* 表；BCrypt 兼容存量哈希）
        services.AddIdentityCore<SysUser>(options =>
            {
                options.User.AllowedUserNameCharacters = "";
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequireUppercase = false;
                options.Password.RequiredLength = 0;
            })
            .AddUserStore<SysUserStore>();

        // 覆盖默认 PBKDF2 → BCrypt（jBCrypt 兼容，docs §5.1/R2）
        services.AddScoped<IPasswordHasher<SysUser>, BcryptPasswordHasher>();
        services.AddScoped<IUserStore<SysUser>, SysUserStore>();

        // 4) JWT 令牌 + Redis 会话
        services.Configure<JwtOptions>(configuration.GetSection("Jwt"));
        services.AddScoped<ITokenService, TokenService>();
        services.AddScoped<Microsoft.AspNetCore.Identity.UserManager<SysUser>>();

        // 5) 数据权限
        services.AddScoped<IDataScopeService, DataScopeService>();

        // 6) 仓储
        services.AddScoped(typeof(IRepository<>), typeof(FreeSqlRepository<>));

        // 7) 序列化管线：翻译（词典/用户/部门/OSS）+ 字段加密（keyed 算法）
        services.Configure<EncryptionOptions>(configuration.GetSection("Encryption"));
        services.AddSingleton<ITranslationService, TranslationService>();
        services.AddKeyedSingleton<IDataEncryptService, AesDataEncryptService>(EncryptAlgorithm.Aes);
        services.AddKeyedSingleton<IDataEncryptService, Sm4DataEncryptService>(EncryptAlgorithm.Sm4);
        services.AddSingleton<IDataEncryptRouter, DataEncryptRouter>();

        // 8) 认证鉴权（JWT + Redis 会话双重校验 / Query token / clientid 一致性）
        services.AddRuoYiAuthentication(configuration);

        // 9) 登录策略与用户装配（源 IAuthStrategy 策略模式；grantType 路由在 AuthAppService）
        services.Configure<AuthOptions>(configuration.GetSection("Auth"));
        services.AddScoped<ILoginUserBuilder, LoginUserBuilder>();
        services.AddScoped<IAuthStrategy, PasswordAuthStrategy>();

        return services;
    }

    /// <summary>
    /// Web 管道装配（顺序对齐源端 16 级管道，docs §3.4）：
    /// Routing → Authentication → Authorization → CurrentUserScope（翻译/上下文清理）→ Endpoints。
    /// </summary>
    public static WebApplication UseRuoYiInfrastructure(this WebApplication app)
    {
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRuoYiCurrentUserScope();
        return app;
    }
}