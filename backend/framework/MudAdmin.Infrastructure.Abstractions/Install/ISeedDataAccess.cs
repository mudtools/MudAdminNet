using System.Linq.Expressions;

namespace MudAdmin.Infrastructure.Abstractions.Install;

/// <summary>
/// 模块安装种子的数据访问端口：只暴露种子所需的查询/插入/更新子集，
/// 让模块无需依赖 ORM 即可写入自有表；实现由宿主在持久化适配器侧提供。
/// </summary>
public interface ISeedDataAccess
{
    /// <summary>按条件查询实体；<paramref name="includeDeleted"/> 为 true 时包含逻辑删除行。</summary>
    Task<IReadOnlyList<TEntity>> QueryAsync<TEntity>(Expression<Func<TEntity, bool>> predicate,
        bool includeDeleted = false, CancellationToken ct = default) where TEntity : class;

    /// <summary>按条件查询主键；<paramref name="includeDeleted"/> 为 true 时包含逻辑删除行。</summary>
    Task<IReadOnlyList<TKey>> QueryKeysAsync<TEntity, TKey>(Expression<Func<TEntity, bool>> predicate,
        Expression<Func<TEntity, TKey>> keySelector, bool includeDeleted = false,
        CancellationToken ct = default) where TEntity : class;

    /// <summary>判断是否存在满足条件的实体。</summary>
    Task<bool> AnyAsync<TEntity>(Expression<Func<TEntity, bool>> predicate,
        CancellationToken ct = default) where TEntity : class;

    /// <summary>批量插入。</summary>
    Task<int> InsertAsync<TEntity>(IEnumerable<TEntity> entities, CancellationToken ct = default)
        where TEntity : class;

    /// <summary>按条件更新；<paramref name="includeDeleted"/> 为 true 时包含逻辑删除行。</summary>
    Task<int> UpdateAsync<TEntity>(Expression<Func<TEntity, bool>> predicate,
        Action<ISeedUpdate<TEntity>> configure, bool includeDeleted = false,
        CancellationToken ct = default) where TEntity : class;
}

/// <summary>种子更新列集合。</summary>
public interface ISeedUpdate<TEntity> where TEntity : class
{
    ISeedUpdate<TEntity> Set<TProperty>(Expression<Func<TEntity, TProperty>> property, TProperty value);
}
