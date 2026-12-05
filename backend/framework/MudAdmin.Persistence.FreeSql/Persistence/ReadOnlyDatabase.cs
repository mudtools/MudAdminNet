using FreeSql;

using Microsoft.Extensions.DependencyInjection;

namespace MudAdmin.Persistence.FreeSql.Persistence;

/// <summary>
/// 只读数据库入口（读写分离，docs/需求说明-01-系统基础设施.md）：
/// - 无活动工作单元时走从库（<c>FreeSql:SlaveConnectionString</c>）；
/// - 处于事务中自动回退主库，保证同一事务内"读己之写"；
/// - 未启用（<c>FreeSql:SlaveEnabled=false</c>）或未配置从库时，从库键与主库原始实例同一对象，行为等价单库。
///
/// 使用边界：只给**可接受复制延迟**的读模型（操作日志/登录日志等）使用；
/// 权限、会话、写前校验等必须读主库（继续注入默认 Scoped <see cref="IFreeSql"/>）。
/// </summary>
public sealed class ReadOnlyDatabase(
    IFreeSql master,
    [FromKeyedServices(FreeSqlConfigurator.FreeSqlSlaveKey)] IFreeSql slave,
    UnitOfWorkManager unitOfWork)
{
    /// <summary>查询用 ORM 实例：事务中为主库，否则从库</summary>
    public IFreeSql Orm => unitOfWork.Current is null ? slave : master;
}
