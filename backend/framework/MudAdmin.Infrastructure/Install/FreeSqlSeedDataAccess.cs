using System.Linq.Expressions;

using FreeSql;

using MudAdmin.Infrastructure.Abstractions.Install;

namespace MudAdmin.Infrastructure.Install;

/// <summary>
/// <see cref="ISeedDataAccess"/> 的 FreeSql 实现：位于组合根，供模块种子贡献者使用；
/// 是否包含逻辑删除行由调用方显式声明，保持与迁移前 Seed 代码一致。
/// </summary>
public sealed class FreeSqlSeedDataAccess(IFreeSql fsql) : ISeedDataAccess
{
    public async Task<IReadOnlyList<TEntity>> QueryAsync<TEntity>(Expression<Func<TEntity, bool>> predicate,
        bool includeDeleted = false, CancellationToken ct = default) where TEntity : class
    {
        var select = fsql.Select<TEntity>().Where(predicate);
        if (includeDeleted)
        {
            select = select.DisableGlobalFilter();
        }

        return await select.ToListAsync(ct);
    }

    public async Task<IReadOnlyList<TKey>> QueryKeysAsync<TEntity, TKey>(
        Expression<Func<TEntity, bool>> predicate, Expression<Func<TEntity, TKey>> keySelector,
        bool includeDeleted = false, CancellationToken ct = default) where TEntity : class
    {
        var select = fsql.Select<TEntity>().Where(predicate);
        if (includeDeleted)
        {
            select = select.DisableGlobalFilter();
        }

        return await select.ToListAsync(keySelector, ct);
    }

    public Task<bool> AnyAsync<TEntity>(Expression<Func<TEntity, bool>> predicate,
        CancellationToken ct = default) where TEntity : class
        => fsql.Select<TEntity>().Where(predicate).AnyAsync(ct);

    public Task<int> InsertAsync<TEntity>(IEnumerable<TEntity> entities, CancellationToken ct = default)
        where TEntity : class
        => fsql.Insert(entities).ExecuteAffrowsAsync(ct);

    public Task<int> UpdateAsync<TEntity>(Expression<Func<TEntity, bool>> predicate,
        Action<ISeedUpdate<TEntity>> configure, bool includeDeleted = false,
        CancellationToken ct = default) where TEntity : class
    {
        var update = fsql.Update<TEntity>().Where(predicate);
        if (includeDeleted)
        {
            update = update.DisableGlobalFilter();
        }

        configure(new FreeSqlSeedUpdate<TEntity>(update));
        return update.ExecuteAffrowsAsync(ct);
    }

    private sealed class FreeSqlSeedUpdate<TEntity>(IUpdate<TEntity> update) : ISeedUpdate<TEntity>
        where TEntity : class
    {
        public ISeedUpdate<TEntity> Set<TProperty>(Expression<Func<TEntity, TProperty>> property,
            TProperty value)
        {
            update.Set(property, value);
            return this;
        }
    }
}
