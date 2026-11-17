using FreeSql;
using RuoYi.Domain.Demo;

namespace RuoYi.Infrastructure.Persistence.Repositories;

/// <summary>
/// 测试单表仓储实现（对应源 TestDemoMapper）。
/// 事务通过 <see cref="DbSession"/> 显式传递：有事务时走 IDbTransaction 重载，
/// 无事务时走默认连接；两条路径共用同一 FreeSql 实例（AOP/全局过滤器一致生效）。
/// </summary>
public sealed class TestDemoRepository(IFreeSql fsql, DbSession session) : ITestDemoRepository
{
    public async Task AddAsync(TestDemo entity, CancellationToken ct = default)
        => await Insert(entity).ExecuteAffrowsAsync(ct);

    public async Task UpdateAsync(TestDemo entity, CancellationToken ct = default)
        => await Update()
            .SetSource(entity)
            .IgnoreColumns(a => new { a.CreateBy, a.CreateDept, a.CreateTime, a.DelFlag })
            .ExecuteAffrowsAsync(ct);

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? ids.ToArray();
        return await Update()
            .Set(a => a.DelFlag, "1")
            .Where(a => idArray.Contains(a.Id))
            .ExecuteAffrowsAsync(ct);
    }

    public Task<bool> ExistsAsync(long id, CancellationToken ct = default)
        => Select().Where(a => a.Id == id).AnyAsync(ct);

    private IInsert<TestDemo> Insert(TestDemo entity)
        => session.Transaction is null ? fsql.Insert(entity) : session.Transaction.Insert(entity);

    private IUpdate<TestDemo> Update()
        => session.Transaction is null ? fsql.Update<TestDemo>() : session.Transaction.Update<TestDemo>();

    private ISelect<TestDemo> Select()
        => session.Transaction is null ? fsql.Select<TestDemo>() : session.Transaction.Select<TestDemo>();
}
