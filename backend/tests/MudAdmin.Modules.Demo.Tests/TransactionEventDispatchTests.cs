using System.Collections.Concurrent;

using FreeSql;

using Mediator;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using NSubstitute;

using MudAdmin.Application;
using MudAdmin.Domain.System;
using MudAdmin.Testing;
using MudAdmin.Platform.Storage;
using MudAdmin.Persistence.FreeSql.Persistence.Inbox;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.Persistence.FreeSql.Persistence.Outbox;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.Modules.Demo.Application;
using MudAdmin.Modules.Demo.Application.Ports;
using MudAdmin.Modules.Demo.Domain;
using MudAdmin.Modules.Demo.Dtos;


namespace MudAdmin.Modules.Demo.Tests;

/// <summary>
/// 领域事件派发端到端测试（docs/需求说明-01-系统基础设施.md，Sqlite 真库 + 真实 Mediator）：
/// 适配器提交后经真实 IPublisher 派发到具体消费者（TestDemoValueChangedNotificationHandler →
/// OperLogEvent → OperLogNotificationHandler 落 sys_oper_log），证明"静态类型 IDomainEvent
/// 的 Publish 按运行时类型命中消费者"与"消费者走默认连接读到已提交数据"两条链路；
/// 回滚路径不派发。此前各测试均以替身 IPublisher 验证，本用例补齐真实派发段。
/// </summary>
public sealed class TransactionEventDispatchTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_dispatch_{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IFreeSql _raw;

    public TransactionEventDispatchTests()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FreeSql:Provider"] = "sqlite",
                ["FreeSql:ConnectionString"] = $"Data Source={_dbPath}",
                // 开启加密 AOP（默认算法 AES，需 16 字节开发口令）：让聚合查询的未映射列真实经过
                // AuditDataReader，回归 EncryptorManager.ContextOf 的空属性防护
                ["Encryption:Enabled"] = "true",
                ["Encryption:Password"] = "0123456789abcdef"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        // 存储启动诊断需要宿主环境名（生产由宿主提供），缺失时 ValidateOnBuild 会拒绝装配
        services.AddSingleton(Substitute.For<IHostEnvironment>());
        // 发件箱中继订阅停机令牌（生产由 Generic Host 提供），缺失时 ValidateOnBuild 会拒绝装配
        services.AddSingleton(Substitute.For<IHostApplicationLifetime>());
        services.AddSingleton<DomainEventObservedProbe>();
        services.AddMudAdminApplication();
        services.AddMediator(o =>
        {
            o.ServiceLifetime = ServiceLifetime.Scoped;
            o.GenerateTypesAsInternal = false;
            // 与生产宿主一致：启用 Inbox 幂等发布器，验证真实 Mediator 分发链路
            o.NotificationPublisherType = typeof(IdempotentNotificationPublisher);
        });
        services.AddMudAdminTestWeb(configuration, [DemoModule.Assembly]);
// 对象存储独立装配（Platform.Storage）：与生产宿主同构，避免 OSS 端口缺席
services.AddMudAdminStorage(configuration);
        // 调度中心读模型与自定义任务命令依赖以下调度端口；本用例不涉及调度，用替身保持"纯 Mediator + FreeSql"的装配面
        services.AddSingleton(Substitute.For<MudAdmin.Api.Contracts.Scheduling.IJobScheduler>());
        services.AddSingleton(Substitute.For<MudAdmin.Api.Contracts.Scheduling.IInstanceRegistry>());
        services.AddSingleton(Substitute.For<MudAdmin.Api.Contracts.Scheduling.IJobExecutorRegistry>());
        services.AddSingleton(Substitute.For<MudAdmin.Api.Contracts.Scheduling.ICronScheduleValidator>());
        services.AddSingleton(Substitute.For<MudAdmin.Api.Contracts.Scheduling.ISchedulePlanExplainer>());
        services.AddMudAdminDemoModule();
        // 本用例用裸 ServiceCollection 自建提供者，没有 Generic Host 的停机令牌注册，ValidateOnBuild 需要显式补齐
        services.AddSingleton(Substitute.For<IHostApplicationLifetime>());

        _provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });
        _raw = _provider.GetRequiredKeyedService<IFreeSql>(
            MudAdmin.Persistence.FreeSql.Persistence.FreeSqlConfigurator.FreeSqlRawKey);
        // 探针表先于任何事务建好（DbFirst 语义；事务内 DDL 会锁 Sqlite 库）
        _raw.CodeFirst.SyncStructure<TestDemo>();
        _raw.CodeFirst.SyncStructure<SysOperLog>();
        _raw.CodeFirst.SyncStructure<DomainEventOutboxEntry>();
        _raw.CodeFirst.SyncStructure<EventInboxEntry>();
    }

    public void Dispose()
    {
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 值变更提交后应经真实消费者落操作日志()
    {
        using var scope = _provider.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();

        var id = await sender.Send(new AddTestDemoCommand(new TestDemoBo
        {
            TestKey = "dispatch", Value = "v1", OrderNum = 1
        }));
        var updated = await sender.Send(new UpdateTestDemoCommand(new TestDemoBo
        {
            Id = id, TestKey = "dispatch", Value = "v2", OrderNum = 1
        }));

        Assert.Equal(id, updated);
        // 业务写入已提交（独立连接可见）
        var row = await _raw.Select<TestDemo>().Where(a => a.Id == id).FirstAsync();
        Assert.Equal("v2", row!.Value);

        // 事件链落地：聚合 raise → 根提交后派发 → 模块消费者转集成事件 → 系统侧消费者落库
        var log = await _raw.Select<SysOperLog>()
            .Where(a => a.Method == nameof(TestDemoValueChangedEvent)).FirstAsync();
        Assert.NotNull(log);
        Assert.Equal("old=v1;new=v2", log!.OperParam);
        Assert.Equal("DOMAIN", log.RequestMethod);

        var observed = Assert.Single(_provider.GetRequiredService<DomainEventObservedProbe>().Items);
        Assert.Equal(nameof(TestDemoValueChangedEvent), observed.EventName);
        Assert.Equal("Demo.TestDemoValueChanged.v1", observed.EventType);
    }

    [Fact]
    public async Task 同一发件箱消息重复派发应只执行一次()
    {
        using var scope = _provider.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        var id = await sender.Send(new AddTestDemoCommand(new TestDemoBo
        {
            TestKey = "idem", Value = "v1", OrderNum = 1
        }));
        await sender.Send(new UpdateTestDemoCommand(new TestDemoBo
        {
            Id = id, TestKey = "idem", Value = "v2", OrderNum = 1
        }));

        var entry = await _raw.Select<DomainEventOutboxEntry>()
            .Where(a => a.EventType == "Demo.TestDemoValueChanged.v1")
            .OrderByDescending(a => a.Id)
            .FirstAsync();
        Assert.NotNull(entry);
        Assert.Equal(DomainEventOutboxEntry.Published, entry!.Status);

        var logCount = await _raw.Select<SysOperLog>().CountAsync();
        var inboxCount = await _raw.Select<EventInboxEntry>().CountAsync();
        Assert.Equal(1, inboxCount);

        // 模拟"已投递但标记前崩溃"：把行重置为待派发，再次经真实派发器投递
        await _raw.Update<DomainEventOutboxEntry>()
            .Set(a => a.Status, DomainEventOutboxEntry.Pending)
            .Set(a => a.LockOwner, (string?)null)
            .Set(a => a.LockedUntilUnixMs, (long?)null)
            .Where(a => a.Id == entry.Id)
            .ExecuteAffrowsAsync();

        var dispatcher = scope.ServiceProvider.GetRequiredService<OutboxDispatcher>();
        await dispatcher.DispatchAsync([entry.Id], CancellationToken.None);

        // Inbox 命中：消费者不再执行，日志与收件箱数量不变
        Assert.Equal(logCount, await _raw.Select<SysOperLog>().CountAsync());
        Assert.Equal(inboxCount, await _raw.Select<EventInboxEntry>().CountAsync());
        Assert.Equal(DomainEventOutboxEntry.Published,
            (await _raw.Select<DomainEventOutboxEntry>().Where(a => a.Id == entry.Id).FirstAsync())!.Status);
        Assert.Equal(2, _provider.GetRequiredService<DomainEventObservedProbe>().Items.Count);
    }

    [Fact]
    public async Task 回滚不应派发已登记事件()
    {
        using var scope = _provider.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        var id = await sender.Send(new AddTestDemoCommand(new TestDemoBo
        {
            TestKey = "rollback", Value = "v1", OrderNum = 1
        }));

        var uow = scope.ServiceProvider.GetRequiredService<MudAdmin.Api.Contracts.Persistence.IUnitOfWork>();
        var repository = scope.ServiceProvider.GetRequiredService<ITestDemoRepository>();
        await uow.BeginAsync();
        var entity = await repository.GetAsync(id);
        entity!.UpdateDetails(null, null, 1, "rollback", "v2", null);
        Assert.True(await repository.UpdateAsync(entity));
        Assert.Single(entity.DomainEvents);

        await uow.RollbackAsync();

        // 值变更未落地，事件未派发（真实 Mediator 下消费者无任何写入）
        var row = await _raw.Select<TestDemo>().Where(a => a.Id == id).FirstAsync();
        Assert.Equal("v1", row!.Value);
        Assert.Equal(0, await _raw.Select<SysOperLog>()
            .Where(a => a.Method == nameof(TestDemoValueChangedEvent)).CountAsync());
        Assert.Empty(_provider.GetRequiredService<DomainEventObservedProbe>().Items);
    }
}

public sealed class DomainEventObservedProbe
{
    public ConcurrentQueue<DomainEventObserved> Items { get; } = new();
}

[SkipInbox] // 观察链路断言不参与业务 Inbox 计数
public sealed class DomainEventObservedTestHandler(DomainEventObservedProbe probe)
    : INotificationHandler<DomainEventObserved>
{
    public ValueTask Handle(DomainEventObserved notification, CancellationToken cancellationToken)
    {
        probe.Items.Enqueue(notification);
        return ValueTask.CompletedTask;
    }
}