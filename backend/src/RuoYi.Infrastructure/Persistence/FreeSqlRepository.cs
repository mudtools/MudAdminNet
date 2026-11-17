using FreeSql;

using RuoYi.Domain.Common;

namespace RuoYi.Infrastructure.Persistence;

/// <summary>基于 FreeSql 的通用仓储（领域层 IRepository 落地）</summary>
public class FreeSqlRepository<TEntity>(IFreeSql fsql) : IRepository<TEntity> where TEntity : class
{
    protected IFreeSql Fsql { get; } = fsql;
    protected IBaseRepository<TEntity> Repo { get; } = fsql.GetRepository<TEntity>();

    protected ISelect<TEntity> Select => Fsql.Select<TEntity>();

    public virtual async Task<TEntity?> GetByIdAsync(long id, CancellationToken ct = default)
        => await Select.WhereDynamic(id).FirstAsync(ct);

    public virtual async Task<IReadOnlyList<TEntity>> GetAllAsync(CancellationToken ct = default)
        => await Select.ToListAsync(ct);
}