using FreeSql;
using FreeSql.DataAnnotations;

using Mediator;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using NSubstitute;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Application;
using MudAdmin.Persistence.FreeSql.Persistence.Inbox;
using MudAdmin.Platform.Storage;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.Testing;
using MudAdmin.Modules.Demo.Application;

namespace MudAdmin.Modules.Demo.Tests;

/// <summary>
/// 同一 Scoped UoW 并发占用守卫（docs/adr/0002-cqrs-layering-and-transaction.md 与 1.0 增补推进方案，真实 Mediator + 事务管道 + SQLite）：
/// - 同一 Scope 内并行发送两个事务命令（Task.WhenAll(ISender.Send(...)) 场景）时，
///   后到者被并发守卫拒绝（<see cref="ConcurrentUowUsageException"/>），先到者不受影响正常提交；
/// - 为并行分支创建独立 Scope 后并发发送互不干扰，各自提交落地。
/// </summary>
[Trait("Category", "Component")]
public sealed class UowConcurrencyTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_uowrace_{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IFreeSql _raw;

    public UowConcurrencyTests()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FreeSql:Provider"] = "sqlite",
                ["FreeSql:ConnectionString"] = $"Data Source={_dbPath}",
                ["Encryption:Enabled"] = "false"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton(Substitute.For<IHostEnvironment>());
        services.AddSingleton(Substitute.For<IHostApplicationLifetime>());
        services.AddSingleton<DomainEventObservedProbe>();
        services.AddMudAdminApplication();
        services.AddMediator(o =>
        {
            o.ServiceLifetime = ServiceLifetime.Scoped;
            o.GenerateTypesAsInternal = false;
            o.NotificationPublisherType = typeof(IdempotentNotificationPublisher);
        });
        services.AddMudAdminTestWeb(configuration);
        services.AddMudAdminStorage(configuration);
        services.AddSingleton(Substitute.For<MudAdmin.Api.Contracts.Scheduling.IJobScheduler>());
        services.AddSingleton(Substitute.For<MudAdmin.Api.Contracts.Scheduling.IInstanceRegistry>());
        services.AddSingleton(Substitute.For<MudAdmin.Api.Contracts.Scheduling.IJobExecutorRegistry>());
        services.AddSingleton(Substitute.For<MudAdmin.Api.Contracts.Scheduling.ICronScheduleValidator>());
        services.AddSingleton(Substitute.For<MudAdmin.Api.Contracts.Scheduling.ISchedulePlanExplainer>());
        services.AddMudAdminDemoModule();
        services.AddSingleton(Substitute.For<IHostApplicationLifetime>());

        _provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });
        _raw = _provider.GetRequiredKeyedService<IFreeSql>(
            MudAdmin.Persistence.FreeSql.Persistence.FreeSqlConfigurator.FreeSqlRawKey);
        _raw.CodeFirst.SyncStructure<UowProbeRow>();
    }

    public void Dispose()
    {
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    /// <summary>同 Scope 并发：一个逻辑流持有根事务期间，另一逻辑流的 Begin 必须立即被拒</summary>
    [Fact]
    public async Task 同一作用域并发发送应被并发守卫拒绝()
    {
        using var scope = _provider.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();

        var holder = Task.Run(async () =>
        {
            await sender.Send(new UowProbeCommand(1, Hold: true));
        });
        Assert.True(await UowProbeGate.Started.Task.WaitAsync(TimeSpan.FromSeconds(15)));

        Exception? conflict = null;
        try
        {
            await Task.Run(async () =>
            {
                await sender.Send(new UowProbeCommand(2, Hold: false));
            });
        }
        catch (Exception exception)
        {
            conflict = exception;
        }

        Assert.IsType<ConcurrentUowUsageException>(conflict);

        UowProbeGate.Release.TrySetResult(true);
        await holder;

        // 被拒命令未执行 Handler（无第二行）；持有命令正常提交
        Assert.NotNull(await _raw.Select<UowProbeRow>().Where(a => a.Id == 1).FirstAsync());
        Assert.Null(await _raw.Select<UowProbeRow>().Where(a => a.Id == 2).FirstAsync());
    }

    /// <summary>并行分支使用各自独立 Scope：并发提交互不污染</summary>
    [Fact]
    public async Task 不同作用域并发发送应各自提交()
    {
        var first = Task.Run(async () => await SendInNewScopeAsync(1));
        var second = Task.Run(async () => await SendInNewScopeAsync(2));

        await Task.WhenAll(first, second);

        Assert.Equal(2, await _raw.Select<UowProbeRow>().CountAsync());
    }

    private async Task SendInNewScopeAsync(long id)
    {
        using var scope = _provider.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        await sender.Send(new UowProbeCommand(id, Hold: false));
    }
}

/// <summary>并发守卫探针命令（真实管道事务边界；由 Mediator 源生成器注册处理器）</summary>
public sealed record UowProbeCommand(long Id, bool Hold) : ICommand<long>;

/// <summary>并发守卫探针处理器：持有时等待闸门，验证「后到逻辑流被拒时先到者仍占用中」</summary>
public sealed class UowProbeHandler(IFreeSql fsql)
    : ICommandHandler<UowProbeCommand, long>
{
    public async ValueTask<long> Handle(UowProbeCommand command, CancellationToken cancellationToken)
    {
        if (command.Hold)
        {
            UowProbeGate.Started.TrySetResult(true);
            await UowProbeGate.Release.Task;
        }

        fsql.Insert(new UowProbeRow { Id = command.Id, Name = "probe" }).ExecuteAffrows();
        return command.Id;
    }
}

/// <summary>
/// 确定性构造「第一个逻辑流持有事务、第二个并发进入」的时序闸门。
/// 静态状态仅服务本用例（测试工程关闭并行，见 xunit.runner.json），
/// 避免装配进每个 DI 容器后迫使其它冒烟夹具注册无关依赖。
/// </summary>
internal static class UowProbeGate
{
    public static TaskCompletionSource<bool> Started { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    public static TaskCompletionSource<bool> Release { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}

/// <summary>并发守卫测试专用探针实体（Sqlite 本地库；非领域实体，不参与映射门禁）</summary>
[Table(Name = "uow_probe")]
internal sealed class UowProbeRow
{
    [Column(IsPrimary = true)]
    public long Id { get; set; }

    public string? Name { get; set; }
}
