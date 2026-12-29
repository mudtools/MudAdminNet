using FreeSql;

using MudAdmin.Domain.System;

namespace MudAdmin.Seeding;

/// <summary>为内置客户端补齐必需路径，同时保留管理员已配置的扩展规则。</summary>
internal static class BuiltInClientAccessPathSynchronizer
{
    // 内置客户端活跃超时的历史错配默认值（仅用于一次性订正，避免覆盖管理员显式配置）。
    private static readonly Dictionary<long, int> LegacyActiveTimeoutSeconds = new()
    {
        [InstallSeedData.AppClientRowId] = 604800
    };

    /// <summary>
    /// 订正内置客户端活跃超时的历史错配值：app 端早期默认 7 天（604800 秒）过长，
    /// 会让长期未活动的会话一直显示在线。仅在当前值仍是该历史默认值时纠正为种子新值，
    /// 管理员显式调整过的值保持不变；返回需要失效策略缓存的 clientId。
    /// </summary>
    public static async Task<IReadOnlyList<string>> CorrectLegacyActiveTimeoutsAsync(IFreeSql fsql,
        CancellationToken cancellationToken)
    {
        var corrected = new List<string>();
        foreach (var seed in InstallSeedData.Clients)
        {
            if (!LegacyActiveTimeoutSeconds.TryGetValue(seed.Id, out var legacy)
                || seed.ActiveTimeout == legacy)
            {
                continue;
            }

            var affected = await fsql.Update<SysClient>()
                .Set(row => row.ActiveTimeout, seed.ActiveTimeout)
                .Where(row => row.Id == seed.Id
                              && row.ClientKey == seed.ClientKey
                              && row.ActiveTimeout == legacy)
                .ExecuteAffrowsAsync(cancellationToken);
            if (affected > 0)
            {
                corrected.Add(seed.ClientId);
            }
        }

        return corrected;
    }

    public static async Task<IReadOnlyList<string>> SyncAsync(IFreeSql fsql,
        CancellationToken cancellationToken)
    {
        fsql.CodeFirst.SyncStructure<SysClient>();
        var seeds = InstallSeedData.Clients;
        var ids = seeds.Select(seed => seed.Id).ToArray();
        var existing = await fsql.Select<SysClient>()
            .Where(client => ids.Contains(client.Id))
            .ToListAsync(cancellationToken);
        var byId = existing.ToDictionary(client => client.Id);
        var changedClientIds = new List<string>();

        using var uow = fsql.CreateUnitOfWork();
        foreach (var seed in seeds)
        {
            if (!byId.TryGetValue(seed.Id, out var client)
                || !string.Equals(client.ClientKey, seed.ClientKey, StringComparison.Ordinal))
            {
                continue;
            }

            var merged = MergeAccessPaths(client.AccessPath, seed.AccessPath);
            if (string.Equals(client.AccessPath, merged, StringComparison.Ordinal))
            {
                continue;
            }

            var affected = await UpdateAccessPathIfUnchangedAsync(uow.Orm, client, merged, cancellationToken);
            if (affected == 0)
            {
                var latest = await uow.Orm.Select<SysClient>()
                    .Where(row => row.Id == seed.Id)
                    .FirstAsync(cancellationToken);
                if (latest is null
                    || !string.Equals(latest.ClientKey, seed.ClientKey, StringComparison.Ordinal))
                {
                    continue;
                }

                client = latest;
                merged = MergeAccessPaths(client.AccessPath, seed.AccessPath);
                if (string.Equals(client.AccessPath, merged, StringComparison.Ordinal))
                {
                    continue;
                }

                affected = await UpdateAccessPathIfUnchangedAsync(uow.Orm, client, merged, cancellationToken);
                if (affected != 1)
                {
                    throw new InvalidOperationException($"内置客户端 {seed.ClientKey} 访问路径同步失败");
                }
            }

            foreach (var clientId in new[] { client.ClientId, seed.ClientId })
            {
                if (!string.IsNullOrWhiteSpace(clientId)
                    && !changedClientIds.Contains(clientId, StringComparer.Ordinal))
                {
                    changedClientIds.Add(clientId);
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        uow.Commit();
        return changedClientIds;
    }

    internal static Task<int> UpdateAccessPathIfUnchangedAsync(
        IFreeSql fsql,
        SysClient client,
        string? accessPath,
        CancellationToken cancellationToken)
    {
        var update = fsql.Update<SysClient>()
            .Set(row => row.AccessPath, accessPath)
            .Where(row => row.Id == client.Id && row.ClientKey == client.ClientKey);
        update = client.AccessPath is null
            ? update.Where(row => row.AccessPath == null)
            : update.Where(row => row.AccessPath == client.AccessPath);
        return update.ExecuteAffrowsAsync(cancellationToken);
    }

    internal static string? MergeAccessPaths(string? current, string required)
    {
        if (string.IsNullOrWhiteSpace(current))
        {
            return current;
        }

        var rules = SysClient.SplitRules(current, SysClient.NormalizeAccessPath);
        if (rules.Contains(SysClient.AccessPathAll, StringComparer.OrdinalIgnoreCase))
        {
            return current;
        }

        foreach (var rule in SysClient.SplitRules(required, SysClient.NormalizeAccessPath))
        {
            if (!rules.Contains(rule, StringComparer.OrdinalIgnoreCase))
            {
                rules.Add(rule);
            }
        }

        var merged = string.Join(SysClient.RuleSeparator, rules);
        if (merged.Length > SysClient.MaxAccessPathLength)
        {
            throw new InvalidOperationException("内置客户端扩展路径与必需路径合并后超过长度上限");
        }

        return merged;
    }
}