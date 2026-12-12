using FreeSql;

using MudAdmin.Domain.System;
using MudAdmin.Install;
using MudAdmin.Seeding;
using MudAdmin.Persistence.FreeSql.Persistence;

namespace MudAdmin.UnitTests.Install;

public sealed class BuiltInClientAccessPathSynchronizerTests
{
    [Fact]
    public void 合并路径保留扩展规则且不重复追加必需规则()
    {
        var merged = BuiltInClientAccessPathSynchronizer.MergeAccessPaths(
            "/custom/**,/auth/login", "/auth/**,/system/user/getInfo");

        Assert.Equal("/custom/**,/auth/login,/auth/**,/system/user/getInfo", merged);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/**")]
    public void 无限制规则保持管理员配置不收紧(string? current)
    {
        Assert.Equal(current,
            BuiltInClientAccessPathSynchronizer.MergeAccessPaths(current, "/workflow/task/mobile/**"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("/custom/**")]
    public async Task 并发修改后的旧快照不得覆盖最新访问路径(string? originalAccessPath)
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"mud-client-seed-{Guid.NewGuid():N}.db");
        var fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={dbPath}").Build();
        try
        {
            fsql.ConfigureCoreEntityMappings();
            fsql.CodeFirst.SyncStructure<SysClient>();
            var seed = InstallSeedData.Clients.Single(client => client.ClientKey == "biz");
            await fsql.Insert(new SysClient
            {
                Id = seed.Id,
                ClientId = seed.ClientId,
                ClientKey = seed.ClientKey,
                AccessPath = originalAccessPath,
                Domain = seed.Domain,
                DelFlag = "0"
            }).ExecuteAffrowsAsync();
            var stale = await fsql.Select<SysClient>().Where(client => client.Id == seed.Id)
                .FirstAsync(CancellationToken.None);
            Assert.NotNull(stale);

            const string concurrentAccessPath = "/admin-extension/**,/auth/**";
            await fsql.Update<SysClient>()
                .Set(client => client.AccessPath, concurrentAccessPath)
                .Where(client => client.Id == seed.Id)
                .ExecuteAffrowsAsync();
            var staleMerged = BuiltInClientAccessPathSynchronizer.MergeAccessPaths(
                stale.AccessPath, seed.AccessPath);

            var affected = await BuiltInClientAccessPathSynchronizer.UpdateAccessPathIfUnchangedAsync(
                fsql, stale, staleMerged, CancellationToken.None);
            var stored = await fsql.Select<SysClient>().Where(client => client.Id == seed.Id)
                .FirstAsync(CancellationToken.None);

            Assert.Equal(0, affected);
            Assert.NotNull(stored);
            Assert.Equal(concurrentAccessPath, stored.AccessPath);
        }
        finally
        {
            fsql.Dispose();
            File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task 存量内置客户端补齐路径且重复同步幂等()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"mud-client-seed-{Guid.NewGuid():N}.db");
        var fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={dbPath}").Build();
        try
        {
            fsql.ConfigureCoreEntityMappings();
            fsql.CodeFirst.SyncStructure<SysClient>();
            var seed = InstallSeedData.Clients.Single(client => client.ClientKey == "biz");
            await fsql.Insert(new SysClient
            {
                Id = seed.Id,
                ClientId = seed.ClientId,
                ClientKey = seed.ClientKey,
                AccessPath = "/custom/**",
                Domain = seed.Domain,
                DelFlag = "0"
            }).ExecuteAffrowsAsync();

            var changed = await BuiltInClientAccessPathSynchronizer.SyncAsync(fsql, CancellationToken.None);
            var stored = await fsql.Select<SysClient>().Where(client => client.Id == seed.Id)
                .FirstAsync(CancellationToken.None);

            Assert.Equal([seed.ClientId], changed);
            Assert.NotNull(stored);
            Assert.StartsWith("/custom/**,", stored.AccessPath);
            var rules = SysClient.SplitRules(stored.AccessPath, SysClient.NormalizeAccessPath);
            Assert.All(SysClient.SplitRules(seed.AccessPath, SysClient.NormalizeAccessPath),
                rule => Assert.Contains(rule, rules));
            Assert.Empty(await BuiltInClientAccessPathSynchronizer.SyncAsync(fsql, CancellationToken.None));
        }
        finally
        {
            fsql.Dispose();
            File.Delete(dbPath);
        }
    }
}