using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RuoYi.Api.Contracts.Auth;
using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Translation;
using RuoYi.Domain.Common;
using RuoYi.Domain.Demo;
using RuoYi.Domain.Shared;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Caching;
using RuoYi.Infrastructure.Identity;
using RuoYi.Infrastructure.Persistence;
using RuoYi.Infrastructure.Persistence.DataPermission;
using RuoYi.Infrastructure.Persistence.Repositories;
using RuoYi.Infrastructure.Persistence.UnitOfWork;
using RuoYi.Infrastructure.Serialization.Encryption;
using RuoYi.Infrastructure.Serialization.Translation;
using RuoYi.SharedKernel.Serialization.Attributes;
using StackExchange.Redis;

namespace RuoYi.Infrastructure;

/// <summary>
/// 基础设施装配入口（宿主 Program.cs 调用）。
/// 注册：FreeSql（多库/过滤器/AOP/加密字段）、Redis 端口、Identity Stores + BCrypt、Token 服务、
/// 数据权限、仓储/工作单元、翻译与加密。
/// 注意：认证管道（JwtBearer 事件）、MVC 过滤器、中间件与 JSON 管线属于表示层，由 Api 装配；
/// 本层只提供后端适配能力，不引用 ASP.NET Core MVC。
/// </summary>
public static class InfrastructureExtensions
{
    public static IServiceCollection AddRuoYiInfrastructure(this IServiceCollection services,
        IConfiguration configuration)
    {
        // 1) FreeSql 数据访问（延迟构建；postBuild 挂载加密字段 AOP）
        services.AddRuoYiFreeSql(
            o => configuration.GetSection("FreeSql").Bind(o),
            (fsql, sp) => EncryptFieldAop.Register(fsql, sp.GetRequiredService<IDataEncryptRouter>()));

        // 2) Redis：单一连接多路复用 + 三个语义端口（同一实例，避免多套连接/配置源）
        services.Configure<RedisOptions>(configuration.GetSection("Redis"));
        services.AddSingleton<IConnectionMultiplexer>(LazyConnection.Create(() =>
            ConnectionMultiplexer.Connect(
                configuration.GetSection("Redis").Get<RedisOptions>()?.Configuration
                ?? throw new InvalidOperationException("缺少 Redis:Configuration 配置"))));
        services.AddSingleton<RedisService>();
        services.AddSingleton<ICacheStore>(sp => sp.GetRequiredService<RedisService>());
        services.AddSingleton<IDistributedLock>(sp => sp.GetRequiredService<RedisService>());
        services.AddSingleton<IAtomicScript>(sp => sp.GetRequiredService<RedisService>());
        services.AddMemoryCache();

        // 3) 当前用户上下文（消费方注入 ICurrentUser；写入入口由宿主认证管道调用）
        services.AddSingleton<ICurrentUser, CurrentUserAccessor>();

        // 3.1) 请求来源信息（IP/浏览器/OS）：默认空实现，Web 宿主用 HttpClientInfoAccessor 覆盖
        services.TryAddSingleton<IClientInfo, Context.NullClientInfo>();

        // 4) Identity 凭证管理（自定义 Store 映射既有 sys_* 表；BCrypt 兼容存量哈希）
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

        services.AddScoped<IPasswordHasher<SysUser>, BcryptPasswordHasher>();
        services.AddScoped<IUserStore<SysUser>, SysUserStore>();

        // 5) JWT 令牌 + 会话
        services.Configure<JwtOptions>(configuration.GetSection("Jwt"));
        services.AddScoped<ITokenService, TokenService>();
        services.AddScoped<Microsoft.AspNetCore.Identity.UserManager<SysUser>>();

        // 6) 数据权限
        services.AddScoped<IDataScopeService, DataScopeService>();

        // 7) 持久化端口：会话（事务承载）+ 工作单元 + 按聚合仓储
        services.AddScoped<DbSession>();
        services.AddScoped<IUnitOfWork, FreeSqlUnitOfWork>();
        services.AddScoped<ITestDemoRepository, TestDemoRepository>();

        // 8) 序列化支撑：翻译服务（数据源）+ 字段加密
        services.Configure<EncryptionOptions>(configuration.GetSection("Encryption"));
        services.AddSingleton<ITranslationService, TranslationService>();
        services.AddKeyedSingleton<IDataEncryptService, AesDataEncryptService>(EncryptAlgorithm.Aes);
        services.AddKeyedSingleton<IDataEncryptService, Sm4DataEncryptService>(EncryptAlgorithm.Sm4);
        services.AddSingleton<IDataEncryptRouter, DataEncryptRouter>();

        // 9) 登录策略与用户装配
        services.Configure<AuthOptions>(configuration.GetSection("Auth"));
        services.AddScoped<ILoginUserBuilder, LoginUserBuilder>();
        services.AddScoped<IAuthStrategy, PasswordAuthStrategy>();

        return services;
    }
}
