using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Constants;

using NSubstitute;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// PRD-26 复审：运行时技能目录按版本行 ID 分片缓存（避免每轮对话把全量正文拉进内存），
/// 写操作统一按前缀失效。
/// </summary>
[Trait("Category", "Component")]
public sealed class AiSkillPackageCatalogTests
{
    private static SysAiSkillPackage Package(long id, int version = 1)
        => new()
        {
            Id = id,
            Name = $"skill-{id}",
            Version = version,
            Description = "描述",
            SkillMd = "正文",
            ZipSha256 = new string('a', 64),
            ZipSizeBytes = 1,
            Status = SystemConstants.Normal
        };

    private static (AiSkillPackageCatalog Catalog, ISysAiSkillPackageRepository Repository) Create(
        ICacheStore cache)
    {
        var repository = Substitute.For<ISysAiSkillPackageRepository>();
        return (new AiSkillPackageCatalog(repository, cache), repository);
    }

    [Fact]
    public async Task 按ID读取只回源缺失项并在第二次命中缓存()
    {
        var cache = Substitute.For<ICacheStore>();
        var store = new Dictionary<string, AiPublishedSkillPackage>(StringComparer.Ordinal);
        cache.GetAsync<AiPublishedSkillPackage>(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(
                store.TryGetValue(call.ArgAt<string>(0), out var value) ? value : null));
        cache.SetAsync(Arg.Any<string>(), Arg.Any<AiPublishedSkillPackage>(), Arg.Any<TimeSpan?>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                store[call.ArgAt<string>(0)] = call.ArgAt<AiPublishedSkillPackage>(1);
                return Task.CompletedTask;
            });
        var (catalog, repository) = Create(cache);
        repository.ListEnabledByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<SysAiSkillPackage>>(call.Arg<IReadOnlyCollection<long>>()
                .Select(id => Package(id)).ToList()));

        var first = await catalog.ListEnabledByIdsAsync([11, 12]);
        var second = await catalog.ListEnabledByIdsAsync([12, 11]);

        Assert.Equal(new long[] { 11, 12 }, first.Select(item => item.Id));
        Assert.Equal(new long[] { 12, 11 }, second.Select(item => item.Id));
        // 第二次全部命中缓存：只有首次回源一次
        await repository.Received(1).ListEnabledByIdsAsync(
            Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 失效目录按前缀清理ID分片与全量键()
    {
        var cache = Substitute.For<ICacheStore>();
        var (catalog, _) = Create(cache);

        await catalog.InvalidateAsync();

        await cache.Received(1).RemoveByPatternAsync(
            CacheConstants.AiSkillCatalogKey + "*", Arg.Any<CancellationToken>());
    }
}
