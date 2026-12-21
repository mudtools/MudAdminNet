using System.Globalization;

using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using MudAdmin.AI.Governance;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using MudAdmin.UnitTests.Testing.TestDoubles;
using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Ai.Governance;

/// <summary>槽位提供器：命中/缺失/异常/熔断/缓存（T1）。</summary>
public sealed class AiPromptSlotProviderTests
{
    private static AiPromptSlotProvider Build(ISysAiPromptRepository repository, bool enabled = true,
        FakeTimeProvider? time = null, AiPromptSlotCache? cache = null)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(new AiOptions
        {
            PromptSlots = new AiPromptSlotOptions { Enabled = enabled }
        });
        return new AiPromptSlotProvider(repository, cache ?? new AiPromptSlotCache(time ?? new FakeTimeProvider()),
            monitor, NullLogger<AiPromptSlotProvider>.Instance);
    }

    /// <summary>取内置正文（回退值）；<c>content == null</c> 表示资产不存在。</summary>
    private static ISysAiPromptRepository RepositoryWith(string? content)
    {
        var repository = Substitute.For<ISysAiPromptRepository>();
        if (content is null)
        {
            repository.GetByKeyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns((SysAiPrompt?)null);
            return repository;
        }

        // 领域层禁止空/空白正文，这里直接写属性模拟"脏数据已落库"的运行时防御场景
        var prompt = SysAiPrompt.Create(AiPromptSlots.QueryCondense, "改写", "占位正文", null);
        prompt.Content = content;
        repository.GetByKeyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(prompt);
        return repository;
    }

    [Fact]
    public async Task 命中槽位应返回资产正文()
    {
        var provider = Build(RepositoryWith("自定义改写指令"));

        Assert.Equal("自定义改写指令", await provider.ResolveAsync(AiPromptSlots.QueryCondense));
    }

    [Fact]
    public async Task 资产缺失或正文空白应返回空由调用方回退()
    {
        Assert.Null(await Build(RepositoryWith(null)).ResolveAsync(AiPromptSlots.QueryCondense));
        Assert.Null(await Build(RepositoryWith("   ")).ResolveAsync(AiPromptSlots.QueryCondense));
    }

    [Fact]
    public async Task 仓储异常不得冒泡()
    {
        var repository = Substitute.For<ISysAiPromptRepository>();
        repository.GetByKeyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<SysAiPrompt?>>(_ => throw new InvalidOperationException("db down"));

        Assert.Null(await Build(repository).ResolveAsync(AiPromptSlots.QueryCondense));
    }

    [Fact]
    public async Task 熔断开关关闭时应恒返回空且不读库()
    {
        var repository = RepositoryWith("自定义改写指令");

        Assert.Null(await Build(repository, enabled: false).ResolveAsync(AiPromptSlots.QueryCondense));
        await repository.DidNotReceiveWithAnyArgs().GetByKeyAsync(default!, default);
    }

    [Fact]
    public async Task 缓存应命中间隔内的重复解析且六十秒后失效()
    {
        var time = new FakeTimeProvider();
        var repository = RepositoryWith("自定义改写指令");
        var provider = Build(repository, time: time);

        await provider.ResolveAsync(AiPromptSlots.QueryCondense);
        await provider.ResolveAsync(AiPromptSlots.QueryCondense);
        await repository.Received(1).GetByKeyAsync(AiPromptSlots.QueryCondense, Arg.Any<CancellationToken>());

        time.Advance(TimeSpan.FromSeconds(61));
        await provider.ResolveAsync(AiPromptSlots.QueryCondense);
        await repository.Received(2).GetByKeyAsync(AiPromptSlots.QueryCondense, Arg.Any<CancellationToken>());
    }
}
