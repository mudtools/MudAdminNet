using System.Reflection;

namespace MudAdmin.ArchTests;

/// <summary>
/// IServiceProvider 构造注入白名单门禁：服务定位只允许出现在动态键控解析、显式解环与托管引导三类场景。
/// 单例持根提供程序运行期解析作用域服务、工厂闭包把依赖藏出 ValidateOnBuild 视野，是 DI 治理的两大盲区，
/// 新增注入点必须先在白名单登记（写明理由），否则本测试红。
/// </summary>
public sealed class ServiceProviderInjectionArchitectureTests
{
    /// <summary>白名单按类型全名单列（嵌套类型用 +）。新增需要同时补一行说明理由的注释。</summary>
    private static readonly (string TypeName, string Reason)[] Whitelist =
    [
        ("MudAdmin.Persistence.FreeSql.Persistence.FreeSqlHandle", "构建期委托只解析单例 EncryptorManager"),
        ("MudAdmin.Caching.Redis.RedisConnectionReloader", "运行期从根容器解析 IEnumerable<IRedisReconnectHandler>，处理器集合强制单例"),
        ("MudAdmin.Platform.Scheduling.Management.AggregatingJobScheduler", "调用期经 SchedulerLocator 按名称解析键控 ISchedulerFactory"),
        ("MudAdmin.Platform.Scheduling.Management.SchedulerLocator", "跨调度器定位唯一入口：按名称解析键控 ISchedulerFactory 并探测任务归属"),
        ("MudAdmin.Platform.Scheduling.Hosting.ProfileSchedulerBootstrap", "托管单例启动引导，解析键控 ISchedulerFactory"),
        ("MudAdmin.Platform.Scheduling.Hosting.ManageOnlySchedulerLifecycle", "托管单例生命周期钩子，解析键控 ISchedulerFactory"),
        ("MudAdmin.Platform.Scheduling.Broadcast.MultiBroadcastSubscriptionService", "托管单例广播订阅，构造期创建 SchedulerLocator 解析键控 ISchedulerFactory"),
        ("MudAdmin.Persistence.FreeSql.Persistence.Inbox.IdempotentNotificationPublisher", "延迟解析作用域的 EventInbox/IUnitOfWork；生命周期绑定 Mediator Scoped，由宿主启动自检守护"),
        ("MudAdmin.Modules.AiKnowledge.Persistence.AiVectorStoreResolver", "按配置动态选择键控 IVectorStore provider"),
        ("MudAdmin.Modules.Workflow.WorkflowModule+DeferredSubProcessLauncher", "解环：构造期持有作用域提供程序，调用期解析 WorkflowSubProcessService"),
        ("MudAdmin.Modules.AiKnowledge.ReadModels.GetAiKnowledgeOpsStatusQueryHandler", "作用域 Handler 的白名单定位：按配置选键控 IVectorStore"),
        ("MudAdmin.Persistence.FreeSql.Persistence.Outbox.OutboxDispatcher", "Scoped 派发前检查本进程是否注册了该通知类型的消费者")
    ];

    private static readonly Assembly[] ProductionAssemblies =
    [
        typeof(MudAdmin.Caching.Redis.RedisConnectionReloader).Assembly,
        typeof(MudAdmin.Persistence.FreeSql.Persistence.FreeSqlHandle).Assembly,
        typeof(MudAdmin.Platform.Scheduling.Management.AggregatingJobScheduler).Assembly,
        typeof(MudAdmin.Ai.AiModelRegistry).Assembly,
        typeof(MudAdmin.Application.ApplicationExtensions).Assembly,
        typeof(MudAdmin.Documents.DocumentsServiceCollectionExtensions).Assembly,
        typeof(MudAdmin.Identity.IdentityServiceCollectionExtensions).Assembly,
        typeof(MudAdmin.Platform.PlatformServiceCollectionExtensions).Assembly,
        typeof(MudAdmin.Install.InstallExtensions).Assembly,
        typeof(MudAdmin.Seeding.StartupDataSynchronizer).Assembly,
        typeof(MudAdmin.Api.Composition.ApiCompositionExtensions).Assembly,
        typeof(MudAdmin.Modules.AiKnowledge.AiKnowledgeDocumentIntegrationExtensions).Assembly,
        typeof(MudAdmin.Modules.AiKnowledge.Jobs.AiKnowledgeJobsModule).Assembly,
        typeof(MudAdmin.Modules.Demo.DemoModule).Assembly,
        typeof(MudAdmin.Modules.DocumentLibrary.DocumentLibraryModule).Assembly,
        typeof(MudAdmin.Modules.Workflow.WorkflowModule).Assembly,
        typeof(MudAdmin.Modules.Workflow.Jobs.WorkflowJobsModule).Assembly,
        typeof(MudAdmin.Platform.Storage.StorageServiceCollectionExtensions).Assembly
    ];

    [Fact]
    public void IServiceProvider构造注入只应出现在白名单类型()
    {
        var whitelist = Whitelist.Select(static entry => entry.TypeName).ToHashSet(StringComparer.Ordinal);

        var offenders = ProductionAssemblies
            .SelectMany(static assembly => assembly.GetTypes())
            .Where(static type => type.IsClass && !type.IsAbstract)
            .Where(type => type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Any(static constructor => constructor.GetParameters()
                    .Any(static parameter => parameter.ParameterType == typeof(IServiceProvider))))
            // Mediator 源生成器会在各业务程序集内生成 Mediator.* 内部类型，其构造函数属第三方生成代码，不在治理范围
            .Select(type => type.FullName ?? type.Name)
            .Where(typeName => typeName.StartsWith("MudAdmin.", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .Where(typeName => !whitelist.Contains(typeName))
            .OrderBy(static typeName => typeName, StringComparer.Ordinal)
            .ToArray();

        Assert.True(offenders.Length == 0,
            "发现未登记的 IServiceProvider 构造注入；服务定位需有明确理由并加入白名单：" + Environment.NewLine
            + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void 白名单条目不得指向已删除或改名的类型()
    {
        var known = ProductionAssemblies
            .SelectMany(static assembly => assembly.GetTypes())
            .Select(type => type.FullName ?? type.Name)
            .Where(typeName => typeName.StartsWith("MudAdmin.", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);

        var stale = Whitelist
            .Select(static entry => entry.TypeName)
            .Where(typeName => !known.Contains(typeName))
            .OrderBy(static typeName => typeName, StringComparer.Ordinal)
            .ToArray();

        Assert.True(stale.Length == 0,
            "白名单存在失效条目（对应类型已不存在），请同步清理：" + Environment.NewLine
            + string.Join(Environment.NewLine, stale));
    }
}
