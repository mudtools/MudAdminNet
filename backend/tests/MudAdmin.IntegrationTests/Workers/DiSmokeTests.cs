using FreeSql;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using MudAdmin.AI;
using MudAdmin.Api.Serialization;
using MudAdmin.Application;
using MudAdmin.Domain.System;
using MudAdmin.Documents;
using MudAdmin.Api.Composition;
using MudAdmin.Platform.Storage;

using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Models;
using MudAdmin.AI.Tools;
namespace MudAdmin.IntegrationTests.Workers;

/// <summary>
/// 容器级冒烟：验证 DI 图可完整构建（无生命周期错配/缺失注册），
/// 并验证 FreeSql 实体映射（蛇形表名/列名 + 主键约定）在**不连库**的前提下可解析。
/// 不连接真实 MySQL/Redis —— 只为在 CI 中拦截装配回归。
/// </summary>
[Trait("Category", "Component")]
public class DiSmokeTests
{
    private static WebApplication BuildHost(out IServiceCollection services)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development"
        });
        builder.Logging.ClearProviders();

        // 核心冒烟刻意不装配模块：宿主的 AddMediator（Api 源生成器产物）含模块 Handler，
        // 其所需模块服务由模块装配扩展注册，模块图由 MudAdmin.Modules.Demo.Tests 自包含冒烟验证。
        // 此处关闭构建期全量校验，仅以核心服务的真实解析作断言（裁剪模块后本测试无需改动）。
        builder.Host.UseDefaultServiceProvider(o =>
        {
            o.ValidateOnBuild = false;
            o.ValidateScopes = false;
        });

        builder.Services.AddMudAdminApplication();
        builder.Services.AddMediator(o =>
        {
            o.ServiceLifetime = ServiceLifetime.Scoped;
            o.GenerateTypesAsInternal = false;
        });
        // 元数据冒烟不连库：连接串指向 SQLite 临时库（FreeSql 构建必须能拿到连接串，
        // 仓库 appsettings 按"首次安装向导写入"策略留空），但关闭自动同步，不产生任何 DDL；
        // 用例只解析 IFreeSql/实体元数据，不执行 SQL。
        var smokeDb = Path.Combine(Path.GetTempPath(), $"mudadmin_dismoke_{Guid.NewGuid():N}.db");
        builder.Configuration["FreeSql:Provider"] = "sqlite";
        builder.Configuration["FreeSql:ConnectionString"] = $"Data Source={smokeDb}";
        builder.Configuration["FreeSql:AutoSyncStructure"] = "false";
        builder.Configuration["Encryption:Enabled"] = "false";
        builder.Services.AddMudAdminInfrastructure(builder.Configuration);
        // 对象存储已从 AddMudAdminPlatform 迁出（Platform.Storage），本冒烟模拟 Web 宿主需显式装配
        builder.Services.AddMudAdminStorage(builder.Configuration);
        // 组合根按宿主能力拆分：本冒烟模拟 Web 宿主，显式装配文档与 AI
        builder.Services.AddMudAdminDocuments(builder.Configuration);
        builder.Services.AddMudAdminAi(builder.Configuration);
        builder.Services.AddMudAdminJson();
        builder.Services.AddControllers();

        services = builder.Services;
        return builder.Build();
    }

    [Fact]
    public void 应用应能完整构建服务容器()
    {
        var app = BuildHost(out _);
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;

        Assert.NotNull(sp.GetRequiredService<Mediator.IMediator>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Auth.ITokenService>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Caching.ICacheStore>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Translation.ITranslationService>());
        // 内置翻译类型：字典/用户账号/用户昵称/部门名称/OSS 地址
        Assert.Equal(5, sp.GetServices<MudAdmin.Api.Contracts.Translation.ITranslationProvider>().Count());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Caching.IDistributedLock>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Caching.IAtomicScript>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Context.ICurrentUser>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Security.IDataScopeService>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Auth.IAuthStrategy>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Persistence.IUnitOfWork>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Security.IPasswordVerifier>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Context.IClientInfo>());
        // Excel/PDF 导出与导入：导出（Scoped，依赖字典）/导入（Singleton）/文件名（展示时区）
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Documents.Excel.IExcelExporter>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Documents.Excel.IExcelImporter>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Documents.Pdf.IPdfExporter>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Documents.IExportNaming>());
        // 文档抽取与打印渲染门面（均为单例，内部协作者全部经容器解析）
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Documents.IDocumentTextExtractor>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Documents.Print.IDocumentRenderer>());
        // AI 模型注册表链路：运营层模型清单（sys_ai_model）+ 运行时解析 + 连通性测试
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Application.System.Ports.ISysAiModelRepository>());
        // 必须是真实注册表：组合根先注册了 NullAiModelRegistry 占位（非 Web 宿主兜底），
        // Web 宿主装配 AI 时若用 TryAdd 而非 Replace，端口会一直解析到空实现，
        // /ai/config 恒为 enabled=false，对话页显示「当前没有可用的 AI 模型」。
        Assert.IsType<AiModelRegistry>(
            sp.GetRequiredService<MudAdmin.Application.Ai.Ports.IAiModelRegistry>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Ai.IAiModelProbe>());
        Assert.IsType<McpServerProbe>(
            sp.GetRequiredService<MudAdmin.Application.Ai.Ports.IMcpServerProbe>());
        // 治理链路：用量归因（sys_ai_usage）与用户默认偏好（sys_ai_user_pref）
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Application.Ai.Ports.IAiUsageStore>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Application.Ai.Ports.IAiUserPreferenceStore>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Ai.IAiRuntimeInfoProvider>());
    }

    /// <summary>
    /// 裁剪演练 DI 形态（docs/需求说明-01-系统基础设施.md）：核心组合不调用模块装配扩展，
    /// 模块端口不得注册、模块写处理器不得可解析（标准端点服务可解析由上一用例断言）。
    /// 宿主生成器顺带注册的模块 Handler 描述符属预期——其构造依赖缺席的模块端口，运行期不可用；
    /// 模块完整图由 MudAdmin.Modules.Demo.Tests 自包含验证。不编译期引用模块类型，裁剪后本测试无需改动。
    /// </summary>
    [Fact]
    public void 核心组合不应注册模块服务()
    {
        var app = BuildHost(out var services);

        var modulePorts = services
            .Where(sd => sd.ServiceType.IsInterface
                         && sd.ServiceType.Namespace is not null
                         && sd.ServiceType.Namespace.StartsWith("MudAdmin.Modules.", StringComparison.Ordinal))
            .Select(sd => sd.ServiceType.FullName)
            .ToList();
        Assert.Empty(modulePorts);

        using var scope = app.Services.CreateScope();
        var moduleCommandHandlers = services
            .Where(sd => sd.ServiceType.Namespace is not null
                         && sd.ServiceType.Namespace.StartsWith("MudAdmin.Modules.", StringComparison.Ordinal)
                         && sd.ServiceType.GetInterfaces().Any(i => i.IsGenericType
                             && i.GetGenericTypeDefinition() == typeof(Mediator.ICommandHandler<,>)))
            .Select(sd => sd.ServiceType)
            .ToList();
        foreach (var handler in moduleCommandHandlers)
        {
            // 仅依赖宿主契约端口（如 IFreeSql + IFormSchemaGenerator）的 Handler 在本组合下可解析，
            // 属端口化后的预期；依赖缺席模块端口的 Handler 必须解析失败而非构造残缺实例。
            // 执行端端口兜底（Hosting Null）会让部分端口"可解析"，但其真实实现的深层依赖
            // （如 IDocumentFileStore → IOssProviderResolver）在本核心组合中仍缺席：
            // 解析抛 InvalidOperationException 与返回 null 同义，都按缺失处理。
            var constructor = handler.GetConstructors().Single();
            var hasMissingDependency = constructor.GetParameters()
                .Any(parameter =>
                {
                    try
                    {
                        return scope.ServiceProvider.GetService(parameter.ParameterType) is null;
                    }
                    catch (InvalidOperationException)
                    {
                        return true;
                    }
                });
            if (!hasMissingDependency)
            {
                continue;
            }
            Assert.ThrowsAny<InvalidOperationException>(() => scope.ServiceProvider.GetService(handler));
        }
    }

    /// <summary>
    /// 读侧 Handler 位于 Infrastructure（方案 B）：验证 Mediator 源生成器确实扫描了引用程序集，
    /// 否则运行期 Send 会因未注册而失败。
    /// </summary>
    [Fact]
    public void 读侧查询处理器应在容器中可解析()
    {
        var app = BuildHost(out _);
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;

        Assert.NotNull(sp.GetRequiredService<Mediator.IQueryHandler<
            MudAdmin.Application.Auth.GetUserInfoQuery,
            MudAdmin.Api.Contracts.Dtos.Auth.UserInfoVo>>());
    }

    /// <summary>
    /// 执行端（JobWorker）最小 AI 装配：索引期关键词/问题/元数据抽取跑在执行端，
    /// 配额预留端口必须在这里可解析，否则这些 LLM 调用会逃过配额。
    /// </summary>
    [Fact]
    public void 执行端最小装配应能解析索引期增强与配额端口()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Development"
        });
        builder.Logging.ClearProviders();
        builder.Host.UseDefaultServiceProvider(o =>
        {
            o.ValidateOnBuild = false;
            o.ValidateScopes = false;
        });
        builder.Configuration["FreeSql:Provider"] = "sqlite";
        builder.Configuration["FreeSql:ConnectionString"] =
            $"Data Source={Path.Combine(Path.GetTempPath(), $"mudadmin_worker_smoke_{Guid.NewGuid():N}.db")}";
        builder.Configuration["FreeSql:AutoSyncStructure"] = "false";
        builder.Configuration["Encryption:Enabled"] = "false";
        builder.Services.AddMudAdminApplication();
        builder.Services.AddMudAdminInfrastructure(builder.Configuration);
        builder.Services.AddMudAdminAiEmbedding(builder.Configuration);

        var app = builder.Build();
        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;

        Assert.NotNull(sp.GetRequiredService<MudAdmin.Application.Ai.Ports.IAiQuotaReserver>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Ai.IAiKnowledgeChunkEnhancer>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Ai.IAiMetadataExtractor>());
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Api.Contracts.Ai.IEmbeddingClient>());
        // Vision 档在索引期转录不可读页；执行端缺装配会整篇降级，必须可解析。
        Assert.NotNull(sp.GetRequiredService<MudAdmin.Application.Ai.Ports.IPdfPageVisionTranscriber>());
    }

    [Fact]
    public void FreeSql_实体映射应为蛇形表名并识别主键()
    {
        var app = BuildHost(out _);
        using var scope = app.Services.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();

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

    /// <summary>
    /// 事务环境 DI 形态（docs/需求说明-01-系统基础设施.md）：
    /// keyed 原始单例 + Scoped UnitOfWorkManager + 默认 Scoped IFreeSql 为 uowm.Orm 代理。
    /// </summary>
    [Fact]
    public void 事务环境应为键控原始单例加作用域代理()
    {
        var app = BuildHost(out var services);

        Assert.Contains(services, sd => !sd.IsKeyedService && sd.ServiceType == typeof(IFreeSql)
            && sd.Lifetime == ServiceLifetime.Scoped);
        Assert.Contains(services, sd => sd.IsKeyedService && sd.ServiceType == typeof(IFreeSql)
            && sd.Lifetime == ServiceLifetime.Singleton);
        Assert.Contains(services, sd => sd.ServiceType == typeof(UnitOfWorkManager)
            && sd.Lifetime == ServiceLifetime.Scoped);

        using var scope = app.Services.CreateScope();
        var fsql = scope.ServiceProvider.GetRequiredService<IFreeSql>();
        Assert.Equal("DbContextScopedFreeSql", fsql.GetType().Name);
        Assert.Same(scope.ServiceProvider.GetRequiredService<UnitOfWorkManager>().Orm, fsql);

        var raw = app.Services.GetRequiredKeyedService<IFreeSql>(
            MudAdmin.Persistence.FreeSql.Persistence.FreeSqlConfigurator.FreeSqlRawKey);
        Assert.NotSame(raw, fsql);
    }
}
