using RuoYi.Domain.Demo;

namespace RuoYi.Application.Demo.Ports;

/// <summary>
/// 测试单表仓储端口（对应源 TestDemoMapper）。
/// 按聚合切分：提供"加载聚合 → 行为变更 → 保存"所需的最小操作，
/// 不暴露 ORM 查询类型；实现见 Infrastructure.Persistence.Repositories.TestDemoRepository。
/// </summary>
/// <remarks>
/// 端口定义在应用层（Clean Architecture 端口/适配器）：
/// Domain 只保留实体/值对象/领域行为，持久化能力由用例声明需要什么；
/// 依赖方向为 Application ← Infrastructure（实现），Domain 不感知持久化。
/// </remarks>
public interface ITestDemoRepository
{
    /// <summary>按主键加载聚合（不存在或不可见返回 null）</summary>
    Task<TestDemo?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>新增聚合（主键/审计字段由持久化 AOP 填充）</summary>
    Task AddAsync(TestDemo entity, CancellationToken ct = default);

    /// <summary>保存聚合变更（按 Version 做乐观锁 CAS；返回 false 表示并发冲突或不可见）</summary>
    Task<bool> UpdateAsync(TestDemo entity, CancellationToken ct = default);

    /// <summary>批量逻辑删除（仅删除当前用户数据权限内可见的行），返回受影响行数</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);
}
