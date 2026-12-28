using System.Reflection;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Monitoring;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Application.Tool.Ports;
using MudAdmin.Persistence.FreeSql.Dictionaries;
using MudAdmin.Persistence.FreeSql.Directories;
using MudAdmin.Persistence.FreeSql.Health;
using MudAdmin.Persistence.FreeSql.ReadModels.Ai;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.DataPermission;
using MudAdmin.Persistence.FreeSql.Persistence.Outbox;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.Persistence.ResourceAuthorization;
using MudAdmin.Persistence.FreeSql.Persistence.UnitOfWork;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.Persistence.FreeSql.ReadModels.Tool;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Persistence.FreeSql;

/// <summary>
/// FreeSql 适配器装配：连接/事务/发件箱/仓储/读模型/目录与字典读取。
/// 供组合根调用；宿主不直接引用本方法，除非需要替换单个适配器做测试。
/// </summary>
public static class PersistenceServiceCollectionExtensions
{
    public static IServiceCollection AddMudAdminPersistence(this IServiceCollection services,
        IConfiguration configuration,
        Assembly[]? moduleAssemblies = null,
        Action<IFreeSql, IServiceProvider>? postBuild = null)
    {
        // 配置唯一来源：IOptions<FreeSqlOptions>（FreeSqlHandle 构建实例时读取当前值），
        // 不在注册期再做一次 Bind 快照，否则安装向导写入配置后运行期仍用启动期连接串。
        services.Configure<FreeSqlOptions>(configuration.GetSection("FreeSql"));
        services.AddMudAdminFreeSql(postBuild: postBuild, moduleAssemblies: moduleAssemblies);

        // 发件箱中继：是否注册由 Outbox:Relay:Mode 唯一决定（Disabled 不注册，仅保留提交后立即派发）。
        // 未显式声明时按 Primary 处理，等价于旧共享布尔开启语义；宿主矩阵由配置与架构门禁核对。
        services.Configure<DomainEventOutboxOptions>(configuration.GetSection("Outbox"));
        if (ResolveOutboxRelayMode(configuration) != OutboxRelayMode.Disabled)
        {
            services.AddHostedService<DomainEventOutboxRelay>();
        }

        // 持久化端口：工作单元 + 唯一 id + 按聚合仓储
        services.AddScoped<MudAdmin.Api.Contracts.Persistence.IUnitOfWork, FreeSqlUnitOfWork>();
        services.AddSingleton<IIdGenerator, SnowflakeIdGenerator>();
        services.AddScoped<ISysConfigRepository, SysConfigRepository>();
        services.AddScoped<ISysDictTypeRepository, SysDictTypeRepository>();
        services.AddScoped<ISysDictDataRepository, SysDictDataRepository>();
        services.AddScoped<ISysDeptRepository, SysDeptRepository>();
        services.AddScoped<ISysPostRepository, SysPostRepository>();
        services.AddScoped<ISysRoleRepository, SysRoleRepository>();
        services.AddScoped<ISysMenuRepository, SysMenuRepository>();
        services.AddScoped<ISysUserRepository, SysUserRepository>();
        services.AddScoped<ISysNoticeRepository, SysNoticeRepository>();
        // 自定义定时任务定义（调度中心管理侧 + 执行端同步器共用同一份 sys_job 快照）
        services.AddScoped<ISysJobRepository, SysJobRepository>();
        services.AddScoped<ICustomJobDefinitionSource, Scheduling.CustomJobDefinitionSource>();
        services.AddScoped<ISysAiModelRepository, SysAiModelRepository>();
        // AI 额度：策略与绑定写走仓储，读模型（解析快照 + 管理端分页）统一落 ReadModels
        services.AddScoped<ISysAiQuotaPolicyRepository, SysAiQuotaPolicyRepository>();
        services.AddScoped<ISysAiQuotaAssignmentRepository, SysAiQuotaAssignmentRepository>();
        services.AddScoped<IAiQuotaStore, AiQuotaStore>();
        services.AddScoped<IAiModelCatalog, AiModelCatalog>();
        // AI 数据面（用量/偏好）随持久化：Ai 适配器不再依赖 FreeSql
        services.AddScoped<IAiUsageStore, AiUsageStore>();
        services.AddScoped<IAiUserPreferenceStore, AiUserPreferenceStore>();
        // AI 会话（服务端历史唯一真相）：轮次/会话读写都在持久化侧，Ai 适配器只依赖端口
        // 其依赖的上下文裁剪算法（IAiContextBudgetPlanner）是应用层纯算法，由 AddMudAdminApplication 注册
        services.AddScoped<IAiChatSessionStore, AiChatSessionStore>();
        // AI 工具授权：按角色读取白名单，默认拒绝
        services.AddScoped<IAiToolGrantProvider, AiToolGrantRepository>();
        // AI 工具动作（提议 + 确认两阶段写工具）：提案不写业务数据，确认后才执行
        services.AddScoped<IAiToolActionStore, AiToolActionStore>();
        // AI 自动运行记录：触发端幂等落行、运行端 CAS 领取/续租/回收
        services.AddScoped<IAiAgentRunStore, AiAgentRunStore>();
        // Push 运行态存储：状态迁移全部条件更新（CAS），单飞幂等与租约回收共用同一判据
        services.AddScoped<IAiPushTurnStore, AiPushTurnStore>();
        services.AddScoped<ISysBusinessAppRepository, SysBusinessAppRepository>();
        services.AddScoped<ISysBusinessAppReferenceReader, BusinessAppReferenceReader>();
        services.AddScoped<ISysMessageRepository, SysMessageRepository>();
        services.AddScoped<IUserDeviceStore, SysUserDeviceStore>();
        services.AddScoped<ISysLogRepository, SysLogRepository>();
        services.AddScoped<ISysClientRepository, SysClientRepository>();
        services.AddScoped<ISysOssRepository, SysOssRepository>();
        services.AddScoped<ISysOssConfigRepository, SysOssConfigRepository>();
        services.AddScoped<ISysSocialRepository, SysSocialRepository>();
        services.AddScoped<ISysBillRuleRepository, SysBillRuleRepository>();
        services.AddScoped<ISysBillRuleSequenceRepository, SysBillRuleSequenceRepository>();
        services.AddScoped<ISysSensitiveTermRuleRepository, SysSensitiveTermRuleRepository>();

        // 系统目录只读端口（跨模块读用户/角色/岗位/部门；工作流设计器办理人选择）
        services.AddScoped<RoleDirectory>();
        services.AddScoped<PostDirectory>();
        services.AddScoped<DeptDirectory>();
        services.AddScoped<UserDirectory>();
        services.AddScoped<ISystemDirectory, SystemDirectory>();
        services.AddScoped<IClientPolicyReader, ClientPolicyReader>();
        services.AddScoped<IClientPolicyCacheInvalidator, ClientPolicyReader>();
        // 登录账号数据端口（认证读取用户/第三方绑定/权限装配 + 登录审计回写）
        services.AddScoped<ILoginUserStore, LoginUserStore>();
        services.AddScoped<ITranslationLookupStore, TranslationLookupStore>();
        services.AddScoped<IMonitorCleanupStore, MonitorCleanupStore>();
        // 系统日志落库端口（操作/登录/调度）：Platform 消费者不再直写 sys_* 表
        services.AddScoped<IMonitorLogStore, MonitorLogStore>();
        // 当前请求的客户端域（admin/biz/app）：AI 智能体适用端过滤与执行校验的唯一来源
        services.AddScoped<ICurrentClientDomain, CurrentClientDomainAccessor>();
        services.AddScoped<MudAdmin.Application.Auth.Ports.IEntryAccessReader, EntryAccessReader>();

        // 代码生成数据访问
        services.AddScoped<IGenTableRepository, GenTableRepository>();
        services.AddScoped<IGenDbTableReader, GenDbTableReader>();

        // 读侧端口与写仓储分离：缓存回填/字典服务只读 VO，不触碰写仓储
        services.AddScoped<ISysDictDataReader, SysDictDataReader>();
        services.AddScoped<ISysDeptReader, SysDeptReader>();
        services.AddScoped<ISysPostReader, SysPostReader>();
        services.AddScoped<ISysUserReader, SysUserReader>();
        services.AddScoped<ISysMenuReader, SysMenuReader>();
        services.AddScoped<ISensitiveTermRuleReader, SensitiveTermRuleReader>();

        // 通用字典服务（缓存优先读路径；缓存写/失效由字典 CRUD 用例负责）
        services.AddScoped<IDictService, DictService>();

        // 字典变更通知（版本自增 + 广播，供在线端刷新内存缓存）
        services.AddScoped<IDictChangeNotifier, DictChangeNotifier>();

        // 数据权限
        services.AddScoped<IDataScopeService, DataScopeService>();

        // 资源级授权统一内核（sys_resource_grant）：模块通过 Contracts 端口使用
        services.AddScoped<IResourceGrantService, ResourceGrantService>();

        // 就绪探针：数据库可用性（解析包装见 LazyDatabaseHealthCheck——未配置连接时必须返回 503 而不是抛异常）
        services.AddHealthChecks().Add(new HealthCheckRegistration(
            "database",
            static provider => new LazyDatabaseHealthCheck(
                provider.GetRequiredService<IServiceScopeFactory>()),
            HealthStatus.Unhealthy,
            tags: ["ready"]));

        return services;
    }

    /// <summary>
    /// 解析中继角色：配置缺省时按 Primary（旧共享布尔开启语义），使未显式声明的宿主保持原有中继行为。
    /// </summary>
    internal static OutboxRelayMode ResolveOutboxRelayMode(IConfiguration configuration)
        => configuration.GetSection("Outbox:Relay:Mode").Get<OutboxRelayMode?>() ?? OutboxRelayMode.Primary;
}
