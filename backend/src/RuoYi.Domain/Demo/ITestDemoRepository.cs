namespace RuoYi.Domain.Demo;

/// <summary>
/// 测试单表仓储端口（对应源 TestDemoMapper）。
/// 按聚合切分端口：只暴露该聚合真实需要的写操作，不暴露 ORM 查询类型，
/// 实现见 Infrastructure.Persistence.Repositories.TestDemoRepository。
/// </summary>
public interface ITestDemoRepository
{
    /// <summary>新增（主键/审计字段由持久化 AOP 填充）</summary>
    Task AddAsync(TestDemo entity, CancellationToken ct = default);

    /// <summary>按主键整行更新（忽略创建审计列与逻辑删除列）</summary>
    Task UpdateAsync(TestDemo entity, CancellationToken ct = default);

    /// <summary>逻辑删除（del_flag='1'），返回受影响行数</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);

    /// <summary>是否存在（逻辑删除行不计入）</summary>
    Task<bool> ExistsAsync(long id, CancellationToken ct = default);
}
