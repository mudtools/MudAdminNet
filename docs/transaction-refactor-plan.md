# 数据库事务机制重构方案（UnitOfWorkManager 接管 · 管道环境化事务）

- 版本：v1.1（2026-11-18）
- 适用范围：`backend/` 全部工程（含模块范式与代码生成模板）
- 关联文档：`layering-refactor-plan.md` §8（本文取代其技术备忘）、`ddd-refactor-plan.md`（派发规则不变）、`module-refactor-plan.md` §5/§6（模块范式同步）
- 目标：项目未发布、无兼容包袱，一次性用 FreeSql 官方 `UnitOfWorkManager` 替换自研 `DbSession` 显式事务机制。**事务边界唯一载体是 Mediator 事务管道**（`ITransactionalCommand` → `TransactionPipelineBehavior` → `IUnitOfWork`），事务经 Scoped 的 `IFreeSql` 代理在作用域内环境化传播——仓储、读侧、Handler 的构造函数中**事务相关注入归零**，CRUD 代码无任何事务分流样板；根除嵌套命令提前提交缺陷，并以架构门禁固化。

---

## 1. 现状问题（证据）

当前事务链路：

```
ITransactionalCommand
  → TransactionPipelineBehavior（Application/Behaviors）
    → IUnitOfWork 端口（Contracts/Persistence）
      → FreeSqlUnitOfWork（Infrastructure/Persistence/UnitOfWork）
        → DbSession（Scoped，MasterPool 租约 + 显式 DbTransaction）
          → 仓储三目分流：session.Transaction is null ? fsql.X() : session.Transaction.X()
```

| # | 问题 | 证据 |
|---|---|---|
| 1 | **无传播语义，嵌套命令提前提交**：`DbSession.Begin` 幂等空操作、`Commit` 无条件提交。Handler 内再 Send 一个 `ITransactionalCommand` 时，内层 Commit 直接提交外层事务、领域事件提前派发，外层后续写入裸奔在事务外。当前 Application 无嵌套 Send，属潜伏缺陷；模块范式允许 Handler 编排子命令，必须先行根除 | `Persistence/DbSession.cs` L26-55 |
| 2 | **事务感知摊进每个仓储**：16 个写仓储 + 5 个事务可见性 Reader 全部注入 `DbSession` 并在 3~5 处 CRUD 助手写三目分流，代码生成模板同构扩散。漏写一处分支该操作即静默逃逸事务，编译期与门禁均不报错；事务机制没有真正收敛到管道，管道只管"开关"，"参与"靠人肉 | `Repositories/*.cs`、`ReadModels/System/Sys*Reader.cs`、`GenTemplates.cs` RepositoryModel |
| 3 | **自研连接租约/提交/回滚/释放状态机**（86 行），与 FreeSql UnitOfWork 职责完全重复，维护责任在我方 | `Persistence/DbSession.cs` 全文 |

`DbSession` 注释的立论只对一半：`IAdo.TransactionCurrentThread` 确实线程本地、async 续体不安全；但 FreeSql 官方的异步安全方案是 `UnitOfWorkManager`（Scoped 实例 + 每次 CRUD 调用重新解析事务），当初未采用，把"线程本地事务的坑"扩大成了"绕开整个官方事务机制"。

**保留不动的既有能力**：`IUnitOfWork` 端口（Contracts 零 ORM）、`ITransactionalCommand` + Mediator 管道（声明式事务边界的唯一载体）、提交后尽力而为派发领域事件（Outbox 接入前的已知取舍）、仓储 `Track` 登记聚合领域事件。

## 2. FreeSql 3.5.311 机制要点（已取证）

取证方式：官方文档 `freesql.net/guide/unitofwork-manager.html` + GitHub 源码（`FreeSql.DbContext/UnitOfWork/UnitOfWorkManager.cs`、`FreeSql.DbContext/DbContext/DbContextScopedFreeSql.cs`）+ 本地 3.5.311 包反射逐成员核对，三者一致；项目侧消费方生命周期与作用域创建已全量盘点。

1. **包归属**：`UnitOfWorkManager`/`IUnitOfWork`/`Propagation` 在 **`FreeSql.DbContext`** 包，核心 `FreeSql` 包不含（反射证实核心包 818 个类型无一是工作单元类型）。需新增 `FreeSql.DbContext` 3.5.311（依赖 FreeSql 3.5.311，版本对齐；**不装** `FreeSql.Repository`）。
2. **作用域模型**：`UnitOfWorkManager` 内部以实例级列表持有工作单元栈，`Current` 取栈顶——**不是 AsyncLocal，也不是线程本地**。注册为 Scoped 后，同一请求/作用域内共享、跨作用域隔离，async 续体安全。
3. **Orm 代理（环境化事务的载体）**：`uowm.Orm` 返回 `DbContextScopedFreeSql` 代理。`Select/Insert/Update/Delete/InsertOrUpdate` 在**每次调用时**解析 `Current.GetOrBeginTransaction()` 并 `WithTransaction`；`Select` 另挂 `_resolveHookTransaction` 在执行期再取一次事务。无事务时等价默认连接。`Aop/GlobalFilter/CodeFirst/DbFirst` 透传原始 fsql——**审计、雪花主键、加密字段 AOP、del_flag 全局过滤器全部不受影响**。
4. **传播语义**：`Begin(Propagation.Required)` 在已有事务时返回 `UnitOfWorkVirtual`（Commit 空操作、Rollback 回滚根事务）。本方案在适配器内以深度计数实现等价 Required 语义（理由见 §3.4）。
5. **Dispose 语义（关键陷阱）**：`UnitOfWorkManager.Dispose` 会把未提交的工作单元**自动 Commit**。适配器必须实现 `IDisposable`，在作用域结束前显式回滚未提交事务（§3.4）。
6. **连接语义**：`UnitOfWork.GetOrBeginTransaction` 从 `MasterPool` 取连接并持有至事务结束，与现 `DbSession` 租约语义等价，连接池占用不变。
7. **项目侧可行性盘点**：
   - 全项目**唯一** Singleton 消费 `IFreeSql` 的是 `TranslationService`（`AddSingleton<ITranslationService, TranslationService>()`）；其余消费方（仓储/ReadModels/Reader/通知消费者/Identity/Dictionaries/DataScope）全部 Scoped，Mediator 两宿主均 `ServiceLifetime.Scoped`。
   - Quartz 经 `MicrosoftDependencyInjectionJobFactory` 解析 Job（`SchedulingExtensions` L35-38，Job 类型 AddTransient），**每次触发创建独立 DI 作用域**，Job 内 Scoped 代理天然可用。
   - 根容器直接解析 `IFreeSql` 的仅两处 DiSmokeTests（IntegrationTests L124、Modules.Demo.Tests L69），改 `CreateScope()` 即可。
   - `IAdo.Transaction(Action)` 仍是线程本地同步回调，继续禁止包裹异步代码；官方机制只接管经代理的 CRUD。

## 3. 最终态设计

### 3.1 事务链路（管道是唯一开关，代理负责传播）

```
ITransactionalCommand（标记即事务，Handler 无感知）
  → TransactionPipelineBehavior（不变）
    → IUnitOfWork 端口（不变）
      → FreeSqlUnitOfWork（适配器：深度计数 Required + 事件派发）
        → UnitOfWorkManager（Scoped，官方事务引擎，唯一注入点）
          → Scoped IFreeSql = uowm.Orm（DbContextScopedFreeSql 代理）
            → 仓储 / ReadModels / Reader 的 CRUD（注入 IFreeSql，自动入事务）
```

事务相关构造注入的前后对比：

| 位置 | 现在 | 最终态 |
|---|---|---|
| 写仓储（16 个） | `IFreeSql` + `DbSession` + `IUnitOfWork`(Track) | `IFreeSql` + `IUnitOfWork`(Track)——**DbSession 消失，三目分流消失** |
| 事务可见性 Reader（5 个） | `IFreeSql` + `DbSession` | `IFreeSql`——与其余读侧完全同构 |
| 其余 ReadModels / 通知消费者 | `IFreeSql`（单例） | `IFreeSql`（Scoped 代理，无事务时等价默认连接） |
| `UnitOfWorkManager` 注入点 | — | **仅 FreeSqlUnitOfWork 适配器一处** |
| 事务开关 | 管道 Behavior | 管道 Behavior（不变） |

`IFreeSql` 注入是 ORM 访问本身，不是事务管件；`IUnitOfWork.Track` 是领域事件登记，亦非事务管件。业务代码中不再出现任何事务类型。

### 3.2 依赖注入（FreeSqlConfigurator 统一持有）

```csharp
// 原始 fsql：keyed 单例（构建工厂原样保留：显式映射/过滤器/审计 AOP/加密 postBuild 全部挂在此实例）
services.AddKeyedSingleton<IFreeSql>(FreeSqlRawKey, (sp, _) => { /* 原 AddSingleton 工厂体 */ });

// 官方事务引擎：从 keyed 原始实例构建（不得解析默认 IFreeSql，否则循环依赖）
services.AddScoped<UnitOfWorkManager>(sp =>
    new UnitOfWorkManager(sp.GetRequiredKeyedService<IFreeSql>(FreeSqlRawKey)));

// 默认 IFreeSql：Scoped 代理，跟随当前工作单元切换事务（官方文档第一步原样落地）
services.AddScoped<IFreeSql>(sp => sp.GetRequiredService<UnitOfWorkManager>().Orm);
```

- `FreeSqlRawKey` 常量定义在 `FreeSqlConfigurator`（如 `"fsql-raw"`）。
- **`TranslationService` 是唯一改用 keyed 原始实例的消费方**：构造参数 `[FromKeyedServices(FreeSqlConfigurator.FreeSqlRawKey)] IFreeSql fsql`。翻译发生在序列化回调，必须永远走默认连接、永不卷入请求事务，keyed 白名单恰好把这一语义固化（门禁 §6.1）。
- 循环依赖规避：`UnitOfWorkManager` 只从 keyed 原始实例构建；默认 `IFreeSql` 单向依赖 `UnitOfWorkManager`。
- 宿主启用 `ValidateOnBuild` + `ValidateScopes`（layering-refactor-plan §6 的可选门禁在此转正）：任何新增 Singleton 误注入默认 `IFreeSql` 启动即失败。
- 模块引用 Infrastructure 是既有有意决策（module-refactor-plan §6），模块仓储注入的 `IFreeSql` 自动变为 Scoped 代理，不新增依赖方向。

### 3.3 事务传播规则（环境化语义）

| 场景 | 行为 |
|---|---|
| 事务性命令作用域内，仓储/读侧任意 CRUD | 代理按调用时解析 `Current`，自动附加当前事务（含 async 续体切线程） |
| 非事务命令 / 查询作用域 | `Current` 为 null，代理等价默认连接 |
| 事务提交后派发通知消费者 | 根工作单元已 Commit + Dispose，`Current` 为 null，消费者天然走默认连接 |
| 事务内读侧查询 | 自动同事务，读己之写（原 5 个 Reader 的手工语义推广为全局规则，不再需要特殊注入） |
| 嵌套事务性命令 | 适配器深度计数，内层 Commit 不落地、不派发事件（§3.4） |
| 作用域结束未提交 | 适配器 Dispose 兜底回滚，阻断官方自动 Commit |

### 3.4 FreeSqlUnitOfWork 适配器

端口语义升级为**深度计数 Required**（端口签名不变，Behavior 与全部 Handler 零改动）：

| 操作 | 语义 |
|---|---|
| `BeginAsync` | 深度 0→1 时 `uowManager.Begin(Propagation.Required)` 开根事务；嵌套仅计数加深 |
| `CommitAsync` | 深度减一；未归零直接返回（事件保留登记）；归零时根事务 Commit + Dispose，随后派发领域事件（尽力而为，失败仅记日志） |
| `RollbackAsync` | 深度清零；根事务 Rollback + Dispose；丢弃全部登记事件。幂等，提交失败后的回滚调用安全 |
| `Track` | 不变（去重登记） |
| `Dispose` | 兜底：仍有未提交根事务则回滚，先于 `UnitOfWorkManager.Dispose` 执行，阻断其自动 Commit |

不直接用官方 `UnitOfWorkVirtual` 嵌套的原因：其 `Rollback` 直接滚根事务、外层 Commit 会撞已释放事务，且事件派发时机仍需自判根——深度计数更可控，语义等价。**约定：只有适配器可调用 `uowManager.Begin`**，业务代码不得绕过端口自行开事务。

参考实现（命名冲突用别名消解；file-scoped/sealed/主构造函数照工程约定）：

```csharp
using FreeSql;
using Mediator;
using Microsoft.Extensions.Logging;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.SharedKernel.Domain;
using FreeSqlUow = FreeSql.IUnitOfWork;

namespace RuoYi.Infrastructure.Persistence.UnitOfWork;

/// <summary>
/// 工作单元适配器：事务委托 Scoped 的 UnitOfWorkManager（官方引擎，异步安全），
/// 深度计数实现 Required 传播；提交成功后派发已登记聚合的领域事件（尽力而为）。
/// </summary>
public sealed class FreeSqlUnitOfWork(
    UnitOfWorkManager uowManager,
    IPublisher publisher,
    ILogger<FreeSqlUnitOfWork> logger) : IUnitOfWork, IDisposable
{
    private readonly List<IAggregateRoot> _tracked = [];
    private FreeSqlUow? _rootUow;
    private int _depth;

    public Task BeginAsync(CancellationToken ct = default)
    {
        if (_depth++ == 0)
        {
            _rootUow = uowManager.Begin(Propagation.Required);
        }
        return Task.CompletedTask;
    }

    public async Task CommitAsync(CancellationToken ct = default)
    {
        if (_depth == 0)
        {
            return;
        }
        if (--_depth > 0)
        {
            return;
        }

        var uow = _rootUow;
        _rootUow = null;
        if (uow is null)
        {
            return;
        }
        try
        {
            uow.Commit();
        }
        finally
        {
            uow.Dispose();
        }

        var events = _tracked.SelectMany(aggregate => aggregate.DomainEvents).ToArray();
        foreach (var aggregate in _tracked)
        {
            aggregate.ClearDomainEvents();
        }
        _tracked.Clear();

        foreach (var domainEvent in events)
        {
            try
            {
                await publisher.Publish(domainEvent, ct);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "领域事件派发失败（事务已提交）：{EventType}", domainEvent.GetType().Name);
            }
        }
    }

    public Task RollbackAsync(CancellationToken ct = default)
    {
        _depth = 0;
        RollbackCore();
        foreach (var aggregate in _tracked)
        {
            aggregate.ClearDomainEvents();
        }
        _tracked.Clear();
        return Task.CompletedTask;
    }

    public void Track(IAggregateRoot aggregate)
    {
        if (!_tracked.Contains(aggregate))
        {
            _tracked.Add(aggregate);
        }
    }

    // UnitOfWorkManager.Dispose 会自动提交未提交事务，作用域结束前必须先回滚
    public void Dispose()
    {
        _depth = 0;
        RollbackCore();
        _tracked.Clear();
    }

    private void RollbackCore()
    {
        var uow = _rootUow;
        _rootUow = null;
        if (uow is null)
        {
            return;
        }
        try
        {
            uow.Rollback();
        }
        finally
        {
            uow.Dispose();
        }
    }
}
```

DI 析构顺序保证：`FreeSqlUnitOfWork` 构造依赖 `UnitOfWorkManager`，容器先创建后者、析构时先释放前者——兜底回滚必然先于官方自动 Commit。

### 3.5 仓储与读侧范式

仓储构造签名仅删除 `DbSession session`，**保留 `IFreeSql fsql`**；删除全部三目助手，CRUD 直用 `fsql`。数据权限叠加、Version 乐观锁 CAS、`unitOfWork.Track` 三条硬约束不变。示例（TestDemoRepository 节选）：

```csharp
public sealed class TestDemoRepository(
    IFreeSql fsql,
    ICurrentUser currentUser,
    IDataScopeService dataScope,
    IUnitOfWork unitOfWork) : ITestDemoRepository
{
    public async Task<TestDemo?> GetAsync(long id, CancellationToken ct = default)
    {
        var select = fsql.Select<TestDemo>().Where(a => a.Id == id);
        select = await ApplyPermissionsAsync(select, ct);
        return await select.FirstAsync(ct);
    }

    public async Task AddAsync(TestDemo entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        unitOfWork.Track(entity);
    }

    // UpdateAsync：数据权限校验与 CAS 逻辑不变，fsql.Update<TestDemo>() 直用
}
```

5 个事务可见性 Reader 删除 `DbSession` 与三目助手后，与其余 ReadModels 完全同构（注入 `IFreeSql` 即可），"事务可见性"由 §3.3 环境化规则统一承载，不再需要专门注释与特殊注入。

### 3.6 边界与禁止（门禁固化）

1. **不引入 Rougamo/Fody 与 `[Transactional]` 织入**：Mediator 管道是声明式事务边界的唯一载体；织入特性需引用 `UnitOfWorkManager` 类型，会违反 Application 层禁 ORM 门禁。
2. **不引入 `FreeSql.Repository`/`BaseRepository<T>`/`DbContext`**：全列 `UpdateAsync` 与"显式列 Set + Version CAS"冲突，身份映射/级联保存引入隐式行为，违反显式映射范式；泛型仓储会把 ORM 类型引回应用层签名。
3. **keyed 原始实例白名单**：`[FromKeyedServices(FreeSqlRawKey)]` 仅允许 `TranslationService` 使用；其余任何消费方注入默认 `IFreeSql`（Scoped 代理）。原始实例绕过事务环境，白名单外使用即逃逸事务。
4. **禁止 `IAdo.Transaction(Action)`/`TransactionCurrentThread`**（原约定延续）。
5. 同一 Scoped 作用域内共享 `UnitOfWorkManager` 与代理；跨作用域共享属未定义行为（原 DbSession 约定延续）。
6. CAP Outbox 接入时，Outbox 写入经同一 Scoped `IFreeSql` 即获得同库同事务语义（取代原 `DbSession.Transaction` 表述）。

## 4. 处置表

| 对象 | 处置 |
|---|---|
| `Directory.Packages.props` | +`<PackageVersion Include="FreeSql.DbContext" Version="3.5.311" />` |
| `RuoYi.Infrastructure.csproj` | +无版本 `<PackageReference Include="FreeSql.DbContext" />`；注释维持"不装 FreeSql.Repository" |
| `Persistence/FreeSqlConfigurator.cs` | 构建工厂改 keyed 单例（`FreeSqlRawKey` 常量）；+`UnitOfWorkManager` Scoped 注册；默认 `IFreeSql` 改 Scoped 代理 |
| `Persistence/DbSession.cs` | **删除** |
| `Persistence/UnitOfWork/FreeSqlUnitOfWork.cs` | 按 §3.4 重写 |
| `InfrastructureExtensions.cs` | −`DbSession` 注册（`IUnitOfWork` 注册保留） |
| `Serialization/Translation/TranslationService.cs` | 构造参数加 `[FromKeyedServices(FreeSqlConfigurator.FreeSqlRawKey)]` |
| 16 个写仓储（Infrastructure 15 个含 `GenTableRepository` + Demo `TestDemoRepository`） | −`DbSession` 注入；删三目助手直用 `fsql`；XML 注释同步 |
| 5 个事务可见性 Reader | 同上，与其余读侧同构化 |
| 两宿主 `Program.cs` | `ValidateOnBuild` + `ValidateScopes` 启用 |
| `GenTemplates.cs` RepositoryModel 模板 | 构造签名删 `DbSession`、助手删三目、注释同步；产物必须与手写仓储同范式 |
| `ITransactionalCommand.cs` 注释 | "DbSession 显式事务" → "管道开启事务，Scoped IFreeSql 自动参与" |
| ArchTests `DependencyTests` | 新增 §6.1 门禁 |
| UnitTests | 新增 `FreeSqlUnitOfWorkTests` + 环境化传播用例（§6.2）；`TransactionPipelineBehaviorTests` 不动 |
| DiSmokeTests（两处） | 根容器解析改 `CreateScope()`；+DI 组合断言（§6.1） |
| Modules.Demo.Tests | 仓储构造变更随动 |
| IntegrationTests | 新增在线事务用例（§6.3）；离线过滤器不变 |
| 文档同步 | 见 §7 |

## 5. 实施步骤（每步可编译）

| 步骤 | 内容 | 验证 |
|---|---|---|
| S1 | CPM + csproj 加 `FreeSql.DbContext` | `dotnet build` 全绿 |
| S2 | FreeSqlConfigurator DI 重构（keyed 原始 + Scoped 代理 + UowManager）；TranslationService keyed 化；重写适配器；16 仓储 + 5 Reader 删 DbSession 与三目；删 `DbSession.cs` 与其注册；两宿主启用容器校验；DiSmokeTests 随动 | 全解决方案编译通过；全仓 grep `DbSession` 零命中；DiSmokeTests 全绿 |
| S3 | `GenTemplates.cs` 模板同步；代码生成产物拷入 modules 编译演练 | 演练产物编译通过（module-refactor-plan 验收标准） |
| S4 | 新增 ArchTests 门禁 + `FreeSqlUnitOfWorkTests` + 环境化传播用例 + 在线事务用例 | 四套门禁全绿 |
| S5 | §7 文档同步（最终态表述） | 逐行比对处置表，文档与代码一致 |

## 6. 门禁与测试计划

### 6.1 新增架构门禁（DependencyTests + DiSmokeTests）

1. **keyed 原始实例白名单**：全部 `RuoYi.*` 程序集（含运行时发现的模块）中，构造参数标注 `[FromKeyedServices(FreeSqlRawKey)]` 的类型仅允许 `TranslationService`（反射扫描 `FromKeyedServicesAttribute.ServiceKey`）。
2. **Persistence 签名禁 DbTransaction**：`RuoYi.Infrastructure.Persistence` 与模块 `*.Persistence` 命名空间的方法/构造签名不得出现 `DbTransaction`/`IDbTransaction`（事务细节收敛进官方引擎）。
3. **禁泛型仓储与 DbContext 渗入**：全部 `RuoYi.*` 程序集不得依赖 `FreeSql.IBaseRepository`、`FreeSql.DbContext`（含签名）。
4. **DI 组合断言**（DiSmokeTests）：作用域内 `GetRequiredService<IFreeSql>()` 与 `GetRequiredService<UnitOfWorkManager>().Orm` 同一引用；`IUnitOfWork.BeginAsync` 后 `uowm.Current.GetOrBeginTransaction(false)` 非 null，Commit 后为 null。
5. **容器校验转正**：两宿主 `ValidateOnBuild` + `ValidateScopes`，Singleton 误注入 Scoped `IFreeSql` 启动即失败。

### 6.2 单元测试（Sqlite 内存库）

`FreeSqlUnitOfWorkTests`：

- 嵌套 Begin/Commit：内层 Commit 不落地数据、不派发事件；根 Commit 一次性落地并派发。
- 异常回滚：根事务回滚后库内无痕迹，登记事件丢弃。
- 事件派发：仅根提交后派发；派发抛异常不影响已提交数据（尽力而为）。
- Dispose 兜底：未提交即 Dispose，数据回滚（阻断官方自动 Commit）。
- 提交失败后 RollbackAsync 幂等安全；Track 去重。

`AmbientTransactionTests`（环境化传播，不经任何仓储）：

- 作用域内 `IUnitOfWork.BeginAsync` 后，直接经 Scoped `IFreeSql` 写入 → 回滚后无痕迹、提交后落地（证明管道→代理链路对任意 CRUD 生效）。
- 无事务作用域内 Scoped `IFreeSql` 写入即落地（默认连接语义）。
- 提交后同作用域再写入走默认连接（通知消费者场景）。

测试项目经 Infrastructure 传递获得 `FreeSql.DbContext`；`FreeSql.Provider.Sqlite` 若未引用则补（CPM 已有版本 3.5.311）。

### 6.3 集成测试（在线，真实库）

- 事务逃逸回归：事务内仓储写入对同事务读侧可见、回滚后无痕迹。
- 嵌套 `ITransactionalCommand` 端到端：子命令异常 → 整体回滚；子命令成功 → 随根提交。
- 命名避开离线过滤器（`DiSmokeTests|TranslationWalkerTests|JsonPipelineTests|PermissionFilterTests|PushSseTests`），离线用例集不连库约定不变。

### 6.4 既有测试随动

`TransactionPipelineBehaviorTests`（mock 端口）零改动；DiSmokeTests 两处根容器解析改 `CreateScope()`；Modules.Demo.Tests 仓储构造随动；代码生成产物编译演练照旧。

## 7. 文档同步清单（最终态表述，删旧机制叙述）

| 文档 | 修订点 |
|---|---|
| `layering-refactor-plan.md` §8 | 整节重写为指向本文；删除"DbSession/AdoNetExtensions 显式传递"旧叙述，保留"禁 IAdo.Transaction 包裹异步"结论；§6 可选门禁"ValidateOnBuild/ValidateScopes 常开"标记为已转正 |
| `ddd-refactor-plan.md` L103 | "事务内只允许通过仓储（DbSession）" → "事务经管道开启、Scoped IFreeSql 代理自动传播；仓储/读侧 CRUD 无事务分流" |
| `module-refactor-plan.md` §60/§280 | `DbSession` → 删除该适配基件表述（模块仓储只注入 IFreeSql/IUnitOfWork）；仓储注释模板同步 |
| `backend/AGENTS.md` 持久化节 | 事务机制表述换为"管道 + UnitOfWorkManager + Scoped IFreeSql 代理"；"读模型/通知消费者走默认连接"细化为 §3.3 规则；依赖规则表不变 |
| `ITransactionalCommand.cs`、仓储/Reader XML 注释 | 随 S2 同步 |

## 8. 验收标准

1. 四套门禁全绿：ArchTests / UnitTests / Modules.Demo.Tests / 离线 IntegrationTests。
2. §6.2 新增单测与 §6.3 在线用例通过。
3. 代码生成产物拷入 modules + 宿主接线即可编译运行。
4. 全仓 grep `DbSession` 零命中（代码、模板、文档）；`UnitOfWorkManager` 注入点仅适配器与 DI 注册两处。
5. 处置表逐行比对完成，文档与最终代码一致。

## 9. 风险与缓解

| 风险 | 缓解 |
|---|---|
| `UnitOfWorkManager.Dispose` 自动提交未提交事务 | 适配器 `IDisposable` 兜底回滚 + DI 析构顺序保证（§3.4）；单测覆盖 |
| 默认 `IFreeSql` 变 Scoped 后根容器解析失败 | 已盘点仅两处 DiSmokeTests，随 S2 改 `CreateScope()`；`ValidateScopes` 常开兜底其余场景 |
| keyed 原始实例被白名单外消费方使用（逃逸事务） | 门禁 1 反射扫描白名单；原始实例仅 TranslationService 可达 |
| 业务代码绕过适配器自行 `uowm.Begin` 破坏深度计数 | §3.4 约定；`UnitOfWorkManager` 注入点仅适配器（验收 4 grep 固化） |
| `FreeSql.DbContext` 包带入未使用的 DbContext/仓储类型 | 门禁 3 禁止渗入；不装 `FreeSql.Repository` |
| 事务内读侧查询占用事务连接 | 读己之写语义一致且免开第二连接；查询用例不在事务作用域内，天然默认连接 |
| Sqlite 单测与 MySQL 行为差异 | 在线 IntegrationTests 真实库复核事务可见性与回滚 |
| 代理每次调用解析事务的额外开销 | 一次委托调用 + 列表取栈顶，相对数据库 IO 可忽略 |
| 回退 | 项目未发布、无双轨期；整体 git revert 即回退，无数据迁移 |