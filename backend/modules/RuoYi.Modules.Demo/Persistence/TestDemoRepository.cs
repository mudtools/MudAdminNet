using FreeSql;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Security;
using RuoYi.Api.Contracts.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.Modules.Demo.Application.Ports;
using RuoYi.Modules.Demo.Domain;
using RuoYi.Infrastructure.Persistence;
using RuoYi.Infrastructure.Persistence.DataPermission;

namespace RuoYi.Modules.Demo.Persistence;

/// <summary>
/// 测试单表仓储实现（对应源 TestDemoMapper）。
/// 三条硬约束：
/// 1) 事务通过 <see cref="DbSession"/> 显式传递（有事务走 IDbTransaction 重载），不依赖线程本地状态；
/// 2) 写操作前按数据权限过滤（防 IDOR：不可见行等价于不存在）；
/// 3) 更新使用 Version 乐观锁 CAS，0 行受影响即并发冲突。
/// </summary>
public sealed class TestDemoRepository(
    IFreeSql fsql,
    DbSession session,
    ICurrentUser currentUser,
    IDataScopeService dataScope,
    IUnitOfWork unitOfWork) : ITestDemoRepository
{
    private const string PermissionKey = "demo:testDemo:list";

    public async Task<TestDemo?> GetAsync(long id, CancellationToken ct = default)
    {
        var select = ScopedSelect().Where(a => a.Id == id);
        select = await ApplyPermissionsAsync(select, ct);
        return await select.FirstAsync(ct);
    }

    public async Task AddAsync(TestDemo entity, CancellationToken ct = default)
    {
        await Insert(entity).ExecuteAffrowsAsync(ct);
        unitOfWork.Track(entity);
    }

    public async Task<bool> UpdateAsync(TestDemo entity, CancellationToken ct = default)
    {
        // 防御性校验：直接调用仓储也不能绕过数据权限
        if (!await IsVisibleAsync(entity.Id, ct))
        {
            return false;
        }

        var currentVersion = entity.Version ?? 1;
        var nextVersion = currentVersion + 1;

        var affected = await Update()
            .Set(a => a.DeptId, entity.DeptId)
            .Set(a => a.UserId, entity.UserId)
            .Set(a => a.OrderNum, entity.OrderNum)
            .Set(a => a.TestKey, entity.TestKey)
            .Set(a => a.Value, entity.Value)
            .Set(a => a.Remark, entity.Remark)
            .Set(a => a.Version, (int?)nextVersion)
            .Where(a => a.Id == entity.Id && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        entity.Version = nextVersion;
        unitOfWork.Track(entity);
        return true;
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? ids.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        // 只删除数据权限内可见的行（不可见行静默跳过，避免泄露存在性）
        var select = ScopedSelect().Where(a => idArray.Contains(a.Id));
        select = await ApplyPermissionsAsync(select, ct);
        var visibleIds = (await select.ToListAsync(a => a.Id, ct)).ToArray();
        if (visibleIds.Length == 0)
        {
            return 0;
        }

        return await Update()
            .Set(a => a.DelFlag, "1")
            .Where(a => visibleIds.Contains(a.Id))
            .ExecuteAffrowsAsync(ct);
    }

    private async Task<bool> IsVisibleAsync(long id, CancellationToken ct)
    {
        var select = ScopedSelect().Where(a => a.Id == id);
        select = await ApplyPermissionsAsync(select, ct);
        return await select.AnyAsync(ct);
    }

    private Task<ISelect<TestDemo>> ApplyPermissionsAsync(ISelect<TestDemo> select, CancellationToken ct)
        => select.ApplyDataPermissionAsync(currentUser, dataScope,
            a => a.DeptId, a => a.UserId, PermissionKey, ct);

    private IInsert<TestDemo> Insert(TestDemo entity)
        => session.Transaction is null ? fsql.Insert(entity) : session.Transaction.Insert(entity);

    private IUpdate<TestDemo> Update()
        => session.Transaction is null ? fsql.Update<TestDemo>() : session.Transaction.Update<TestDemo>();

    private ISelect<TestDemo> ScopedSelect()
        => session.Transaction is null ? fsql.Select<TestDemo>() : session.Transaction.Select<TestDemo>();
}
