using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using MudAdmin.AI.Memory;
using MudAdmin.AI.Runtime;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests.AI.Memory;

/// <summary>
/// 记忆向量同步器：后台异步 upsert/删除、开关门控与独立作用域解析。
/// </summary>
public sealed class AiMemoryVectorSynchronizerTests
{
    private const long UserId = 9;

    private static (IServiceProvider Provider, IAiMemoryVectorStore Backend) Build(bool vectorEnabled)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.Configure<AiOptions>(options => options.Memory.VectorEnabled = vectorEnabled);
        var backend = Substitute.For<IAiMemoryVectorStore>();
        backend.EnsureCollectionAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        services.AddScoped(_ => backend);
        services.AddSingleton<IScopedPortResolver, ServiceScopePortResolver>();
        services.AddSingleton<IAiMemoryVectorSync, AiMemoryVectorSynchronizer>();
        var provider = services.BuildServiceProvider();
        return (provider, backend);
    }

    private static async Task WaitForCallsAsync(IAiMemoryVectorStore backend, int expected, int timeoutMs = 5_000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (backend.ReceivedCalls().Count() >= expected)
            {
                return;
            }

            await Task.Delay(20);
        }

        var calls = string.Join(" | ", backend.ReceivedCalls().Select(call => call.GetMethodInfo().Name));
        Assert.Fail($"同步任务未在预期时间内执行；实际收到的调用：{(string.IsNullOrEmpty(calls) ? "(无)" : calls)}");
    }

    [Fact]
    public async Task 写库成功后应异步同步到向量集合()
    {
        var (provider, backend) = Build(vectorEnabled: true);
        var sync = provider.GetRequiredService<IAiMemoryVectorSync>();

        sync.ScheduleUpsert(1, UserId, null, "[0.1,0.2]");

        await WaitForCallsAsync(backend, 2);
        await backend.Received(1).EnsureCollectionAsync(2, Arg.Any<CancellationToken>());
        await backend.Received(1).UpsertAsync(
            Arg.Is<IReadOnlyList<AiMemoryVectorRecord>>(records => records.Count == 1
                && records[0].PointId == "mem_1" && records[0].UserId == UserId
                && records[0].Vector.Length == 2),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 开关关闭时不应入队同步()
    {
        var (provider, backend) = Build(vectorEnabled: false);
        var sync = provider.GetRequiredService<IAiMemoryVectorSync>();

        sync.ScheduleUpsert(1, UserId, null, "[0.1,0.2]");
        sync.ScheduleDelete(1);

        await Task.Delay(200);
        await backend.DidNotReceive().UpsertAsync(Arg.Any<IReadOnlyList<AiMemoryVectorRecord>>(),
            Arg.Any<CancellationToken>());
        await backend.DidNotReceive().DeleteAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 无可用Embedding时应清理旧向量点()
    {
        var (provider, backend) = Build(vectorEnabled: true);
        var sync = provider.GetRequiredService<IAiMemoryVectorSync>();

        sync.ScheduleUpsert(7, UserId, null, null);

        await WaitForCallsAsync(backend, 1);
        await backend.Received(1).DeleteAsync(
            Arg.Is<IReadOnlyList<string>>(ids => ids.Count == 1 && ids[0] == "mem_7"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 后端异常不应抛出到调用方()
    {
        var (provider, backend) = Build(vectorEnabled: true);
        backend.EnsureCollectionAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new InvalidOperationException("db down"));
        var sync = provider.GetRequiredService<IAiMemoryVectorSync>();

        var exception = await Record.ExceptionAsync(() =>
        {
            sync.ScheduleUpsert(1, UserId, null, "[0.1,0.2]");
            return Task.CompletedTask;
        });

        Assert.Null(exception);
        await Task.Delay(200);
    }
}
